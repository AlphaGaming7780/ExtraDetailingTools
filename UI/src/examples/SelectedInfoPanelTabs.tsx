// Example, not used by the mod (EDT's version is mods/TransformSection/TransformSectionTab.tsx).
//
// Since 1.6.5f1 the Selected Info Panel (SIP) tabs are data driven, in
// "game-ui/game/components/selected-info-panel/selected-info-panel-tabs.tsx" (types in GameUI):
//
//   SELECTED_INFO_PANEL_TABS : { id, icon, tooltip, sections?, isVisible(visibility) }[]
//   getSectionTab(__Type)    : returns the tab id a section is shown in (Default if unknown)
//   useVisibleTabs, SelectedInfoPanelTabButton
//
// The old `CUSTOMIZE_TAB_SECTIONS` export (selected-info-sections.tsx) is gone.
//
// Notes:
// - Tabs only exist in the UI: the C# side only sends the top, middle and bottom sections.
// - Only sections added with `AddMiddleSection` (C#) are split into tabs. Top sections are only
//   shown in the Default tab, bottom sections are always shown.
// - `getSectionTab` uses a map built once from SELECTED_INFO_PANEL_TABS when the game UI loads,
//   so adding a section to a tab's `sections` array does nothing: extend `getSectionTab` instead.
// - A tab with `isVisible: (visibility) => visibility.hasSections` is shown only when at least one
//   of the selected object's middle sections returns its id from `getSectionTab`.
// - The Leisure, Pathfind, Utilities, Maintenance and Developer tabs are only visible with the
//   "Show developer info in SIP" debug option: a section put in them is hidden for players.

import { ModuleRegistry } from "cs2/modding";
import { selectedInfo } from "cs2/bindings";
import type { SelectedInfoPanelTabDefinition, SelectedInfoPanelTabId } from "@game-ui/game/components/selected-info-panel/selected-info-panel-tabs";

const kTabsModule = "game-ui/game/components/selected-info-panel/selected-info-panel-tabs.tsx";

// The section's `__Type`: the full name of its C# class.
const kMySectionType = "MyMod.Systems.MySection";
const kMyTabId = "MyMod.MyTab";

type GetSectionTab = (sectionType: string) => SelectedInfoPanelTabId;

// Example 1: show a section in an existing tab (here the Visual customization tab).
const moveToCustomizeTab = (getSectionTab: GetSectionTab): GetSectionTab =>
	(sectionType) => sectionType === kMySectionType ? selectedInfo.SelectedInfoPanelTab.Customize : getSectionTab(sectionType);

export const registerSectionInCustomizeTab = (moduleRegistry: ModuleRegistry) => {
	// `as any`: the cs2/modding types only accept component extensions.
	moduleRegistry.extend(kTabsModule, "getSectionTab", moveToCustomizeTab as any);
};

// Example 2: add a new tab and show a section in it.
const myTab: SelectedInfoPanelTabDefinition = {
	id: kMyTabId,
	icon: "Media/Glyphs/Gear.svg",
	tooltip: "My tab",
	isVisible: (visibility) => visibility.hasSections,
};

// Insert before the Developer tab so it stays last.
const addMyTab = (tabs: SelectedInfoPanelTabDefinition[]): SelectedInfoPanelTabDefinition[] => {
	const developerIndex = tabs.findIndex((tab) => tab.id === selectedInfo.SelectedInfoPanelTab.Developer);
	const index = developerIndex === -1 ? tabs.length : developerIndex;
	return [...tabs.slice(0, index), myTab, ...tabs.slice(index)];
};

const moveToMyTab = (getSectionTab: GetSectionTab): GetSectionTab =>
	(sectionType) => sectionType === kMySectionType ? kMyTabId : getSectionTab(sectionType);

export const registerSectionInMyTab = (moduleRegistry: ModuleRegistry) => {
	moduleRegistry.extend(kTabsModule, "SELECTED_INFO_PANEL_TABS", addMyTab as any);
	moduleRegistry.extend(kTabsModule, "getSectionTab", moveToMyTab as any);
};
