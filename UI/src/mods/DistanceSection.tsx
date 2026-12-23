import { bindValue, trigger, useValue } from "cs2/api";
import { useLocalization } from "cs2/l10n";
import { TooltipLayout } from "@game-ui/common/tooltip/description-tooltip/description-tooltip";
import { SteppedNumberField } from "@game-ui/game/components/tool-options/number-field/stepped-number-field";
import { BalancedSection } from "./Shared/BalancedSection";

// The distance is a multiple of the scale, which is about the size of the selected object.
const distance$ = bindValue<number>("tool", "distance", 1);
const distanceScale$ = bindValue<number>("tool", "distanceScale", 1);

const kDistanceSteps = [5, 1, 0.5, 0.1];
// Times the scale. The game has 1 and 6.
// Mirrors kMinDistance in ObjectToolDistance.cs: the tool ignores anything lower.
const kMinDistance = 0.9;
const kMaxDistance = 10;

// Replaces the game's distance slider (line and curve modes of the object tool), with wider limits.
function DistanceSection(): JSX.Element {
    const { translate } = useLocalization();
    const distance = useValue(distance$);
    const scale = useValue(distanceScale$);

    const min = kMinDistance * scale;
    const max = kMaxDistance * scale;
    const value = Math.min(max, Math.max(min, distance * scale));

    return <BalancedSection title={translate("Toolbar.TOOL_MODE_DISTANCE", "Distance")}>
        <SteppedNumberField
            id="ObjectToolDistance"
            value={value}
            min={min}
            max={max}
            onChange={(v) => trigger("tool", "setDistance", v / scale)}
            steps={kDistanceSteps}
            defaultStep={0.5}
            icon="Media/Tools/Object Tool/ToolDistance.svg"
            isLength
            fractionDigits={2}
            tooltip={<TooltipLayout
                title={translate("ToolOptions.TOOLTIP_TITLE_DISTANCE", "Distance")}
                description={translate("ToolOptions.TOOLTIP_DESCRIPTION_DISTANCE", "Change the distance between objects.")}
            />}
            stepTooltip={translate("TransformPanel.step", "Step")}
        />
    </BalancedSection>;
}

export const ReplaceDistanceSection = () => DistanceSection;
