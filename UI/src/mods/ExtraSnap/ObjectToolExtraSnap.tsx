import { Section } from "@game-ui/game/components/tool-options/mouse-tool-options/mouse-tool-options";
import { ToolButton } from "@game-ui/game/components/tool-options/tool-button/tool-button";
import { FOCUS_DISABLED$ } from "@game-ui/common/focus/focus-key";
import { ExtraSnapBase, registerExtraSnapRenderer, setExtraSnap } from "./ExtraSnap";
import { useLocalization } from "cs2/l10n";
import { SectionFoldout } from "mods/Shared/SectionFoldout";
import { SectionOrFoldout } from "mods/Shared/SectionOrFoldout";
import Styles from "mods/Shared/SectionFoldout.module.scss";

const kObjectToolExtraSnapType = "ExtraDetailingTools.ExtraSnap.ObjectToolSystemExtraSnap";

// Mirrors ObjectToolSystemExtraSnap.ObjectToolExtraSnap in ObjectTool.cs.
enum ObjectToolExtraSnap {
    ObjectSurface = 1 << 0,
    Upright = 1 << 1,
    ObjectSide = 1 << 2,
}

enum ObjectSideSnapMode {
    FreeMove,
    SnapToCenter,
    SnapToCorner,
}

// Mirrors ObjectToolSystemExtraSnap.ObjectSurfaceTarget in ObjectTool.cs.
enum ObjectSurfaceTarget {
    Objects = 1 << 0,
    Decals = 1 << 1,
    Roads = 1 << 3,
    RoadWalls = 1 << 4,
    Pathways = 1 << 5,
    Tracks = 1 << 6,
    NetFences = 1 << 7,
    Water = 1 << 8,
}

// Same icons as the Transform Tool raycast filters where there is one.
const kObjectSurfaceTargets: { target: ObjectSurfaceTarget, key: string, icon: string, tooltip: string }[] = [
    { target: ObjectSurfaceTarget.Objects, key: "Objects", icon: "Media/Game/Icons/Props.svg", tooltip: "Snap to props and buildings." },
    { target: ObjectSurfaceTarget.Decals, key: "Decals", icon: "Media/Game/Icons/PropsDecals.svg", tooltip: "Snap to decals." },
    { target: ObjectSurfaceTarget.Roads, key: "Roads", icon: "Media/Game/Icons/Roads.svg", tooltip: "Snap to the top of roads, also on bridges." },
    { target: ObjectSurfaceTarget.RoadWalls, key: "RoadWalls", icon: "Media/Game/Icons/QuaySmall01.svg", tooltip: "Snap to the side walls of raised roads and the retaining walls of lowered roads." },
    { target: ObjectSurfaceTarget.Pathways, key: "Pathways", icon: "Media/Game/Icons/Pathways.svg", tooltip: "Snap to pedestrian paths." },
    { target: ObjectSurfaceTarget.Tracks, key: "Tracks", icon: "Media/Game/Icons/Train.svg", tooltip: "Snap to train, tram and subway tracks." },
    { target: ObjectSurfaceTarget.NetFences, key: "NetFences", icon: "Media/Game/Icons/Fences/LowWoodenPicketFence.svg", tooltip: "Snap to fences and hedges." },
    { target: ObjectSurfaceTarget.Water, key: "Water", icon: "Media/Game/Icons/Water.svg", tooltip: "Snap to the water surface." },
];

interface ObjectToolExtra extends ExtraSnapBase {
    ObjectSideSnapMode: ObjectSideSnapMode;
    ObjectSideFollowHeight: boolean;
    ObjectSurfaceTargets: number;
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
                </>
            }
        >

            {isAvailable(ObjectToolExtraSnap.ObjectSurface) ? <Section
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
            </Section> : <></> }

            {isAvailable(ObjectToolExtraSnap.ObjectSide) ? <Section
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

                <ToolButton
                    focusKey={FOCUS_DISABLED$}
                    tooltip={translate("ExtraSnap.ObjectSide.FollowHeight.Tooltip", "Keep the object at the height of the object it snaps to, instead of putting it on the ground.")}
                    src="coui://extradetailingtools/Icons/ExtraSnap/FollowHeight.svg"
                    selected={extraSnap.ObjectSideFollowHeight}
                    disabled={!isSelected(ObjectToolExtraSnap.ObjectSide)}
                    onSelect={() => extraSnap.Trigger(`SetObjectSideFollowHeight`, !extraSnap.ObjectSideFollowHeight)}
                    className={Styles.toolButtonFoldout}
                />
                        
            </Section> : <></> }

        </SectionOrFoldout>
    );
}

registerExtraSnapRenderer(kObjectToolExtraSnapType, ObjectToolExtraSnapRenderer);
