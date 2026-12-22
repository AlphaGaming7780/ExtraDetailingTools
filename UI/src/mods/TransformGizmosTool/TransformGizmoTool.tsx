import { ModuleRegistryExtend } from "cs2/modding";
import { PropsSection, Section } from "@game-ui/game/components/tool-options/mouse-tool-options/mouse-tool-options";
import { PropsToolButton, ToolButton, ValueToolButton } from "@game-ui/game/components/tool-options/tool-button/tool-button";
import { bindValue, trigger, useValue } from "cs2/api";
import { useLocalization } from "cs2/l10n";
import { Tool, tool } from "cs2/bindings";
import { Button, FOCUS_DISABLED, Tooltip } from "cs2/ui";
import { kGroupName } from "../../BindingConst";
import { Float3 } from "../TransformPanel/TransformPanel";
import styles from "./TransformGizmoToolStyle.module.scss";
import classNames from "classnames";
import { FOCUS_DISABLED$ } from "@game-ui/common/focus/focus-key";
import { kTransformSection$ } from "../TransformSection/TransformSection";
import { AnarchyButtons } from "../AnarchyButtons/AnarchyButtons";
import { kTransformGizmoToolId } from "../../BindingConst";
import { InfoRowSCSS } from "@game-ui/game/components/selected-info-panel/shared-components/info-row/info-row.module.scss";
import { StepInput } from "../Shared/StepInput";
import { SectionFoldout, getPersistedExpanded } from "../Shared/SectionFoldout";
import { BalancedSection, BalancedSectionDivider } from "mods/Shared/BalancedSection";
import { ObjectSurfaceTarget, kObjectSurfaceTargets } from "mods/Shared/ObjectSurfaceTargets";
import { useState } from "react";
import { SectionOrFoldout } from "mods/Shared/SectionOrFoldout";

enum Mode {
	Default = 0,
	Move = 1,
	Rotate = 2,
	Scale = 3,
}

enum RaycastFilter {
	None = 0,
	StaticObject = 1,
	Decals = 2,
	Buildings = 4,
	MovingObject = 8,
}

const toolMode$ = bindValue<number>(kGroupName, `${kTransformGizmoToolId}.ToolMode`, 0);
// const scale$ = bindValue<Float3>(kGroupName, `${kToolId}.Scale`, {x: 0, y: 0, z:0});
const localAxis$ = bindValue<boolean>(kGroupName, `${kTransformGizmoToolId}.LocalAxis`, false);
const upright$ = bindValue<boolean>(kGroupName, `${kTransformGizmoToolId}.Upright`, false);
const moveSubBuildings$ = bindValue<boolean>(kGroupName, `${kTransformGizmoToolId}.MoveSubBuildings`, false);
const raycastFilter$ = bindValue<number>(kGroupName, `${kTransformGizmoToolId}.RaycastFilter`, 0);

const surfaceTargets$ = bindValue<number>(kGroupName, `${kTransformGizmoToolId}.SurfaceTargets`, 0);

// Same targets as the ObjectTool, without the decals (flat, same result as the surface under them) and with the moving objects.
const kSurfaceTargets = [
	...kObjectSurfaceTargets.filter(({ target }) => target !== ObjectSurfaceTarget.Decals),
	{ target: ObjectSurfaceTarget.MovingObjects, key: "MovingObjects", icon: "Media/Game/Icons/Traffic.svg", tooltip: "Snap to vehicles and other moving objects." },
];

const haSubBuildings$ = bindValue<boolean>(kGroupName, `${kTransformGizmoToolId}.HasSubBuildings`, false);
const isCopyable$ = bindValue<boolean>(kGroupName, `${kTransformGizmoToolId}.IsCopyable`, false);

const gridEnabled$ = bindValue<boolean>(kGroupName, `${kTransformGizmoToolId}.GridEnabled`, false);
const posOffset$ = bindValue<Float3>(kGroupName, `${kTransformGizmoToolId}.PosOffset`, {x: 1, y: 1, z: 1});
const rotOffset$ = bindValue<Float3>(kGroupName, `${kTransformGizmoToolId}.RotOffset`, {x: 45, y: 45, z: 45});
const posOffsetLinked$ = bindValue<boolean>(kGroupName, `${kTransformGizmoToolId}.PosOffsetLinked`, true);
const rotOffsetLinked$ = bindValue<boolean>(kGroupName, `${kTransformGizmoToolId}.RotOffsetLinked`, true);

