
namespace ExtraDetailingTools
{
    internal class Surfaces
    {
        internal static string GetCatByRendererPriority(int i)
        {
            return i switch
            {
                -100 => "Ground",
                -99 => "Grass",
                -98 => "Sand",
                -97 => "Concrete",
                -96 => "Pavement",
                -95 => "Tiles",
                // Park and bike path surfaces (1.6.5f1+): one priority each, in the order of the game's Surfaces menu.
                -94 => "Brick",     // Park Brick Surface 01
                -93 => "Concrete",  // Park Concrete Surface 01
                -92 => "Ground",    // Park Dirt Surface 01
                -91 => "Pavement",  // Park Resin Surface 01
                -90 => "Misc",      // Park Rubber Surface 01
                -89 => "Rock",      // Park Stone Surface 01
                -88 => "Rock",      // Park Stone Surface 02
                -87 => "Wood",      // Park Woodchip Surface 01
                -86 => "Pavement",  // Biking Surface 01
                _ => "Misc"
            };
        }
    }
}
