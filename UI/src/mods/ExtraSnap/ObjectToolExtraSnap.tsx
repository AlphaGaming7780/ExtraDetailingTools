import { SteppedNumberField } from "@game-ui/game/components/tool-options/number-field/stepped-number-field";
import { ToolButton } from "@game-ui/game/components/tool-options/tool-button/tool-button";
import { FOCUS_DISABLED$ } from "@game-ui/common/focus/focus-key";
import { ExtraSnapBase, registerExtraSnapRenderer, setExtraSnap } from "./ExtraSnap";
import { useLocalization } from "cs2/l10n";
import { SectionFoldout } from "mods/Shared/SectionFoldout";
import { SectionOrFoldout } from "mods/Shared/SectionOrFoldout";
import Styles from "mods/Shared/SectionFoldout.module.scss";
import { BalancedSection, BalancedSectionDivider } from "mods/Shared/BalancedSection";
import { ObjectSurfaceTarget, kObjectSurfaceTargets } from "mods/Shared/ObjectSurfaceTargets";

const kObjectToolExtraSnapType = "ExtraDetailingTools.ExtraSnap.ObjectToolSystemExtraSnap";

// Mirrors ObjectToolSystemExtraSnap.ObjectToolExtraSnap in ObjectTool.cs.
enum ObjectToolExtraSnap {
    ObjectSurface = 1 << 0,
    Upright = 1 << 1,
    ObjectSide = 1 << 2,
    FollowRoads = 1 << 3,
}

enum ObjectSideSnapMode {
    FreeMove,
    SnapToCenter,
    SnapToCorner,
}

interface ObjectToolExtra extends ExtraSnapBase {
    ObjectSideSnapMode: ObjectSideSnapMode;
    ObjectSideFollowHeight: boolean;
    ObjectSurfaceTargets: number;
    FollowRoadsOffset: number;
    FollowRoadsMinOffset?: number;
}

// Same steps as the vanilla side offset of the net tool, in meters.
const kFollowRoadsOffsetSteps = [1, 0.5, 0.25, 0.05];
// Mirrors kMaxFollowRoadsOffset in ObjectTool.cs.
const kMaxFollowRoadsOffset = 100;

// Same look as the side offset of the net tool, but the value can also be typed, and be negative.
function FollowRoadsOffset({ offset, minOffset, disabled, onChange }: { offset: number; minOffset: number; disabled: boolean; onChange: (value: number) => void }): JSX.Element {
    const { translate } = useLocalization();

    return <BalancedSection title={translate("Toolbar.PLACEMENT_TITLE", "Placement")}>
        <SteppedNumberField
            id="FollowRoadsOffset"
            value={offset}
            // Not below the middle of the road: going lower changes nothing.
            min={minOffset}
            max={kMaxFollowRoadsOffset}
            onChange={onChange}
            steps={kFollowRoadsOffsetSteps}
            defaultStep={0.5}
            icon="Media/Tools/Snap Options/NetSide.svg"
            isLength
            disabled={disabled}
            tooltip={translate("ExtraSnap.FollowRoads.Offset.Tooltip", "Distance between the side of the road and the objects. A negative value puts them on the road.")}
            decreaseTooltip={translate("Toolbar.DECREASE_SIDE_SNAP_OFFSET", "Decrease offset")}
            increaseTooltip={translate("Toolbar.INCREASE_SIDE_SNAP_OFFSET", "Increase offset")}
            stepTooltip={translate("Toolbar.SIDE_SNAP_OFFSET_STEP", "Offset step")}
        />
    </BalancedSection>;
}