// Mirrors Snapping.ObjectSideSnapMode (C#), same as in ExtraSnap/ObjectToolExtraSnap.tsx.
enum ObjectSideSnapMode {
	FreeMove = 0,
	SnapToCenter = 1,
	SnapToCorner = 2,
}

const objectSideSnapEnabled$ = bindValue<boolean>(kGroupName, `${kTransformGizmoToolId}.ObjectSideSnapEnabled`, false);
const objectSideSnapMode$ = bindValue<number>(kGroupName, `${kTransformGizmoToolId}.ObjectSideSnapMode`, ObjectSideSnapMode.FreeMove);
const objectSideFollowHeight$ = bindValue<boolean>(kGroupName, `${kTransformGizmoToolId}.ObjectSideFollowHeight`, false);

// Mirrors TransformGizmoTool.PivotAggregation (C#). Custom isn't exposed in the UI yet.
enum PivotAggregation {
	Median = 0,
	BoundsCenter = 1,
	Primary = 2,
	Individual = 3,
}

const pivotAggregation$ = bindValue<number>(kGroupName, `${kTransformGizmoToolId}.PivotAggregation`, 0);

// Mirrors TransformGizmoTool.PivotSource (C#).
enum PivotSource {
	Origin = 0,
	GeometryCenter = 1,
	GeometryBottom = 2,
}

const pivotSource$ = bindValue<number>(kGroupName, `${kTransformGizmoToolId}.PivotSource`, 0);
const selectionCount$ = bindValue<number>(kGroupName, `${kTransformGizmoToolId}.SelectionCount`, 0);

