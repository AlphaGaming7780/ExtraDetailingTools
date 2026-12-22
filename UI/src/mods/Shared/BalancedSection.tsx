import classNames from "classnames";
import { CSSProperties, Children, ReactElement, ReactNode, isValidElement, useLayoutEffect, useRef, useState } from "react";
import { MouseToolOptionsSCSS } from "@game-ui/game/components/tool-options/mouse-tool-options/mouse-tool-options.module.scss";

// A game tool options Section (same classes) where the label stays on the left, the buttons on the right,
// and the split is chosen for the lowest row: for each count of buttons per row, the label lines are
// simulated with the measured word widths, the lowest height wins, then the narrowest buttons.
// The widths are set explicitly: the game row (label flex 0 1, content flex 1 1) gives all the room to
// the buttons, and Gameface doesn't honor flex-grow overrides on the label.
// A BalancedSectionDivider among the children splits the buttons in groups (buttons with a different kind of
// action): the groups are side by side with a vertical divider, or stacked with a horizontal one, whichever
// gives the lowest row. A group never mixes its buttons with another group's.

export interface BalancedSectionProps {
	title?: string | null;
	className?: string;
	children: ReactNode;
}

// Marker only: splits the BalancedSection buttons in groups.
export function BalancedSectionDivider(): JSX.Element | null {
	return null;
}

interface Layout {
	labelWidth: number;
	contentWidth: number;
	// Same gap between the rows as between the buttons of a row (and on each side of a divider).
	gap: number;
	// Groups side by side (vertical dividers), else stacked (horizontal dividers).
	inline: boolean;
	groupWidths: number[];
	// Width of the widest row of buttons, without the rounding of contentWidth.
	dividerWidth: number;
}

// Divider thickness in px, like the game --stroke2.
const kDividerThickness = 2;
// Squeezed between two buttons, the game --dividerColor (10% white) is barely visible.
const kInlineDividerColor = "rgba(255, 255, 255, 0.5)";
const kStackedDividerColor = "rgba(255, 255, 255, 0.3)";

const kMaxMeasureFrames = 10;

const measureStyle: CSSProperties = {
	position: "absolute",
	left: 0,
	top: 0,
	visibility: "hidden",
	pointerEvents: "none",
	whiteSpace: "nowrap",
};