function ObjectToolExtraSnapRenderer(extraSnap: ObjectToolExtra): JSX.Element {
    const { translate } = useLocalization();

    const isAvailable = (flag: ObjectToolExtraSnap) => (extraSnap.SnapOnMask & flag) !== 0;
    const isForced = (flag: ObjectToolExtraSnap) => isAvailable(flag) && (extraSnap.SnapOffMask & flag) === 0;
    const isSelected = (flag: ObjectToolExtraSnap) => (extraSnap.SelectedSnap & flag) !== 0;

    const SetObjectSideSnapMode = (snapMode: ObjectSideSnapMode) =>
    {
        extraSnap.Trigger(`SetObjectSideSnapMode`, snapMode);
    }


    // >>> 0 keeps the mask unsigned like the C# uint.
    const toggleTarget = (target: ObjectSurfaceTarget) => {
        const current = extraSnap.ObjectSurfaceTargets;
        const next = (current & target) !== 0 ? current & ~target : current | target;
        extraSnap.Trigger(`SetObjectSurfaceTargets`, next >>> 0);
    };

    const toggleFlag = (flag: ObjectToolExtraSnap) => {
        const current = extraSnap.SelectedSnap;
        const next = isSelected(flag) ? current & ~flag : current | flag;
        setExtraSnap(next >>> 0);
    };

    return (

        <SectionOrFoldout 
            title={translate("ExtraSnap.Title", "Extra Snap")}
            persistKey="ExtraSnap"
            headerRight={
                <>
                    {isAvailable(ObjectToolExtraSnap.ObjectSurface) ?
                        <ToolButton
                            focusKey={FOCUS_DISABLED$}
                            tooltip={translate("ExtraSnap.ObjectSurface.Tooltip", "Snap to the surface of any object.")}
                            src="Media/Tools/Snap Options/ObjectSurface.svg"
                            selected={isSelected(ObjectToolExtraSnap.ObjectSurface)}
                            disabled={isForced(ObjectToolExtraSnap.ObjectSurface)}
                            onSelect={() => toggleFlag(ObjectToolExtraSnap.ObjectSurface)}
                        /> : <></>
                    }

                    {isAvailable(ObjectToolExtraSnap.Upright) ?
                        <ToolButton
                            focusKey={FOCUS_DISABLED$}
                            tooltip={translate("ExtraSnap.Upright.Tooltip", "Keep the object upright while snapping to a surface.")}
                            src="Media/Tools/Snap Options/Upright.svg"
                            selected={isSelected(ObjectToolExtraSnap.Upright)}
                            disabled={isForced(ObjectToolExtraSnap.Upright)}
                            onSelect={() => toggleFlag(ObjectToolExtraSnap.Upright)}
                        /> : <></>
                    }

                    {isAvailable(ObjectToolExtraSnap.ObjectSide) ?
                        <ToolButton
                            focusKey={FOCUS_DISABLED$}
                            tooltip={translate("ExtraSnap.ObjectSide.Tooltip", "Snap and align the object flush against the side of the nearest object.")}
                            src="Media/Tools/Snap Options/ObjectSide.svg"
                            selected={isSelected(ObjectToolExtraSnap.ObjectSide)}
                            disabled={isForced(ObjectToolExtraSnap.ObjectSide)}
                            onSelect={() => toggleFlag(ObjectToolExtraSnap.ObjectSide)}
                        /> : <></>
                    }

                    {isAvailable(ObjectToolExtraSnap.FollowRoads) ?
                        <ToolButton
                            focusKey={FOCUS_DISABLED$}
                            tooltip={translate("ExtraSnap.FollowRoads.Tooltip", "Place the objects along the side of the roads. The line follows the connected roads, on the side it starts on.")}
                            src="Media/Tools/Snap Options/NetSide.svg"
                            selected={isSelected(ObjectToolExtraSnap.FollowRoads)}
                            disabled={isForced(ObjectToolExtraSnap.FollowRoads)}
                            onSelect={() => toggleFlag(ObjectToolExtraSnap.FollowRoads)}
                        /> : <></>
                    }
                </>
            }
        >

            {isAvailable(ObjectToolExtraSnap.ObjectSurface) ? <BalancedSection
                title={translate("ExtraSnap.ObjectSurfaceTargets.Title", "Object Surface Targets")}
            >
                {kObjectSurfaceTargets.map(({ target, key, icon, tooltip }) =>
                    <ToolButton
                        key={key}
                        focusKey={FOCUS_DISABLED$}
                        tooltip={translate(`ExtraSnap.ObjectSurfaceTargets.${key}.Tooltip`, tooltip)}
                        src={icon}
                        selected={(extraSnap.ObjectSurfaceTargets & target) !== 0}
                        disabled={!isSelected(ObjectToolExtraSnap.ObjectSurface)}
                        onSelect={() => toggleTarget(target)}
                        className={Styles.toolButtonFoldout}
                    />
                )}
            </BalancedSection> : <></> }

            {isAvailable(ObjectToolExtraSnap.ObjectSide) ? <BalancedSection
                title={translate("ExtraSnap.ObjectSideSnapMode.Title", "Object Side Snap Mode")}
            >
                        
                <ToolButton
                    focusKey={FOCUS_DISABLED$}
                    tooltip={translate("ExtraSnap.ObjectSide.FreeMove.Tooltip", "Allow free movement of the object without snapping.")}
                    src="coui://extradetailingtools/Icons/ExtraSnap/FreeMove.svg"
                    selected={extraSnap.ObjectSideSnapMode === ObjectSideSnapMode.FreeMove}
                    disabled={!isSelected(ObjectToolExtraSnap.ObjectSide)}
                    onSelect={() => SetObjectSideSnapMode(ObjectSideSnapMode.FreeMove)}
                    className={Styles.toolButtonFoldout}
                />

                <ToolButton
                    focusKey={FOCUS_DISABLED$}
                    tooltip={translate("ExtraSnap.ObjectSide.SnapToCenter.Tooltip", "Snap and align the object to the center of the nearest side of the nearest object.")}
                    src="coui://extradetailingtools/Icons/ExtraSnap/SnapToCenter.svg"
                    selected={extraSnap.ObjectSideSnapMode === ObjectSideSnapMode.SnapToCenter}
                    disabled={!isSelected(ObjectToolExtraSnap.ObjectSide)}
                    onSelect={() => SetObjectSideSnapMode(ObjectSideSnapMode.SnapToCenter)}
                    className={Styles.toolButtonFoldout}
                />

                <ToolButton
                    focusKey={FOCUS_DISABLED$}
                    tooltip={translate("ExtraSnap.ObjectSide.SnapToCorner.Tooltip", "Snap and align the object flush against the corner of the nearest object.")}
                    src="coui://extradetailingtools/Icons/ExtraSnap/SnapToCorner.svg"
                    selected={extraSnap.ObjectSideSnapMode === ObjectSideSnapMode.SnapToCorner}
                    disabled={!isSelected(ObjectToolExtraSnap.ObjectSide)}
                    onSelect={() => SetObjectSideSnapMode(ObjectSideSnapMode.SnapToCorner)}
                    className={Styles.toolButtonFoldout}
                />

                <BalancedSectionDivider />
                <ToolButton
                    focusKey={FOCUS_DISABLED$}
                    tooltip={translate("ExtraSnap.ObjectSide.FollowHeight.Tooltip", "Keep the object at the height of the object it snaps to, instead of putting it on the ground.")}
                    src="coui://extradetailingtools/Icons/ExtraSnap/FollowHeight.svg"
                    selected={extraSnap.ObjectSideFollowHeight}
                    disabled={!isSelected(ObjectToolExtraSnap.ObjectSide)}
                    onSelect={() => extraSnap.Trigger(`SetObjectSideFollowHeight`, !extraSnap.ObjectSideFollowHeight)}
                    className={Styles.toolButtonFoldout}
                />
                        
            </BalancedSection> : <></> }

            {isAvailable(ObjectToolExtraSnap.FollowRoads) ? <FollowRoadsOffset
                offset={extraSnap.FollowRoadsOffset}
                minOffset={extraSnap.FollowRoadsMinOffset ?? -kMaxFollowRoadsOffset}
                disabled={!isSelected(ObjectToolExtraSnap.FollowRoads)}
                onChange={(value) => extraSnap.Trigger(`SetFollowRoadsOffset`, value)}
            /> : <></> }

        </SectionOrFoldout>
    );
}

registerExtraSnapRenderer(kObjectToolExtraSnapType, ObjectToolExtraSnapRenderer);
