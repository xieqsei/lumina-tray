using LuminaTray.App.Services;
using LuminaTray.Core.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;
using WinRT.Interop;

namespace LuminaTray.App;

/// <summary>无边框弹窗的通用窗口处理：去掉标题栏、圆角、贴边定位、按内容自适应高度。</summary>
internal static class WindowFx
{
    public static IntPtr HandleOf(Window window) => WindowNative.GetWindowHandle(window);

    public static void MakePopup(Window window, bool alwaysOnTop = true)
    {
        var appWindow = window.AppWindow;
        var presenter = OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = alwaysOnTop;
        appWindow.SetPresenter(presenter);
        appWindow.IsShownInSwitchers = false;

        var handle = HandleOf(window);
        var preference = NativeShell.DwmwcpRound;
        NativeShell.DwmSetWindowAttribute(handle, NativeShell.DwmwaWindowCornerPreference, ref preference, 4);
    }

    internal static double ScaleOf(Window window)
    {
        var dpi = NativeShell.GetDpiForWindow(HandleOf(window));
        return dpi <= 0 ? 1 : dpi / 96.0;
    }

    /// <summary>
    /// 按内容自适应窗口高度。
    /// 注意必须测量「内部内容」而不是窗口根元素：根元素能拿到的可用高度已经被当前窗口尺寸约束，
    /// 直接测量根元素只会得到当前窗口高度，永远无法长大。
    /// </summary>
    public static SizeInt32 FitToInnerContent(Window window, FrameworkElement inner, double widthDip, double extraDip = 0, double maxDip = 620)
    {
        var scale = ScaleOf(window);
        var workAreaDip = DisplayArea.Primary.WorkArea.Height / scale;
        var available = workAreaDip - 24;

        inner.Measure(new Size(widthDip, double.PositiveInfinity));
        var height = inner.DesiredSize.Height + extraDip;
        if (double.IsNaN(height) || height < 60) height = 120;
        height = Math.Min(height, Math.Min(available, maxDip));

        var size = new SizeInt32(
            (int)Math.Ceiling(widthDip * scale),
            (int)Math.Ceiling(height * scale));
        window.AppWindow.ResizeClient(size);
        return size;
    }

    /// <summary>按内容测量结果调整窗口客户区尺寸（宽度固定为设计宽度）。</summary>
    [Obsolete("使用 FitToInnerContent：测量根元素会被当前窗口尺寸约束")]
    public static void ResizeToContent(Window window, FrameworkElement content, double widthDip, double maxHeightDip = 560)
    {
        content.Measure(new Size(widthDip, double.PositiveInfinity));
        var heightDip = Math.Min(content.DesiredSize.Height, maxHeightDip);
        if (double.IsNaN(heightDip) || heightDip <= 0) heightDip = 120;

        var scale = ScaleOf(window);
        window.AppWindow.ResizeClient(new SizeInt32(
            (int)Math.Ceiling(widthDip * scale),
            (int)Math.Ceiling(heightDip * scale)));
    }

    /// <summary>贴到工作区右下角。size 必须是刚刚算好的目标尺寸，不能用 AppWindow.Size（可能还没刷新）。</summary>
    public static void PlaceBottomRight(Window window, SizeInt32 size, double marginRightDip = 8, double marginBottomDip = 8)
    {
        var area = DisplayArea.Primary.WorkArea;
        var scale = ScaleOf(window);
        var x = area.X + area.Width - size.Width - (int)Math.Round(marginRightDip * scale);
        var y = area.Y + area.Height - size.Height - (int)Math.Round(marginBottomDip * scale);
        x = Math.Max(area.X, x);
        y = Math.Max(area.Y, y);
        window.AppWindow.Move(new PointInt32(x, y));
    }

    /// <summary>把弹窗放在光标附近，并保证不越出所在显示器的工作区。</summary>
    public static void PlaceAtCursor(Window window, int cursorX, int cursorY, SizeInt32 size)
    {
        var area = DisplayArea.GetFromPoint(new PointInt32(cursorX, cursorY), DisplayAreaFallback.Primary).WorkArea;

        var x = cursorX - size.Width;
        var y = cursorY - size.Height;
        if (x < area.X) x = cursorX;
        if (y < area.Y) y = area.Y;

        x = Math.Clamp(x, area.X, area.X + area.Width - size.Width);
        y = Math.Clamp(y, area.Y, area.Y + area.Height - size.Height);

        window.AppWindow.Move(new PointInt32(x, y));
    }

    /// <summary>
    /// 按设置应用窗口背景材质。只有两种：mica = 云母（默认），acrylic = 亚克力。
    /// </summary>
    public static void ApplyBackdrop(Window window, string background)
    {
        try
        {
            window.SystemBackdrop = ResolveBackdrop(background) == "acrylic"
                ? new DesktopAcrylicBackdrop()
                : new MicaBackdrop();
        }
        catch (Exception ex)
        {
            Log.Write($"背景材质不可用: {ex.Message}");
        }
    }

    /// <summary>解析成 mica / acrylic（默认云母）。</summary>
    public static string ResolveBackdrop(string background)
        => background == "acrylic" ? "acrylic" : "mica";

    /// <summary>背景材质是否生效。只有明确关闭时才返回 false。</summary>
    public static bool HasBackdrop(string background) => background != "none";

    public static void ApplyTheme(FrameworkElement root, string theme)
    {
        root.RequestedTheme = theme switch
        {
            "dark" => ElementTheme.Dark,
            "light" => ElementTheme.Light,
            _ => ElementTheme.Default,
        };
    }

    public static bool IsDarkTheme(string theme) => theme switch
    {
        "dark" => true,
        "light" => false,
        _ => Application.Current.RequestedTheme == ApplicationTheme.Dark,
    };
}

/// <summary>快捷键的可读文本（面板底部提示与设置页共用）。</summary>
internal static class HotkeyText
{
    public static string Format(HotkeyBinding? binding)
    {
        if (binding is null || !binding.IsValid) return "—";
        var parts = new List<string>();
        if ((binding.Modifiers & NativeShell.ModControl) != 0) parts.Add("Ctrl");
        if ((binding.Modifiers & NativeShell.ModAlt) != 0) parts.Add("Alt");
        if ((binding.Modifiers & NativeShell.ModShift) != 0) parts.Add("Shift");
        if ((binding.Modifiers & NativeShell.ModWin) != 0) parts.Add("Win");
        parts.Add(KeyName(binding.Key));
        return string.Join(" + ", parts);
    }

    public static string KeyName(uint key) => key switch
    {
        0x26 => "↑",
        0x28 => "↓",
        0x25 => "←",
        0x27 => "→",
        0x21 => "PageUp",
        0x22 => "PageDown",
        0x24 => "Home",
        0x23 => "End",
        0x20 => "Space",
        0x0D => "Enter",
        0x09 => "Tab",
        0x1B => "Esc",
        0x2D => "Insert",
        0x2E => "Delete",
        >= 0x70 and <= 0x87 => $"F{key - 0x6F}",
        >= 0x30 and <= 0x39 => ((char)key).ToString(),
        >= 0x41 and <= 0x5A => ((char)key).ToString(),
        _ => $"0x{key:X2}",
    };
}