export function BalancedSection(props: BalancedSectionProps): JSX.Element {
	const { title, className, children } = props;

	const itemRef = useRef<HTMLDivElement>(null);
	const labelRef = useRef<HTMLDivElement>(null);
	const contentRef = useRef<HTMLDivElement>(null);
	const lineRef = useRef<HTMLDivElement>(null);
	const wordsRef = useRef<HTMLDivElement>(null);

	// null: measuring (buttons on one row, hidden word spans rendered), false: keep the game layout.
	const [layout, setLayout] = useState<Layout | false | null>(null);

	const words = (title ?? "").split(/\s+/).filter(w => w.length > 0);

	// Buttons split at each divider, empty groups dropped.
	const groups: ReactNode[][] = [[]];
	Children.toArray(children).forEach(child => {
		if (isValidElement(child) && (child as ReactElement).type === BalancedSectionDivider) {
			groups.push([]);
		} else {
			groups[groups.length - 1].push(child);
		}
	});
	const filledGroups = groups.filter(g => g.length > 0);
	const groupsKey = filledGroups.map(g => g.length).join(",");

	// Measure again when the title (language) or the buttons change.
	useLayoutEffect(() => setLayout(null), [title, groupsKey]);

	useLayoutEffect(() => {
		if (layout !== null) return;

		let frame = 0;
		let attempts = 0;
		const run = () => {
			const result = computeLayout();
			if (result === undefined && ++attempts < kMaxMeasureFrames) {
				// Not laid out yet (foldout opening).
				frame = requestAnimationFrame(run);
				return;
			}
			setLayout(result ?? false);
		};
		run();
		return () => cancelAnimationFrame(frame);
	}, [layout]);

	// undefined: not measurable yet, false: nothing to balance.
	function computeLayout(): Layout | false | undefined {
		const item = itemRef.current, label = labelRef.current, content = contentRef.current;
		const line = lineRef.current, wordsBox = wordsRef.current;
		if (!item || !label || !content || !line || !wordsBox) return undefined;

		const buttons = Array.from(content.children) as HTMLElement[];
		if (buttons.length === 0 || words.length === 0) return false;

		const itemRect = item.getBoundingClientRect();
		const labelRect = label.getBoundingClientRect();
		const contentRect = content.getBoundingClientRect();
		const firstRect = buttons[0].getBoundingClientRect();
		if (itemRect.width <= 0 || firstRect.width <= 0) return undefined;

		// Room between the item paddings (symmetric), and the margins between label and buttons.
		const padding = labelRect.left - itemRect.left;
		const usable = itemRect.width - 2 * padding;
		const gap = contentRect.left - labelRect.right;

		// The buttons are on one row while measuring.
		const pitch = buttons.length > 1 ? buttons[1].getBoundingClientRect().left - firstRect.left : firstRect.width;
		const rowHeight = firstRect.height;
		const rowGap = Math.max(0, pitch - firstRect.width);

		const wordWidths = (Array.from(wordsBox.children) as HTMLElement[]).map(e => e.getBoundingClientRect().width);
		const lineRect = line.getBoundingClientRect();
		const lineHeight = lineRect.height;
		const sumWords = wordWidths.reduce((a, b) => a + b, 0);
		const space = words.length > 1 ? Math.max(0, (lineRect.width - sumWords) / (words.length - 1)) : 0;
		const longestWord = Math.max(...wordWidths);

		const sizes = filledGroups.map(g => g.length);
		if (sizes.reduce((a, b) => a + b, 0) !== buttons.length) return false; // Not plain buttons: game layout.
		const groupCount = sizes.length;
		const stackedDividerSpace = 2 * rowGap + kDividerThickness;
		const groupHeight = (rows: number) => rows * rowHeight + (rows - 1) * rowGap;
		// A row of n buttons; a wrapped group is perRow * pitch wide since its later rows start with a left margin.
		const rowWidth = (n: number) => n * pitch - rowGap;

		const candidates: { contentWidth: number, height: number, inline: boolean, groupWidths: number[], dividerWidth: number }[] = [];

		// All the groups on one row, side by side.
		{
			const groupWidths = sizes.map(n => Math.ceil(rowWidth(n)) + 1);
			// The vertical divider is drawn inside the normal gap, so the buttons stay on the column grid.
			const contentWidth = groupWidths.reduce((a, b) => a + b, 0) + (groupCount - 1) * Math.max(rowGap, kDividerThickness);
			candidates.push({ contentWidth, height: rowHeight, inline: true, groupWidths, dividerWidth: 0 });
		}

		// Stacked groups, each with at most perRow buttons per row.
		for (let perRow = 1; perRow <= Math.max(...sizes); perRow++) {
			const groupWidths = sizes.map(n => Math.ceil(n <= perRow ? rowWidth(n) : perRow * pitch) + 1);
			const contentWidth = Math.max(...groupWidths);
			const height = sizes.reduce((h, n) => h + groupHeight(Math.ceil(n / perRow)), 0) + (groupCount - 1) * stackedDividerSpace;
			const dividerWidth = rowWidth(perRow);
			candidates.push({ contentWidth, height, inline: false, groupWidths, dividerWidth });
		}

		let best: { height: number, layout: Layout } | null = null;
		for (const c of candidates) {
			const labelWidth = Math.floor(usable - gap - c.contentWidth) - 1;
			if (labelWidth < longestWord) continue;

			const height = Math.max(countLines(wordWidths, space, labelWidth) * lineHeight, c.height + rowGap);
			// Lowest row, then the narrowest buttons.
			if (best === null || height < best.height - 0.5
				|| (Math.abs(height - best.height) <= 0.5 && c.contentWidth < best.layout.contentWidth)) {
				best = { height, layout: { labelWidth, contentWidth: c.contentWidth, gap: rowGap, inline: c.inline, groupWidths: c.groupWidths, dividerWidth: c.dividerWidth } };
			}
		}
		return best?.layout ?? false;
	}

	const measuring = layout === null;
	const labelStyle: CSSProperties | undefined = layout ? { flex: "0 0 auto", width: layout.labelWidth } : undefined;
	const contentStyle: CSSProperties | undefined = layout
		? { flex: "0 0 auto", width: layout.contentWidth, flexDirection: layout.inline ? "row" : "column", flexWrap: "nowrap", paddingBottom: layout.gap, alignItems: layout.inline ? "stretch" : "flex-end" }
		: measuring ? { flex: "0 0 auto", flexWrap: "nowrap" } : undefined;

	// The game .content > * rule adds a bottom margin to every child: 0 here, the gaps are set explicitly
	// (paddingBottom of the content for the last row, same row height as a classic Section).
	const renderContent = (): ReactNode => {
		if (!layout) return filledGroups.flat();

		const inlineDividerMargin = Math.max(0, (layout.gap - kDividerThickness) / 2);
		const result: ReactNode[] = [];
		filledGroups.forEach((group, i) => {
			if (i > 0) {
				result.push(<div key={`divider${i}`} style={layout.inline
					? { width: kDividerThickness, marginLeft: inlineDividerMargin, marginRight: inlineDividerMargin, marginBottom: 0, backgroundColor: kInlineDividerColor }
					: { height: kDividerThickness, width: layout.dividerWidth, marginTop: layout.gap, marginBottom: layout.gap, backgroundColor: kStackedDividerColor }} />);
			}
			result.push(<div key={`group${i}`} style={{
				display: "flex",
				flexDirection: "row",
				// Side by side: natural width, the rounded up one would push the previous group off the column grid.
				flexWrap: layout.inline ? "nowrap" : "wrap",
				justifyContent: "flex-end",
				alignItems: "center",
				width: layout.inline ? undefined : layout.groupWidths[i],
				rowGap: layout.gap,
				marginBottom: 0,
				marginLeft: 0,
			}}>{group}</div>);
		});
		return result;
	};

	// The game row is justify-content: flex-end: while measuring, the free space was on the left of the label and was
	// counted as item padding (too little room for the label), and after it ended up on the left again.
	// Once measured, space-between puts the rounding leftovers in the middle: the buttons stay flush right.
	return <div ref={itemRef} className={classNames(MouseToolOptionsSCSS.item, className)} style={layout !== false ? { justifyContent: layout ? "space-between" : "flex-start" } : undefined}>
		<div ref={labelRef} className={MouseToolOptionsSCSS.label} style={labelStyle}>
			{title}
			{measuring && <>
				<div ref={lineRef} style={measureStyle}>{words.join(" ")}</div>
				<div ref={wordsRef} style={measureStyle}>{words.map((w, i) => <span key={i}>{w}</span>)}</div>
			</>}
		</div>
		<div ref={contentRef} className={MouseToolOptionsSCSS.content} style={contentStyle}>
			{renderContent()}
		</div>
	</div>;
}

// Greedy wrap like the browser: a word goes to the next line when it doesn't fit.
function countLines(wordWidths: number[], space: number, maxWidth: number): number {
	let lines = 1;
	let current = 0;
	for (const width of wordWidths) {
		if (current === 0) {
			current = width;
		} else if (current + space + width <= maxWidth) {
			current += space + width;
		} else {
			lines++;
			current = width;
		}
	}
	return lines;
}