export const TransformGizmoTool: ModuleRegistryExtend = (Component: any) => {
	return (props) => {

		// const scale: Float3 = useValue(scale$);
		const activeTool: Tool = useValue(tool.activeTool$);
		const useLocalAxis : boolean = useValue(localAxis$);
		const moveSubBuildings : boolean = useValue(moveSubBuildings$);
		const hasSubBuildings : boolean = useValue(haSubBuildings$);
		const isCopyable : boolean = useValue(isCopyable$);
		const currentMode : number = useValue(toolMode$);
		const upright : boolean = useValue(upright$);
		const raycastFilter : number = useValue(raycastFilter$);
		const surfaceTargets : number = useValue(surfaceTargets$);
		const gridEnabled : boolean = useValue(gridEnabled$);
		const posOffset : Float3 = useValue(posOffset$);
		const rotOffset : Float3 = useValue(rotOffset$);
		const posOffsetLinked : boolean = useValue(posOffsetLinked$);
		const rotOffsetLinked : boolean = useValue(rotOffsetLinked$);
		const objectSideSnapEnabled : boolean = useValue(objectSideSnapEnabled$);
		const objectSideSnapMode : number = useValue(objectSideSnapMode$);
		const objectSideFollowHeight : boolean = useValue(objectSideFollowHeight$);
		const pivotAggregation : number = useValue(pivotAggregation$);
		const pivotSource : number = useValue(pivotSource$);
		const selectionCount : number = useValue(selectionCount$);

		const [snapExpanded, setSnapExpanded] = useState(() => getPersistedExpanded("TransformGizmoTool.SnapOptions") ?? false);

		const { translate } = useLocalization();

		const hasFlag = (flag: RaycastFilter) => ((raycastFilter as number) & flag) !== 0;

		const toggleFlag = (flag: RaycastFilter) => {
			let current = raycastFilter as number;
			current = (current & flag) !== 0 ? current & ~flag : current | flag;
			trigger(kGroupName, `${kTransformGizmoToolId}.RaycastFilter`, current);
		};

		const toggleSurfaceTarget = (target: ObjectSurfaceTarget) => trigger(kGroupName, `${kTransformGizmoToolId}.SurfaceTargets`, surfaceTargets ^ target);

		const setMode = (mode : number) =>
		{
			trigger(kGroupName, `${kTransformGizmoToolId}.ToolMode`, mode);
		}

		const LocalAxis = (enable : boolean) =>
		{
			trigger(kGroupName, `${kTransformGizmoToolId}.LocalAxis`, enable);
		}

		const MoveSubBuildings = (enable : boolean) =>
		{
			trigger(kGroupName, `${kTransformGizmoToolId}.MoveSubBuildings`, enable);
		}

		const SnapOnGround = () =>
		{
			trigger(kGroupName, `${kTransformGizmoToolId}.SnapOnGround`);
		}

		const Duplicate = () =>
		{
			trigger(kGroupName, `${kTransformGizmoToolId}.Duplicate`);
		}
		
		const SetUpright = (enabled : boolean) =>
		{
			trigger(kGroupName, `${kTransformGizmoToolId}.Upright`, enabled);
		}

		const SetObjectSideSnapEnabled = (enabled : boolean) => trigger(kGroupName, `${kTransformGizmoToolId}.ObjectSideSnapEnabled`, enabled);
		const SetObjectSideSnapMode = (mode : ObjectSideSnapMode) => trigger(kGroupName, `${kTransformGizmoToolId}.ObjectSideSnapMode`, mode);
		const SetObjectSideFollowHeight = (enabled : boolean) => trigger(kGroupName, `${kTransformGizmoToolId}.ObjectSideFollowHeight`, enabled);

		const SetGridEnabled = (enabled : boolean) =>
		{
			trigger(kGroupName, `${kTransformGizmoToolId}.GridEnabled`, enabled);
		}

		const SetPosOffset = (value : Float3) =>
		{
			trigger(kGroupName, `${kTransformGizmoToolId}.PosOffset`, value);
		}

		const SetRotOffset = (value : Float3) =>
		{
			trigger(kGroupName, `${kTransformGizmoToolId}.RotOffset`, value);
		}

		const SetPosOffsetLinked = (linked : boolean) =>
		{
			trigger(kGroupName, `${kTransformGizmoToolId}.PosOffsetLinked`, linked);
		}

		const SetRotOffsetLinked = (linked : boolean) =>
		{
			trigger(kGroupName, `${kTransformGizmoToolId}.RotOffsetLinked`, linked);
		}

		const SetPosOffsetFromObject = () =>
		{
			trigger(kGroupName, `${kTransformGizmoToolId}.PosOffsetFromObject`);
		}

		const SetPivotAggregation = (value : number) =>
		{
			trigger(kGroupName, `${kTransformGizmoToolId}.PivotAggregation`, value);
		}

		const SetPivotSource = (value : number) =>
		{
			trigger(kGroupName, `${kTransformGizmoToolId}.PivotSource`, value);
		}

		// Grid step rows, one StepInput per axis. As JSX (own fiber) since it sits after an early return. 0 disables the axis.
		// linked: editing one axis sets the three. actions: extra buttons next to the link one.
		function GridOffsetRow(id: string, labelKey: string, tooltipKey: string, value: Float3, onCommit: (value: Float3) => void, linked: boolean, onLinkedChange: (linked: boolean) => void, actions?: JSX.Element): JSX.Element {
			const axes: (keyof Float3)[] = ["x", "y", "z"];
			return <>
				<div className={classNames(InfoRowSCSS.infoRow, styles.gridRow)}>
					<div className={InfoRowSCSS.left}>{translate(labelKey)}</div>
					<div className={InfoRowSCSS.right}>
						{actions}
						<ToolButton
							focusKey={FOCUS_DISABLED$}
							selected={linked}
							tooltip={translate("Tool.TransformGizmoTool.Grid.Link.Tooltip")}
							src="coui://extradetailingtools/Icons/TransformGizmosTool/GridLink.svg"
							onSelect={() => onLinkedChange(!linked)}
						/>
					</div>
				</div>
				<div className={classNames(InfoRowSCSS.infoRow, styles.gridRow)}>
					{axes.map(axis =>
						<StepInput
							key={axis}
							id={`${id}${axis.toUpperCase()}`}
							value={value[axis]}
							min={0}
							onCommit={(v) => onCommit(linked ? { x: v, y: v, z: v } : { ...value, [axis]: v })}
							label={axis.toUpperCase()}
							tooltip={translate(tooltipKey)}
						/>
					)}
				</div>
			</>;
		}

		// This defines aspects of the components.
		const { children, ...otherProps } = props || {};

		var result: JSX.Element = Component();

		if (activeTool.id !== kTransformGizmoToolId) return result;

		result.props.children?.unshift(
			<>
			<Section
				title={translate("Tool.TransformGizmoTool.Modes", "Modes")}
			>
				<Tooltip tooltip={translate("Tool.TransformGizmoTool.Default.Tooltip", "Tool.TransformGizmoTool.Default.Tooltip")}>
					<ValueToolButton<number>
						focusKey={FOCUS_DISABLED$}
						value={Mode.Default}
						selected={currentMode === Mode.Default}
						onSelect={(v) => setMode(v)}
						src="coui://extradetailingtools/Icons/TransformGizmosTool/Default.svg"
					/>
				</Tooltip>

				<Tooltip tooltip={translate("Tool.TransformGizmoTool.Move.Tooltip", "Tool.TransformGizmoTool.Move.Tooltip")}>
					<ValueToolButton<number>
						focusKey={FOCUS_DISABLED$}
						value={Mode.Move}
						selected={currentMode === Mode.Move}
						onSelect={(v) => setMode(v)}
						src="coui://extradetailingtools/Icons/TransformGizmosTool/Move.svg"
					/>
				</Tooltip>

				<Tooltip tooltip={translate("Tool.TransformGizmoTool.Rotate.Tooltip", "Tool.TransformGizmoTool.Rotate.Tooltip")}>
					<ValueToolButton<number>
						focusKey={FOCUS_DISABLED$}
						value={Mode.Rotate}
						selected={currentMode === Mode.Rotate}
						onSelect={(v) => setMode(v)}
						src="coui://extradetailingtools/Icons/TransformGizmosTool/Rotate.svg"
					/>
				</Tooltip>

				{/* <ValueToolButton<number>
				value={Mode.Scale}
				selected={currentMode === Mode.Scale}
				onSelect={(v) => setMode(v)}
				/> */}

			</Section>
			<Section
				title={translate("Tool.TransformGizmoTool.Settings", "Settings")}
			>
				
				<ToolButton
					focusKey={FOCUS_DISABLED$}
					tooltip={translate("TransformPanel.LOCALAXIS")}
					src="coui://extradetailingtools/Icons/TransformGizmosTool/Axis.svg"
					selected={useLocalAxis}
					onSelect={() => LocalAxis(!useLocalAxis)}
				/>

				{ hasSubBuildings ?
					<ToolButton
						focusKey={FOCUS_DISABLED$}
						tooltip={translate("TransformPanel.MoveSubBuildings.tooltip")}
						src={moveSubBuildings ? "coui://extradetailingtools/Icons/TransformGizmosTool/Building_V.svg" : "coui://extradetailingtools/Icons/TransformGizmosTool/Building_X.svg"}
						selected={moveSubBuildings}
						onSelect={() => MoveSubBuildings(!moveSubBuildings)}
					/> : <></>
				}

				<AnarchyButtons />

			</Section>

			{ selectionCount > 0 &&
				<Section
					title={translate("Tool.TransformGizmoTool.PivotSource", "Origin")}
				>
					<Tooltip tooltip={translate("Tool.TransformGizmoTool.PivotSource.Origin.Tooltip", "Tool.TransformGizmoTool.PivotSource.Origin.Tooltip")}>
						<ValueToolButton<number>
							focusKey={FOCUS_DISABLED$}
							value={PivotSource.Origin}
							selected={pivotSource === PivotSource.Origin}
							onSelect={(v) => SetPivotSource(v)}
							src="coui://extradetailingtools/Icons/TransformGizmosTool/PivotSource_Origin.svg"
						/>
					</Tooltip>

					<Tooltip tooltip={translate("Tool.TransformGizmoTool.PivotSource.Center.Tooltip", "Tool.TransformGizmoTool.PivotSource.Center.Tooltip")}>
						<ValueToolButton<number>
							focusKey={FOCUS_DISABLED$}
							value={PivotSource.GeometryCenter}
							selected={pivotSource === PivotSource.GeometryCenter}
							onSelect={(v) => SetPivotSource(v)}
							src="coui://extradetailingtools/Icons/TransformGizmosTool/PivotSource_Center.svg"
						/>
					</Tooltip>

					<Tooltip tooltip={translate("Tool.TransformGizmoTool.PivotSource.Bottom.Tooltip", "Tool.TransformGizmoTool.PivotSource.Bottom.Tooltip")}>
						<ValueToolButton<number>
							focusKey={FOCUS_DISABLED$}
							value={PivotSource.GeometryBottom}
							selected={pivotSource === PivotSource.GeometryBottom}
							onSelect={(v) => SetPivotSource(v)}
							src="coui://extradetailingtools/Icons/TransformGizmosTool/PivotSource_Bottom.svg"
						/>
					</Tooltip>
				</Section>
			}

			{ selectionCount > 1 &&
				<Section
					title={`${translate("Tool.TransformGizmoTool.Pivot", "Pivot")} (${selectionCount})`}
				>
					<Tooltip tooltip={translate("Tool.TransformGizmoTool.Pivot.Median.Tooltip", "Tool.TransformGizmoTool.Pivot.Median.Tooltip")}>
						<ValueToolButton<number>
							focusKey={FOCUS_DISABLED$}
							value={PivotAggregation.Median}
							selected={pivotAggregation === PivotAggregation.Median}
							onSelect={(v) => SetPivotAggregation(v)}
							src="coui://extradetailingtools/Icons/TransformGizmosTool/Pivot_Median.svg"
						/>
					</Tooltip>

					<Tooltip tooltip={translate("Tool.TransformGizmoTool.Pivot.BoundsCenter.Tooltip", "Tool.TransformGizmoTool.Pivot.BoundsCenter.Tooltip")}>
						<ValueToolButton<number>
							focusKey={FOCUS_DISABLED$}
							value={PivotAggregation.BoundsCenter}
							selected={pivotAggregation === PivotAggregation.BoundsCenter}
							onSelect={(v) => SetPivotAggregation(v)}
							src="coui://extradetailingtools/Icons/TransformGizmosTool/Pivot_BoundsCenter.svg"
						/>
					</Tooltip>

					<Tooltip tooltip={translate("Tool.TransformGizmoTool.Pivot.Primary.Tooltip", "Tool.TransformGizmoTool.Pivot.Primary.Tooltip")}>
						<ValueToolButton<number>
							focusKey={FOCUS_DISABLED$}
							value={PivotAggregation.Primary}
							selected={pivotAggregation === PivotAggregation.Primary}
							onSelect={(v) => SetPivotAggregation(v)}
							src="coui://extradetailingtools/Icons/TransformGizmosTool/Pivot_Primary.svg"
						/>
					</Tooltip>

					<Tooltip tooltip={translate("Tool.TransformGizmoTool.Pivot.Individual.Tooltip", "Tool.TransformGizmoTool.Pivot.Individual.Tooltip")}>
						<ValueToolButton<number>
							focusKey={FOCUS_DISABLED$}
							value={PivotAggregation.Individual}
							selected={pivotAggregation === PivotAggregation.Individual}
							onSelect={(v) => SetPivotAggregation(v)}
							src="coui://extradetailingtools/Icons/TransformGizmosTool/Pivot_Individual.svg"
						/>
					</Tooltip>
				</Section>
			}

			{/* Selection only (click, Shift / Alt+Click), in every mode. */}
			<Section
				title={translate("Tool.TransformGizmoTool.RaycastFilter", "Raycast Filter")}
			>
				<ToolButton
					focusKey={FOCUS_DISABLED$}
					tooltip={translate("Tool.TransformGizmoTool.RaycastFilter.StaticObject.Tooltip", "Static Objects")}
					src="Media/Game/Icons/Props.svg"
					selected={!hasFlag(RaycastFilter.StaticObject)}
					onSelect={() => toggleFlag(RaycastFilter.StaticObject)}
				/>

				<ToolButton
					focusKey={FOCUS_DISABLED$}
					tooltip={translate("Tool.TransformGizmoTool.RaycastFilter.Decals.Tooltip", "Decals")}
					src="Media/Game/Icons/PropsDecals.svg"
					selected={!hasFlag(RaycastFilter.StaticObject) && !hasFlag(RaycastFilter.Decals)}
					disabled={hasFlag(RaycastFilter.StaticObject)}
					onSelect={() => toggleFlag(RaycastFilter.Decals)}
				/>

				{/* <ToolButton
					focusKey={FOCUS_DISABLED$}
					tooltip={translate("Tool.TransformGizmoTool.RaycastFilter.Buildings.Tooltip", "Buildings")}
					src="Media/Editor/Thumbnails/Fallback_BuildingPrefab.svg"
					selected={hasFlag(RaycastFilter.StaticObject) && hasFlag(RaycastFilter.Buildings)}
					disabled={!hasFlag(RaycastFilter.StaticObject)}
					onSelect={() => toggleFlag(RaycastFilter.Buildings)}
				/> */}

				<ToolButton
					focusKey={FOCUS_DISABLED$}
					tooltip={translate("Tool.TransformGizmoTool.RaycastFilter.MovingObject.Tooltip", "Moving Objects")}
					src="Media/Game/Icons/Traffic.svg"
					selected={!hasFlag(RaycastFilter.MovingObject)}
					onSelect={() => toggleFlag(RaycastFilter.MovingObject)}
				/>
			</Section>

			{ currentMode === Mode.Move &&
				<>
					<SectionOrFoldout	
						title={translate("Tool.TransformGizmoTool.SphereHandle", "Sphere Handle")}
					>
						<BalancedSection
							title={translate("Toolbar.SNAPPING_TITLE", "Snapping")}
						>
							<ToolButton
								focusKey={FOCUS_DISABLED$}
								tooltip={translate("Tool.TransformGizmoTool.Upright.Tooltip", "Keep the object upright instead of tilting it to the surface.")}
								src="Media/Tools/Snap Options/Upright.svg"
								selected={upright}
								onSelect={() => SetUpright(!upright)}
							/>
						</BalancedSection>

						<BalancedSection
							title={translate("ExtraSnap.ObjectSurfaceTargets.Title", "Object Surface Targets")}
						>
							{kSurfaceTargets.map(({ target, key, icon, tooltip }) =>
								<ToolButton
									key={key}
									focusKey={FOCUS_DISABLED$}
									tooltip={translate(`ExtraSnap.ObjectSurfaceTargets.${key}.Tooltip`, tooltip)}
									src={icon}
									selected={(surfaceTargets & target) !== 0}
									onSelect={() => toggleSurfaceTarget(target)}
								/>
							)}
						</BalancedSection>
					</SectionOrFoldout>
				</>

			}

			<Section
				title={translate("Tool.TransformGizmoTool.QuickActions", "Quick Actions") }
			>
				<ToolButton
					focusKey={FOCUS_DISABLED$}
					tooltip={translate("Tool.TransformGizmoTool.SnapOnGround.tooltip")}
					src="coui://extradetailingtools/Icons/TransformGizmosTool/SnapOnGround.svg"
					onSelect={() => SnapOnGround()}
				/>

				<ToolButton
					focusKey={FOCUS_DISABLED$}
					tooltip={translate("Tool.TransformGizmoTool.Duplicate.tooltip")}
					src="coui://extralib/Icons/Misc/Copy.svg"
					onSelect={() => Duplicate()}
					disabled={!isCopyable}
				/>
			</Section>

			{/* <SectionFoldout
				title={"Snap Options"}
				persistKey="TransformGizmoTool.SnapOptions"
				onToggleExpanded={(expanded) => setSnapExpanded(expanded)}
				headerRight={
					<>
						{ !snapExpanded && <Tooltip tooltip={translate("Tool.TransformGizmoTool.GridEnable.Tooltip", "Snap the object's position and rotation to a fixed grid.")} className={InfoRowSCSS.right}>
							<ToolButton
								selected={gridEnabled}
								onSelect={() => SetGridEnabled(!gridEnabled)}
								src="Media/Tools/Snap Options/ZoneGrid.svg"
							/>
						</Tooltip> }
					</>
				}
			>
				<SectionFoldout
					title={translate("Tool.TransformGizmoTool.Grid", "Grid")}
					persistKey="TransformGizmoTool.Grid"
					headerRight={
						<Tooltip tooltip={translate("Tool.TransformGizmoTool.GridEnable.Tooltip", "Snap the object's position and rotation to a fixed grid.")} className={InfoRowSCSS.right}>
							<ToolButton
								selected={gridEnabled}
								onSelect={() => SetGridEnabled(!gridEnabled)}
								src="Media/Tools/Snap Options/ZoneGrid.svg"
							/>
						</Tooltip>
					}
				>
					{GridOffsetRow("GridPosStep", "Tool.TransformGizmoTool.Grid.PosStep", "Tool.TransformGizmoTool.Grid.PosStep.Tooltip", posOffset, SetPosOffset, posOffsetLinked, SetPosOffsetLinked, <ToolButton focusKey={FOCUS_DISABLED$} tooltip={translate("Tool.TransformGizmoTool.Grid.ObjectSize.Tooltip")} src="coui://extradetailingtools/Icons/TransformGizmosTool/GridObjectSize.svg" onSelect={SetPosOffsetFromObject} disabled={selectionCount === 0} />)}
					{GridOffsetRow("GridRotStep", "Tool.TransformGizmoTool.Grid.RotStep", "Tool.TransformGizmoTool.Grid.RotStep.Tooltip", rotOffset, SetRotOffset, rotOffsetLinked, SetRotOffsetLinked)}
				</SectionFoldout>
			</SectionFoldout> */}
			
			<SectionFoldout
				title={translate("Tool.TransformGizmoTool.Grid", "Grid")}
				persistKey="TransformGizmoTool.Grid"
				headerRight={
					<Tooltip tooltip={translate("Tool.TransformGizmoTool.GridEnable.Tooltip", "Snap the object's position and rotation to a fixed grid.")} className={InfoRowSCSS.right}>
						<ToolButton
							selected={gridEnabled}
							onSelect={() => SetGridEnabled(!gridEnabled)}
							src="Media/Tools/Snap Options/ZoneGrid.svg"
						/>
					</Tooltip>
				}
			>
				{GridOffsetRow("GridPosStep", "Tool.TransformGizmoTool.Grid.PosStep", "Tool.TransformGizmoTool.Grid.PosStep.Tooltip", posOffset, SetPosOffset, posOffsetLinked, SetPosOffsetLinked, <ToolButton focusKey={FOCUS_DISABLED$} tooltip={translate("Tool.TransformGizmoTool.Grid.ObjectSize.Tooltip")} src="coui://extradetailingtools/Icons/TransformGizmosTool/GridObjectSize.svg" onSelect={SetPosOffsetFromObject} disabled={selectionCount === 0} />)}
				{GridOffsetRow("GridRotStep", "Tool.TransformGizmoTool.Grid.RotStep", "Tool.TransformGizmoTool.Grid.RotStep.Tooltip", rotOffset, SetRotOffset, rotOffsetLinked, SetRotOffsetLinked)}
				<div className={classNames(InfoRowSCSS.infoRow, styles.gridRow)}>
					<div className={InfoRowSCSS.left}>
						{useLocalAxis
							? translate("Tool.TransformGizmoTool.Grid.LocalInfo", "Local axis: steps are relative to the current position.")
							: translate("Tool.TransformGizmoTool.Grid.WorldInfo", "Global axis: X/Z snap to the world grid, Y is relative.")}
					</div>
				</div>
			</SectionFoldout>

			{/* Same keys and icons as the ObjectTool ExtraSnap. Move only, the object turns to the snapped side. */}
			<SectionFoldout
				title={translate("ExtraSnap.ObjectSideSnapMode.Title", "Object Side Snap Mode")}
				persistKey="TransformGizmoTool.ObjectSide"
				headerRight={
					<Tooltip tooltip={translate("ExtraSnap.ObjectSide.Tooltip", "Snap and align the object flush against the side of the nearest object.")} className={InfoRowSCSS.right}>
						<ToolButton
							selected={objectSideSnapEnabled}
							onSelect={() => SetObjectSideSnapEnabled(!objectSideSnapEnabled)}
							src="Media/Tools/Snap Options/ObjectSide.svg"
						/>
					</Tooltip>
				}
			>
				<BalancedSection title={translate("ExtraSnap.ObjectSideSnapMode.Title", "Object Side Snap Mode")}>
					<ToolButton
						focusKey={FOCUS_DISABLED$}
						tooltip={translate("ExtraSnap.ObjectSide.FreeMove.Tooltip", "Allow free movement of the object without snapping.")}
						src="coui://extradetailingtools/Icons/ExtraSnap/FreeMove.svg"
						selected={objectSideSnapMode === ObjectSideSnapMode.FreeMove}
						disabled={!objectSideSnapEnabled}
						onSelect={() => SetObjectSideSnapMode(ObjectSideSnapMode.FreeMove)}
					/>
					<ToolButton
						focusKey={FOCUS_DISABLED$}
						tooltip={translate("ExtraSnap.ObjectSide.SnapToCenter.Tooltip", "Snap and align the object to the center of the nearest side of the nearest object.")}
						src="coui://extradetailingtools/Icons/ExtraSnap/SnapToCenter.svg"
						selected={objectSideSnapMode === ObjectSideSnapMode.SnapToCenter}
						disabled={!objectSideSnapEnabled}
						onSelect={() => SetObjectSideSnapMode(ObjectSideSnapMode.SnapToCenter)}
					/>
					<ToolButton
						focusKey={FOCUS_DISABLED$}
						tooltip={translate("ExtraSnap.ObjectSide.SnapToCorner.Tooltip", "Snap and align the object flush against the corner of the nearest object.")}
						src="coui://extradetailingtools/Icons/ExtraSnap/SnapToCorner.svg"
						selected={objectSideSnapMode === ObjectSideSnapMode.SnapToCorner}
						disabled={!objectSideSnapEnabled}
						onSelect={() => SetObjectSideSnapMode(ObjectSideSnapMode.SnapToCorner)}
					/>
					<BalancedSectionDivider />
					<ToolButton
						focusKey={FOCUS_DISABLED$}
						tooltip={translate("ExtraSnap.ObjectSide.FollowHeight.Tooltip", "Keep the object at the height of the object it snaps to, instead of putting it on the ground.")}
						src="coui://extradetailingtools/Icons/ExtraSnap/FollowHeight.svg"
						selected={objectSideFollowHeight}
						disabled={!objectSideSnapEnabled}
						onSelect={() => SetObjectSideFollowHeight(!objectSideFollowHeight)}
					/>
				</BalancedSection>
			</SectionFoldout>

			</>
		)

		return result;
	};
}

export const TransformGizmosToolButton = () => 
{
	const activeTool: Tool = useValue(tool.activeTool$);
	const active = activeTool.id == kTransformGizmoToolId

	const { translate } = useLocalization();

	return <>
		<Tooltip tooltip={translate("Tool.TransformGizmoTool.Tooltip", "Tool.TransformGizmoTool.Tooltip")}>
			<Button
				variant="floating"
				src="coui://extradetailingtools/Icons/TransformGizmosTool/Icon.svg"
				tooltipLabel={translate("Tool.TransformGizmoTool.Tooltip", "Tool.TransformGizmoTool.Tooltip")}
				className={classNames(
					styles.panelButtonUM,
					(active) && styles.active
				)}
				selected={active}
				onClick={() =>
					active
						? tool.selectTool("Default Tool")
						: trigger("EDT",  `${kTransformGizmoToolId}.SelectTransformGizmosTool`)
				}
			/>
		</Tooltip>
	</>
}