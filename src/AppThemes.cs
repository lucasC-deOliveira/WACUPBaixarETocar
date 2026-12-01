using System;
using System.Drawing;
using System.Linq;

internal sealed class AppTheme
{
    internal readonly string Id;
    internal readonly string Name;
    internal readonly bool Dark;
    internal readonly Color Canvas;
    internal readonly Color Surface;
    internal readonly Color Field;
    internal readonly Color Edge;
    internal readonly Color Ink;
    internal readonly Color Muted;
    internal readonly Color Accent;
    internal readonly Color AccentInk;

    internal AppTheme(string id, string name, string background, string card, string accent, bool dark)
    {
        Id = id;
        Name = name;
        Dark = dark;
        Canvas = ColorTranslator.FromHtml(background);
        Surface = ColorTranslator.FromHtml(card);
        Accent = ColorTranslator.FromHtml(accent);
        Field = Blend(Canvas, Surface, 0.54);
        Edge = Blend(Surface, Accent, dark ? 0.30 : 0.20);
        Ink = ColorTranslator.FromHtml(dark ? "#F4F0FA" : "#17141D");
        Muted = Blend(Ink, Canvas, 0.43);
        AccentInk = RelativeLuminance(Accent) > 0.179 ? Color.FromArgb(18, 16, 22) : Color.White;
    }

    private static Color Blend(Color a, Color b, double amount)
    {
        return Color.FromArgb(
            (int)Math.Round(a.R + (b.R - a.R) * amount),
            (int)Math.Round(a.G + (b.G - a.G) * amount),
            (int)Math.Round(a.B + (b.B - a.B) * amount));
    }

    private static double RelativeLuminance(Color color)
    {
        Func<int, double> channel = value => {
            double component = value / 255.0;
            return component <= 0.04045 ? component / 12.92 : Math.Pow((component + 0.055) / 1.055, 2.4);
        };
        return 0.2126 * channel(color.R) + 0.7152 * channel(color.G) + 0.0722 * channel(color.B);
    }
}

internal static class AppThemes
{
    internal const string DefaultId = "violet";

    internal static readonly AppTheme[] All = {
        new AppTheme("violet", "Violeta", "#141218", "#201D27", "#C8A4FF", true),
        new AppTheme("scarlet-night", "Scarlet Night", "#1a0a0a", "#260f0f", "#FA1E4E", true),
        new AppTheme("ultraviolet", "Ultraviolet", "#0f0a1a", "#160f26", "#9D4EDD", true),
        new AppTheme("deep-teal", "Deep Teal", "#091a19", "#0f2625", "#00F5D4", true),
        new AppTheme("electric-lime", "Electric Lime", "#091409", "#0e1f0e", "#39FF14", true),
        new AppTheme("purple-haze", "Purple Haze", "#18151d", "#221d2b", "#6B4DAB", true),
        new AppTheme("subzero", "Subzero", "#12161d", "#1a2330", "#00C8FF", true),
        new AppTheme("rose-quartz", "Rose Quartz", "#1a171b", "#242028", "#F7CAC9", true),
        new AppTheme("white-wolf", "White Wolf", "#121212", "#1c1c1c", "#E6E6E6", true),
        new AppTheme("cyber-neon", "Cyber Neon", "#0b0f1a", "#161b2d", "#FF008C", true),
        new AppTheme("night-city", "Night City", "#0f0f0a", "#1a1a0d", "#FCEE0A", true),
        new AppTheme("jinx", "Jinx", "#082046", "#1a1f2b", "#C000B2", true),
        new AppTheme("hackerman", "Hackerman", "#0b0c16", "#1a1d2b", "#28C23C", true),
        new AppTheme("scarlet-day", "Scarlet Day", "#fafafa", "#ffffff", "#E01A4F", false),
        new AppTheme("neon-frost", "Neon Frost", "#f0f6fb", "#ffffff", "#0284C7", false),
        new AppTheme("cyber-quartz", "Cyber Quartz", "#f4f0fb", "#ffffff", "#7B2CBF", false),
        new AppTheme("digital-mint", "Digital Mint", "#f0faf6", "#ffffff", "#059669", false)
    };

    internal static AppTheme Find(string id)
    {
        return All.FirstOrDefault(theme => String.Equals(theme.Id, id, StringComparison.OrdinalIgnoreCase)) ??
            All.First(theme => theme.Id == DefaultId);
    }
}
