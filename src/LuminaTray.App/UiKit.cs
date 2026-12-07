using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI;

namespace LuminaTray.App;

internal sealed record Palette(
    bool IsDark,
    Color PanelBackground,
    Color PanelStroke,
    Color CardBackground,
    Color CardStroke,
    Color Divider,
    Color TextPrimary,
    Color TextSecondary,
    Color Accent,
    Color PageBackground,
    Color CardSolid,
    Color NavSelected)
{
    private static Color Rgba(byte a, byte r, byte g, byte b) => Color.FromArgb(a, r, g, b);

    /// <summary>系统强调色：导航选中条、开关、按钮都跟它走（= AutoHotPie 用系统色的做法）。</summary>
    private static Color SystemAccent(bool dark)
    {
        try
        {
            var settings = new Windows.UI.ViewManagement.UISettings();
            var color = settings.GetColorValue(dark
                ? Windows.UI.ViewManagement.UIColorType.AccentLight2
                : Windows.UI.ViewManagement.UIColorType.Accent);
            return color.A == 0 ? Rgba(255, 0, 120, 212) : color;
        }
        catch
        {
            return dark ? Rgba(255, 96, 205, 255) : Rgba(255, 0, 120, 212);
        }
    }

    /// <summary>
    /// 取值全部对齐 WinUI 设计令牌（generic.xaml 实证），这样自绘卡片、文字与
    /// NavigationView、ComboBox、ToggleSwitch 等原生控件是同一套颜色。
    /// </summary>
    public static Palette For(bool dark) => dark
        ? new Palette(
            true,
            Rgba(238, 32, 32, 32),
            Rgba(30, 255, 255, 255),
            Rgba(13, 255, 255, 255),      // CardBackgroundFillColorDefault
            Rgba(25, 0, 0, 0),            // CardStrokeColorDefault
            Rgba(21, 255, 255, 255),      // DividerStrokeColorDefault
            Rgba(255, 255, 255, 255),     // TextFillColorPrimary
            Rgba(197, 255, 255, 255),     // TextFillColorSecondary
            SystemAccent(true),
            Rgba(255, 32, 32, 32),        // SolidBackgroundFillColorBase
            Rgba(26, 255, 255, 255),
            Rgba(15, 255, 255, 255))      // SubtleFillColorSecondary
        : new Palette(
            false,
            Rgba(238, 249, 249, 249),
            Rgba(15, 0, 0, 0),
            Rgba(179, 255, 255, 255),     // CardBackgroundFillColorDefault
            Rgba(15, 0, 0, 0),            // CardStrokeColorDefault
            Rgba(15, 0, 0, 0),            // DividerStrokeColorDefault
            Rgba(228, 0, 0, 0),           // TextFillColorPrimary
            Rgba(158, 0, 0, 0),           // TextFillColorSecondary
            SystemAccent(false),
            Rgba(255, 243, 243, 243),     // SolidBackgroundFillColorBase
            Rgba(179, 255, 255, 255),
            Rgba(9, 0, 0, 0));            // SubtleFillColorSecondary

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

    /// <summary>页面切换入场：淡入 + 上滑 10px（200ms 缓出），对应 AutoHotPie 的 Frame 转场观感。</summary>
    public static void SlideFadeIn(FrameworkElement element)
    {
        var transform = new TranslateTransform { Y = 10 };
        element.RenderTransform = transform;
        element.Opacity = 0;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var fade = new DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = new Duration(TimeSpan.FromMilliseconds(180)),
            EasingFunction = ease,
        };
        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, "Opacity");

        var slide = new DoubleAnimation
        {
            From = 10,
            To = 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(220)),
            EasingFunction = ease,
            EnableDependentAnimation = true,
        };
        Storyboard.SetTarget(slide, transform);
        Storyboard.SetTargetProperty(slide, "Y");

        var storyboard = new Storyboard();
        storyboard.Children.Add(fade);
        storyboard.Children.Add(slide);
        storyboard.Begin();
    }

    /// <summary>
    /// 面板内的分隔线，颜色与窗口描边同源（PanelStroke）。
    /// 不能用 CardStroke：深色下它是纯黑低透明，压在深色面板上完全看不见。
    /// </summary>
    public static Border Divider(Palette palette) => new()
    {
        Height = 1,
        Background = Brush(palette.PanelStroke),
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
