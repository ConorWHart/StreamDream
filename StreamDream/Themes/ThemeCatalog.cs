using System.Windows.Controls;
using System.Windows.Media;

namespace StreamDream.Themes
{
    /// <summary>
    /// A selectable theme. The caption colours tint the Windows title bar (Windows 11 only);
    /// null leaves the system colours.
    /// </summary>
    public sealed record ThemeInfo(string Id, string Name, Func<UserControl> Create, Color? CaptionColor = null, Color? CaptionTextColor = null)
    {
        public string PreviewSource => $"pack://application:,,,/Themes/Previews/{Id}.png";
    }

    public static class ThemeCatalog
    {
        // To add a theme: create its UserControl, bind it to AppState, add a preview image
        // named after its id, and list it here. The picker shows this list in order.
        public static IReadOnlyList<ThemeInfo> All { get; } = new[]
        {
            new ThemeInfo("original", "Original", () => new OriginalTheme()),
            new ThemeInfo("lights-out", "Lights Out", () => new LightsOutTheme(), Rgb(0x122A5C), Rgb(0xDBE7FF)),
            new ThemeInfo("flip-clock", "Flip Clock", () => new FlipClockTheme(), Rgb(0x6F1B14), Rgb(0xFFE9D8)),
            new ThemeInfo("sundown", "Sundown", () => new SundownTheme(), Rgb(0x7A2A5C), Rgb(0xFFFFFF)),
            new ThemeInfo("last-show", "Last Show", () => new LastShowTheme(), Rgb(0x150E3A), Rgb(0xF3DCF0)),
            new ThemeInfo("patchwork", "Patchwork", () => new PatchworkTheme(), Rgb(0x241D2E), Rgb(0xF0E4CD)),
            new ThemeInfo("campfire", "Campfire", () => new CampfireTheme(), Rgb(0x0F1C2E), Rgb(0xF3E6CC)),
            new ThemeInfo("bedtime-quest", "Bedtime Quest", () => new BedtimeQuestTheme(), Rgb(0x10121F), Rgb(0xE9DFB8)),
        };

        /// <summary>The theme with this id, or the original one if the id is missing or unknown.</summary>
        public static ThemeInfo Find(string? id) => All.FirstOrDefault(t => t.Id == id) ?? All[0];

        private static Color Rgb(int value) => Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }
}
