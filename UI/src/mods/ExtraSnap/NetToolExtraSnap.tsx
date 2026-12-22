import { Section } from "@game-ui/game/components/tool-options/mouse-tool-options/mouse-tool-options";
import { ToolButton } from "@game-ui/game/components/tool-options/tool-button/tool-button";
import { FOCUS_DISABLED$ } from "@game-ui/common/focus/focus-key";
import { ExtraSnapBase, registerExtraSnapRenderer, setExtraSnap } from "./ExtraSnap";
import { useLocalization } from "cs2/l10n";
import { SectionOrFoldout } from "mods/Shared/SectionOrFoldout";
import Styles from "mods/Shared/SectionFoldout.module.scss";
import { BalancedSection } from "mods/Shared/BalancedSection";

const kNetToolExtraSnapType = "ExtraDetailingTools.ExtraSnap.NetToolSystemExtraSnap";

// Mirrors NetToolSystemExtraSnap.NetToolExtraSnap in NetTool.cs.
enum NetToolExtraSnap {
    ObjectEdge = 1 << 0,
}

// Mirrors NetToolSystemExtraSnap.ObjectEdgeTarget in NetTool.cs.
enum ObjectEdgeTarget {
    Objects = 1 << 0,
    Surfaces = 1 << 1,
}

const kObjectEdgeTargets: { target: ObjectEdgeTarget, key: string, icon: string, tooltip: string }[] = [
    { target: ObjectEdgeTarget.Objects, key: "Objects", icon: "Media/Game/Icons/Props.svg", tooltip: "Snap along the sides of props and buildings." },
    { target: ObjectEdgeTarget.Surfaces, key: "Surfaces", icon: "Media/Game/Icons/SurfaceAreaTool.svg", tooltip: "Snap along the edges of surfaces." },
];

interface NetToolExtra extends ExtraSnapBase {
    ObjectEdgeTargets: number;
}

function NetToolExtraSnapRenderer(extraSnap: NetToolExtra): JSX.Element {
    const { translate } = useLocalization();

    const isAvailable = (flag: NetToolExtraSnap) => (extraSnap.SnapOnMask & flag) !== 0;
    const isForced = (flag: NetToolExtraSnap) => isAvailable(flag) && (extraSnap.SnapOffMask & flag) === 0;
    const isSelected = (flag: NetToolExtraSnap) => (extraSnap.SelectedSnap & flag) !== 0;

    if (!isAvailable(NetToolExtraSnap.ObjectEdge)) return <></>;

    // >>> 0 keeps the mask unsigned like the C# uint.
    const toggleTarget = (target: ObjectEdgeTarget) => {
        const current = extraSnap.ObjectEdgeTargets;
        const next = (current & target) !== 0 ? current & ~target : current | target;
        extraSnap.Trigger(`SetObjectEdgeTargets`, next >>> 0);
    };

    const toggleFlag = (flag: NetToolExtraSnap) => {
        const current = extraSnap.SelectedSnap;
        const next = isSelected(flag) ? current & ~flag : current | flag;
        setExtraSnap(next >>> 0);
    };

    return (
        <SectionOrFoldout
            title={translate("ExtraSnap.Title", "Extra Snap")}
            persistKey="ExtraSnap"
            headerRight={
                <ToolButton
                    focusKey={FOCUS_DISABLED$}
                    tooltip={translate("ExtraSnap.ObjectEdge.Tooltip", "Snap along the edges of props, buildings and surfaces, at the side snap offset.")}
                    src="Media/Tools/Snap Options/ObjectSide.svg"
                    selected={isSelected(NetToolExtraSnap.ObjectEdge)}
                    disabled={isForced(NetToolExtraSnap.ObjectEdge)}
                    onSelect={() => toggleFlag(NetToolExtraSnap.ObjectEdge)}
                />
            }
        >
            <BalancedSection title={translate("ExtraSnap.ObjectEdgeTargets.Title", "Object Edge Targets")}>
                {kObjectEdgeTargets.map(({ target, key, icon, tooltip }) =>
                    <ToolButton
                        key={key}
                        focusKey={FOCUS_DISABLED$}
                        tooltip={translate(`ExtraSnap.ObjectEdgeTargets.${key}.Tooltip`, tooltip)}
                        src={icon}
                        selected={(extraSnap.ObjectEdgeTargets & target) !== 0}
                        disabled={!isSelected(NetToolExtraSnap.ObjectEdge)}
                        onSelect={() => toggleTarget(target)}
                        className={Styles.toolButtonFoldout}
                    />
                )}
            </BalancedSection>
        </SectionOrFoldout>
    );
}

registerExtraSnapRenderer(kNetToolExtraSnapType, NetToolExtraSnapRenderer);
