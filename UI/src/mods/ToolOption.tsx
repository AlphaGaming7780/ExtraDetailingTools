import { ModuleRegistryExtend } from "cs2/modding";
import { Section } from "@game-ui/game/components/tool-options/mouse-tool-options/mouse-tool-options";
import { ToolButton } from "@game-ui/game/components/tool-options/tool-button/tool-button";
import { bindValue, trigger, useValue } from "cs2/api";
import { useLocalization } from "cs2/l10n";
import { Tool, tool } from "cs2/bindings";
import { Children, cloneElement, isValidElement } from "react";

export const markerVisible$ = bindValue<boolean>("edt", 'markersvisible');

// The game's Snapping + Overlays component isn't exported: it's found among the MouseToolOptions
// children by its code, the only one rendering the Overlays title.
let snapOptionsType: Function | undefined;

function isSnapOptionsElement(node: any): boolean {
	if (!isValidElement(node) || typeof node.type !== "function") return false;
	if (snapOptionsType !== undefined) return node.type === snapOptionsType;
	if (!node.type.toString().includes("OVERLAYS_TITLE")) return false;
	snapOptionsType = node.type;
	return true;
}

interface SnapOptionsWithButtonProps {
	snapOptions: () => JSX.Element | null;
	button: JSX.Element;
}

// Renders the game's Snapping + Overlays sections with the button added at the end of the Overlays
// row. When the tool has no overlay, an Overlays section with only the button is added instead.
function SnapOptionsWithButton({ snapOptions, button }: SnapOptionsWithButtonProps): JSX.Element {
	const { translate } = useLocalization();

	// Called as a function, so its hooks run here, on every render.
	const rendered = snapOptions();

	// The game returns a Fragment of [Snapping section, Overlays section], each one false when empty.
	const sections = rendered?.props?.children;
	if (Array.isArray(sections) && sections.length === 2) {
		const [snapping, overlays] = sections;
		const overlaysRow = isValidElement(overlays) ? (overlays.props as any).children : undefined;
		if (isValidElement(overlaysRow)) {
			const rowChildren = Children.toArray((overlaysRow.props as any).children);
			return <>
				{snapping}
				{cloneElement(overlays as JSX.Element, undefined, cloneElement(overlaysRow, undefined, ...rowChildren, button))}
			</>;
		}
		if (!overlays) {
			return <>
				{snapping}
				<Section title={translate("Toolbar.OVERLAYS_TITLE", "Overlays")}>{button}</Section>
			</>;
		}
	}

	// Unknown structure (the game changed it): keep the game sections, the button in its own row.
	return <>
		{rendered}
		<Section title={translate("Toolbar.OVERLAYS_TITLE", "Overlays")}>{button}</Section>
	</>;
}

export const ToolOption: ModuleRegistryExtend = (Component: any) => {
	return (props) => {

		let activeTool: Tool = useValue(tool.activeTool$);
		let markerVisible: boolean = useValue(markerVisible$)
		const { translate } = useLocalization();

		// This gets the original component that we may alter and return.
		var result: JSX.Element = Component();

		trigger("edt", "updatemarkersvisible")

		if (activeTool.id === tool.OBJECT_TOOL || activeTool.id === tool.AREA_TOOL || activeTool.id === tool.NET_TOOL) {

			const showMarkerButton = <ToolButton
				multiSelect
				selected={markerVisible}
				tooltip={translate("ToolOptions.TOOLTIP[ShowMarker]")}
				src="coui://extradetailingtools/Icons/ShowMarker.svg"
				onSelect={() => { trigger("edt", "togglemarkers") }}
			/>;

			const children = result.props.children;
			const snapOptionsIndex = Array.isArray(children) ? children.findIndex(isSnapOptionsElement) : -1;

			if (snapOptionsIndex >= 0) {
				children[snapOptionsIndex] = <SnapOptionsWithButton snapOptions={children[snapOptionsIndex].type} button={showMarkerButton} />;
			} else {
				children?.unshift(
					<Section title={translate("Toolbar.OVERLAYS_TITLE", "Overlays")}>{showMarkerButton}</Section>
				);
			}
		}

		return result;
	};
}
