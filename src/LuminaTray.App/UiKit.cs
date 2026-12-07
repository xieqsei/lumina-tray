using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace LuminaTray.App;

internal sealed record Palette(
    bool IsDark,
    Color PanelBackground,
    Color PanelStroke,
    Color CardBackground,
    Color CardStroke,
    Color TextPrimary,
    Color TextSecondary,
    Color Accent,
    Color PageBackground,
    Color SidebarBackground,
    Color CardSolid,
    Color NavSelected,
    Color NavHover)
{
    private static Color Rgba(byte a, byte r, byte g, byte b) => Color.FromArgb(a, r, g, b);

    public static Palette For(bool dark) => dark
        ? new Palette(
            true,
            Rgba(238, 22, 26, 32),
            Rgba(30, 255, 255, 255),
            Rgba(16, 76, 194, 255),
            Rgba(26, 255, 255, 255),
            Rgba(255, 240, 246, 252),
            Rgba(160, 220, 233, 245),
            Rgba(255, 76, 194, 255),
            Rgba(250, 32, 32, 32),
            Rgba(240, 39, 39, 39),
            Rgba(252, 44, 44, 44),
            Rgba(255, 62, 62, 62),
            Rgba(90, 255, 255, 255))
        : new Palette(
            false,
            Rgba(240, 247, 250, 255),
            Rgba(26, 15, 40, 80),
            Rgba(14, 14, 165, 233),
            Rgba(24, 15, 40, 80),
            Rgba(255, 26, 32, 44),
            Rgba(158, 26, 32, 44),
            Rgba(255, 14, 165, 233),
            Rgba(255, 255, 255, 255),
            Rgba(246, 246, 246, 255),
            // Windows 11 Fluent 卡片底色 #F9F9F9
            Rgba(255, 249, 249, 249),
            Rgba(233, 233, 233, 255),
            Rgba(60, 0, 0, 0));

    public ElementTheme ElementTheme => IsDark ? ElementTheme.Dark : ElementTheme.Light;
}

internal static class UiKit
{
    private const string IconFont = "Segoe Fluent Icons";

    /// <summary>WinUI 3 / Windows 11 的正文可变字体（不存在时自动回退 Segoe UI）。</summary>
    public static readonly FontFamily FontText = new("Segoe UI Variable Text");
    /// <summary>大标题用的可变字体（光学字号更大）。</summary>
    public static readonly FontFamily FontDisplay = new("Segoe UI Variable Display");
    internal const string GlyphBrightness = "\uE706";
    internal const string GlyphContrast = "\uE793";
    internal const string GlyphVolume = "\uE767";
    internal const string GlyphSettings = "\uE713";
    internal const string GlyphRefresh = "\uE72C";
    internal const string GlyphAll = "\uE8B7";
    internal const string GlyphExit = "\uE7E8";

    public static SolidColorBrush Brush(Color color) => new(color);

    public static TextBlock Text(string text, double size, Color color, bool semiBold = false)
    {
        return new TextBlock
        {
            Text = text,
            FontFamily = FontText,
            FontSize = size,
            Foreground = Brush(color),
            FontWeight = semiBold ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
    }

    public static TextBlock Glyph(string glyph, double size, Color color)
    {
        return new TextBlock
        {
            Text = glyph,
            FontFamily = new FontFamily(IconFont),
            FontSize = size,
            Foreground = Brush(color),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
    }

    public static Button IconButton(string glyph, Palette palette, string tooltip, double size = 32)
    {
        var button = new Button
        {
            Width = size,
            Height = size,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            Content = Glyph(glyph, 14, palette.TextPrimary),
        };
        ToolTipService.SetToolTip(button, tooltip);
        return button;
    }

    public static Border Card(UIElement child, Palette palette, Thickness? padding = null)
    {
        return new Border
        {
            Child = child,
            Background = Brush(palette.CardBackground),
            BorderBrush = Brush(palette.CardStroke),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = padding ?? new Thickness(12),
        };
    }

    public static Border Divider(Palette palette) => new()
    {
        Height = 1,
        Background = Brush(palette.CardStroke),
        Margin = new Thickness(0, 6, 0, 6),
    };

    public static Border NumBadge(int number, Palette palette)
    {
        return new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            Background = Brush(palette.Accent),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = number.ToString(),
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }
}
