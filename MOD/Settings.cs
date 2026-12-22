using Colossal.IO.AssetDatabase;
using Game.Input;
using Game.Modding;
using Game.Settings;

namespace ExtraDetailingTools
{
    [FileLocation("ModsSettings\\" + nameof(ExtraDetailingTools))]
    [SettingsUIGroupOrder(kQOLGroup, kVanillaAssetsGroup, kKeybindingGroup, kQuickActionsGroup)]
    [SettingsUIShowGroupName(kQOLGroup, kVanillaAssetsGroup, kKeybindingGroup, kQuickActionsGroup)]
    [SettingsUIKeyboardAction(nameof(OpenTransformTool), Usages.kDefaultUsage, Usages.kEditorUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(nameof(ToggleShowMarker), Usages.kDefaultUsage, Usages.kEditorUsage)]
    [SettingsUIKeyboardAction(nameof(EnterMoveBinding), "EDT.InTransformTool", Usages.kDefaultUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(nameof(EnterRotateBinding), "EDT.InTransformTool", Usages.kDefaultUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(nameof(UndoBinding), "EDT.InTransformTool", Usages.kDefaultUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(nameof(RedoBinding), "EDT.InTransformTool", Usages.kDefaultUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(nameof(DuplicateBinding), "EDT.InTransformTool", Usages.kDefaultUsage, Usages.kToolUsage)]
    [SettingsUIMouseAction(nameof(AddToSelectionBinding), "EDT.InTransformTool", Usages.kDefaultUsage, Usages.kToolUsage)]
    [SettingsUIMouseAction(nameof(SetPrimaryBinding), "EDT.InTransformTool", Usages.kDefaultUsage, Usages.kToolUsage)]
    internal class Settings : ModSetting
    {   

        public const string kMainSection = "Main";
        public const string kTTTSection = "TransformTool";

        public const string kQOLGroup = "QOL";
        public const string kKeybindingGroup = "KeyBinding";
        public const string kQuickActionsGroup = "QuickActions";
        public const string kVanillaAssetsGroup = "VanillaAssets";

        public Settings(IMod mod) : base(mod)
        {
        }

        [SettingsUIKeyboardBinding(BindingKeyboard.M, nameof(ToggleShowMarker), ctrl: true)]
        [SettingsUISection(kMainSection, kQOLGroup)]
        public ProxyBinding ToggleShowMarker { get; set; }

        [SettingsUISection(kMainSection, kQOLGroup)]
        public bool TransformSectionInOwnTab { get; set; }

        // Applied at once: EditEntities puts the assets back in their game category and places them again.
        [SettingsUISection(kMainSection, kVanillaAssetsGroup)]
        public VanillaAssetPlacement SurfacesPlacement { get; set; } = VanillaAssetPlacement.Add;

        [SettingsUISection(kMainSection, kVanillaAssetsGroup)]
        public VanillaAssetPlacement DecalsPlacement { get; set; } = VanillaAssetPlacement.Add;

        [SettingsUISection(kMainSection, kVanillaAssetsGroup)]
        public VanillaAssetPlacement NetLanesPlacement { get; set; } = VanillaAssetPlacement.Add;

        [SettingsUIKeyboardBinding(BindingKeyboard.L, nameof(OpenTransformTool))]
        [SettingsUISection(kTTTSection, kKeybindingGroup)]
        public ProxyBinding OpenTransformTool { get; set; }

        [SettingsUIKeyboardBinding(BindingKeyboard.K, nameof(EnterMoveBinding))]
        [SettingsUISection(kTTTSection, kKeybindingGroup)]
        public ProxyBinding EnterMoveBinding { get; set; }

        [SettingsUIKeyboardBinding(BindingKeyboard.J,actionName: nameof(EnterRotateBinding))]
        [SettingsUISection(kTTTSection, kKeybindingGroup)]
        public ProxyBinding EnterRotateBinding { get; set; }

        [SettingsUIKeyboardBinding(BindingKeyboard.Z, nameof(UndoBinding), ctrl: true)]
        [SettingsUISection(kTTTSection, kKeybindingGroup, kQuickActionsGroup)]
        public ProxyBinding UndoBinding { get; set; }

        [SettingsUIKeyboardBinding(BindingKeyboard.Y, nameof(RedoBinding), ctrl: true)]
        [SettingsUISection(kTTTSection, kKeybindingGroup, kQuickActionsGroup)]
        public ProxyBinding RedoBinding { get; set; }

        [SettingsUIKeyboardBinding(BindingKeyboard.D, nameof(DuplicateBinding), ctrl: true)]
        [SettingsUISection(kTTTSection, kKeybindingGroup, kQuickActionsGroup)]
        public ProxyBinding DuplicateBinding { get; set; }

        [SettingsUIMouseBinding(BindingMouse.Left, nameof(AddToSelectionBinding), shift: true)]
        [SettingsUISection(kTTTSection, kKeybindingGroup)]
        public ProxyBinding AddToSelectionBinding { get; set; }

        [SettingsUIMouseBinding(BindingMouse.Left, nameof(SetPrimaryBinding), alt: true)]
        [SettingsUISection(kTTTSection, kKeybindingGroup)]
        public ProxyBinding SetPrimaryBinding { get; set; }

        [SettingsUISection(kTTTSection, kQOLGroup)]
        [SettingsUISlider(min = 50f, max = 500f, step = 10f, unit = "integer")]
        public int HandleScreenSize { get; set; } = 150;

        public override void SetDefaults()
        {
            HandleScreenSize = 150;
            TransformSectionInOwnTab = false;
            SurfacesPlacement = VanillaAssetPlacement.Add;
            DecalsPlacement = VanillaAssetPlacement.Add;
            NetLanesPlacement = VanillaAssetPlacement.Add;
        }
    }

    /// <summary>
    /// Where a vanilla asset that already has a category in the game's menus goes.
    /// An asset with no category of its own (only shown by EDT) always goes to the Extra Assets Menu (EAM).
    /// </summary>
    internal enum VanillaAssetPlacement
    {
        /// <summary>Stays in its game category and also shows in the Extra Assets Menu.</summary>
        Add,
        /// <summary>Moves from its game category to the Extra Assets Menu.</summary>
        Replace,
        /// <summary>Stays in its game category only.</summary>
        Keep,
    }
}
