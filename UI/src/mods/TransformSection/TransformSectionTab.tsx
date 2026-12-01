import { bindValue } from "cs2/api";
import { useLocalization } from "cs2/l10n";
import { ModuleRegistry } from "cs2/modding";
import type { SelectedInfoPanelTabDefinition, SelectedInfoPanelTabId } from "@game-ui/game/components/selected-info-panel/selected-info-panel-tabs";
import { selectedInfo } from "cs2/bindings";
import { kGroupName } from "BindingConst";

const kTabsModule = "game-ui/game/components/selected-info-panel/selected-info-panel-tabs.tsx";
const kTransformSectionType = "ExtraDetailingTools.Systems.UI.TransformSection";
const kTransformTabId = "ExtraDetailingTools.TransformTab";

// Settings.TransformSectionInOwnTab, sent by TransformSection.cs.
const inOwnTab$ = bindValue<boolean>(kGroupName, "TransformSection.InOwnTab", false);

const TransformTabTooltip = () => {
	const { translate } = useLocalization();
	return <>{translate("SelectedInfoPanel.TransformTab", "Transform Tool")}</>;
};

const transformTab: SelectedInfoPanelTabDefinition = {
	id: kTransformTabId,
	icon: "coui://extradetailingtools/Icons/TransformGizmosTool/Icon.svg",
	tooltip: <TransformTabTooltip />,
	isVisible: (visibility) => visibility.hasSections,
};

const addTransformTab = (tabs: SelectedInfoPanelTabDefinition[]): SelectedInfoPanelTabDefinition[] => {
	const developerIndex = tabs.findIndex((tab) => tab.id === selectedInfo.SelectedInfoPanelTab.Developer);
	const index = developerIndex === -1 ? tabs.length : developerIndex;
	return [...tabs.slice(0, index), transformTab, ...tabs.slice(index)];
};

const extendGetSectionTab = (getSectionTab: (sectionType: string) => SelectedInfoPanelTabId) =>
	(sectionType: string): SelectedInfoPanelTabId =>
		sectionType === kTransformSectionType && inOwnTab$.value ? kTransformTabId : getSectionTab(sectionType);

/** Adds the Transform tab to the selected info panel. TransformSection goes in it when the setting is on. */
export const registerTransformSectionTab = (moduleRegistry: ModuleRegistry) => {
	// Keep the binding subscribed so `value` stays up to date outside of components.
	inOwnTab$.subscribe();

	// `as any`: the cs2/modding types only accept component extensions.
	moduleRegistry.extend(kTabsModule, "SELECTED_INFO_PANEL_TABS", addTransformTab as any);
	moduleRegistry.extend(kTabsModule, "getSectionTab", extendGetSectionTab as any);
};
