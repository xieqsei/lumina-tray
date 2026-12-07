using System.Diagnostics;
using System.Runtime.InteropServices;
using LuminaTray.App.Services;
using LuminaTray.Core.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace LuminaTray.App;

/// <summary>无边框弹窗的通用窗口处理：去掉标题栏、圆角、贴边定位、按内容自适应高度。</summary>
internal static class WindowFx
{
    public static IntPtr HandleOf(Window window) => WindowNative.GetWindowHandle(window);

    /// <summary>
    /// 把窗口变成无边框弹窗。<paramref name="dark"/> 决定系统画的 1px 边框颜色
    /// （跟随沉浸式深色模式；不设的话深色主题下会露出白边）。
    /// </summary>
    public static void MakePopup(Window window, bool dark, bool alwaysOnTop = true)
    {
        var appWindow = window.AppWindow;
        var presenter = OverlappedPresenter.Create();
        // 顺序不能换：先关掉可调整大小/最大化/最小化，才能去掉边框与标题栏
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = alwaysOnTop;
        presenter.SetBorderAndTitleBar(false, false);
        appWindow.SetPresenter(presenter);
        appWindow.IsShownInSwitchers = false;

        // 去掉标题栏/可调大小等非客户区样式（做法同热点X）。
        RemoveWindowFrame(window);
        // WinAppSDK 1.6 会把 WS_DLGFRAME / WS_EX_WINDOWEDGE 立刻改回去，窗口四周因此仍留着
        // 3px 非客户区，系统在上面画一圈立体亮边（白边的真正来源）。
        // 样式位改不动，就让客户区直接占满窗口矩形，系统没有地方可画。
        ExpandClientArea(window);

        var handle = HandleOf(window);
        // 圆角只用系统裁剪（约 8px，带抗锯齿）。根元素不要再自己画更大的圆角：
        // 两个圆角半径不一致时会在四角露出一条底色，看着像重影。
        var preference = NativeShell.DwmwcpRound;
        NativeShell.DwmSetWindowAttribute(handle, NativeShell.DwmwaWindowCornerPreference, ref preference, 4);
        var immersive = dark ? 1 : 0;
        NativeShell.DwmSetWindowAttribute(handle, NativeShell.DwmwaUseImmersiveDarkMode, ref immersive, 4);
        RemoveWindowBorder(window);
    }

    /// <summary>去掉非客户区样式，只留 WS_POPUP。</summary>
    private static void RemoveWindowFrame(Window window)
    {
        try
        {
            var handle = HandleOf(window);
            if (handle == IntPtr.Zero) return;

            var style = NativeShell.GetWindowLongPtr(handle, NativeShell.GwlStyle).ToInt64();
            style &= ~(long)(NativeShell.WsCaption | NativeShell.WsThickFrame
                | NativeShell.WsBorder | NativeShell.WsDlgFrame);
            style |= NativeShell.WsPopupLong;
            NativeShell.SetWindowLongPtr(handle, NativeShell.GwlStyle, new IntPtr(style));
            NativeShell.SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0,
                NativeShell.SwpNoMove | NativeShell.SwpNoSize | NativeShell.SwpNoZOrder | NativeShell.SwpFrameChanged);
        }
        catch (Exception ex)
        {
            Log.Write($"去掉窗口系统边框失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 让客户区占满整个窗口矩形：拦截 WM_NCCALCSIZE（wParam 为 TRUE 时）并直接返回 0。
    /// 子类过程必须保持存活，否则窗口过程指针会悬空。
    /// </summary>
    private static void ExpandClientArea(Window window)
    {
        var handle = HandleOf(window);
        if (handle == IntPtr.Zero || _subclasses.ContainsKey(handle)) return;

        IntPtr previous = IntPtr.Zero;
        NativeShell.WndProcDelegate procedure = (h, msg, wParam, lParam) =>
            msg == NativeShell.WmNcCalcSize && wParam != IntPtr.Zero
                ? IntPtr.Zero
                : NativeShell.CallWindowProc(previous, h, msg, wParam, lParam);

        previous = NativeShell.SetWindowLongPtr(handle, NativeShell.GwlWndProc,
            Marshal.GetFunctionPointerForDelegate(procedure));
        _subclasses[handle] = procedure;
    }

    private static readonly Dictionary<IntPtr, NativeShell.WndProcDelegate> _subclasses = new();

    /// <summary>
    /// 去掉 DWM 给无边框窗口画的 1~2px 亮边（浅色下就是「白边」）。
    /// 去掉 DWM 沿窗口最外圈画的 1px 系统边框。显示之后再设一次，避免被显示流程覆盖。
    /// </summary>
    public static void RemoveWindowBorder(Window window)
    {
        try
        {
            var handle = HandleOf(window);
            if (handle == IntPtr.Zero) return;
            var noBorder = NativeShell.DwmColorNone;
            NativeShell.DwmSetWindowAttribute(handle, NativeShell.DwmwaBorderColor, ref noBorder, 4);
        }
        catch (Exception ex)
        {
            Log.Write($"去掉窗口边框失败: {ex.Message}");
        }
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
        // 用 Resize 而不是 ResizeClient：弹窗没有非客户区（客户区 = 窗口矩形），
        // ResizeClient 会按窗口样式再补上一圈边框，窗口比内容大一圈。
        window.AppWindow.Resize(size);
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

    /// <summary>贴到工作区里「托盘所在的角」并移动窗口。</summary>
    public static PointInt32 PlacePanel(Window window, SizeInt32 size, double marginDip = 8)
    {
        var position = PanelPosition(window, size, marginDip);
        window.AppWindow.Move(position);
        return position;
    }

    /// <summary>
    /// 弹窗在工作区里的停放位置：跟着任务栏走，贴着托盘所在的角。
    /// 底部任务栏贴右下，顶部贴右上，左侧贴左下，右侧贴右下——和系统自己弹出面板的方向一致。
    /// </summary>
    public static PointInt32 PanelPosition(Window window, SizeInt32 size, double marginDip = 8)
    {
        var area = DisplayArea.Primary.WorkArea;
        var margin = (int)Math.Round(marginDip * ScaleOf(window));

        var left = area.X + margin;
        var right = area.X + area.Width - size.Width - margin;
        var top = area.Y + margin;
        var bottom = area.Y + area.Height - size.Height - margin;

        var edge = GetTaskbarEdge();
        var x = edge == TaskbarEdge.Left ? left : right;
        var y = edge == TaskbarEdge.Top ? top : bottom;

        return new PointInt32(Math.Max(area.X, x), Math.Max(area.Y, y));
    }

    /// <summary>
    /// 让整个窗口从任务栏方向滑到 <paramref name="target"/>：窗口连同圆角、描边、底色一起移动，
    /// 不像 XAML 内层动画那样有一块「不动的底」留在原地。
    /// 起点默认落在屏幕之外，窗口整块从屏幕外滑进来，看起来就是从任务栏后面冒出来。
    /// 用 CompositionTarget.Rendering 跟着显示刷新率走（VSync 对齐），并直接调 SetWindowPos：
    /// 换成 DispatcherQueueTimer + AppWindow.Move 时计时精度只有约 15ms，且每次移动都过一层 WinRT，
    /// 实测会明显掉帧。
    /// </summary>
    public static void PlayWindowEntrance(Window window, PointInt32 target, TaskbarEdge edge,
        double? distanceDip = null, int durationMs = 280, Action? completed = null)
    {
        var size = window.AppWindow.Size;
        var screen = DisplayArea.Primary.OuterBounds;
        // 再多推一点：合成回调第一帧就已经过去十几毫秒，没有余量的话面板会先贴着任务栏露一条边
        const int overshoot = 32;

        // 没指定距离就沿任务栏方向把窗口整块移出屏幕
        var (dx, dy) = edge switch
        {
            TaskbarEdge.Left => (screen.X - (target.X + size.Width) - overshoot, 0),
            TaskbarEdge.Top => (0, screen.Y - (target.Y + size.Height) - overshoot),
            TaskbarEdge.Right => (screen.X + screen.Width - target.X + overshoot, 0),
            _ => (0, screen.Y + screen.Height - target.Y + overshoot),
        };

        if (distanceDip is { } dip)
        {
            var distance = (int)Math.Round(dip * ScaleOf(window));
            (dx, dy) = edge switch
            {
                TaskbarEdge.Left => (-distance, 0),
                TaskbarEdge.Top => (0, -distance),
                TaskbarEdge.Right => (distance, 0),
                _ => (0, distance),
            };
        }

        // 起点朝任务栏方向偏移：任务栏在底就先在下方一点，再向上滑到位
        var startX = target.X + dx;
        var startY = target.Y + dy;

        NativeShell.SetWindowPos(HandleOf(window), IntPtr.Zero, startX, startY, 0, 0, SlideFlags);
        Slide(window, startX, startY, target.X, target.Y, durationMs, easeOut: true, completed);
    }

    /// <summary>
    /// 收起动画：沿任务栏方向把窗口整块推出屏幕，到位后执行 <paramref name="completed"/>（一般是隐藏窗口）。
    /// 用 EaseIn，起步慢、越走越快，符合「收起来」的手感。
    /// </summary>
    public static void PlayWindowExit(Window window, TaskbarEdge edge, int durationMs = 220, Action? completed = null)
    {
        var size = window.AppWindow.Size;
        var screen = DisplayArea.Primary.OuterBounds;
        var position = window.AppWindow.Position;
        const int overshoot = 32;

        var (dx, dy) = edge switch
        {
            TaskbarEdge.Left => (screen.X - (position.X + size.Width) - overshoot, 0),
            TaskbarEdge.Top => (0, screen.Y - (position.Y + size.Height) - overshoot),
            TaskbarEdge.Right => (screen.X + screen.Width - position.X + overshoot, 0),
            _ => (0, screen.Y + screen.Height - position.Y + overshoot),
        };

        Slide(window, position.X, position.Y, position.X + dx, position.Y + dy, durationMs, easeOut: false, completed);
    }

    /// <summary>逐帧移动窗口。用 Rendering（VSync 对齐）+ SetWindowPos，避免 WinRT 封装与粗粒度计时带来的掉帧。</summary>
    private static void Slide(Window window, int fromX, int fromY, int toX, int toY, int durationMs,
        bool easeOut, Action? completed)
    {
        StopWindowSlide(window);

        var handle = HandleOf(window);
        Stopwatch clock = Stopwatch.StartNew();
        EventHandler<object>? tick = null;
        tick = (_, _) =>
        {
            // 动画途中窗口可能已经被隐藏，别再推着一个看不见的窗口跑
            if (!window.AppWindow.IsVisible)
            {
                CompositionTarget.Rendering -= tick;
                _slides.Remove(handle);
                clock.Stop();
                return;
            }

            var progress = Math.Min(1, clock.Elapsed.TotalMilliseconds / durationMs);
            var eased = easeOut ? 1 - Math.Pow(1 - progress, 3) : progress * progress * progress;
            var x = (int)Math.Round(fromX + (toX - fromX) * eased);
            var y = (int)Math.Round(fromY + (toY - fromY) * eased);
            NativeShell.SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, SlideFlags);
            if (progress < 1) return;

            CompositionTarget.Rendering -= tick;
            _slides.Remove(handle);
            clock.Stop();
            completed?.Invoke();
        };

        _slides[handle] = tick;
        CompositionTarget.Rendering += tick;
    }

    /// <summary>停掉这个窗口上正在跑的滑动，避免入场与收起互相抢位置。</summary>
    private static void StopWindowSlide(Window window)
    {
        var handle = HandleOf(window);
        if (!_slides.TryGetValue(handle, out var tick)) return;
        CompositionTarget.Rendering -= tick;
        _slides.Remove(handle);
    }

    private static readonly Dictionary<IntPtr, EventHandler<object>> _slides = new();

    private const uint SlideFlags = NativeShell.SwpNoSize | NativeShell.SwpNoZOrder | NativeShell.SwpNoactivate;


    /// <summary>把弹窗放在光标附近，并保证不越出所在显示器的工作区。</summary>
    public static void PlaceAtCursor(Window window, int cursorX, int cursorY, SizeInt32 size)
        => window.AppWindow.Move(CursorPosition(cursorX, cursorY, size));

    /// <summary>光标附近的目标位置（只算不移动）。实现在 <see cref="PlaceAtCursor"/> 之上，弹窗要先从别处滑进来。</summary>
    public static PointInt32 CursorPosition(int cursorX, int cursorY, SizeInt32 size)
    {
        var area = DisplayArea.GetFromPoint(new PointInt32(cursorX, cursorY), DisplayAreaFallback.Primary).WorkArea;

        var x = cursorX - size.Width;
        var y = cursorY - size.Height;
        if (x < area.X) x = cursorX;
        if (y < area.Y) y = area.Y;

        x = Math.Clamp(x, area.X, area.X + area.Width - size.Width);
        y = Math.Clamp(y, area.Y, area.Y + area.Height - size.Height);

        return new PointInt32(x, y);
    }

    /// <summary>任务栏所在的一边。</summary>
    public enum TaskbarEdge
    {
        Left,
        Top,
        Right,
        Bottom,
    }

    /// <summary>
    /// 任务栏停在哪条边：用「屏幕全尺寸」与「工作区」的差值判断，差值最大的那条边就是任务栏。
    /// 任务栏自动隐藏时差值为 0，按最常见的底部处理。
    /// </summary>
    public static TaskbarEdge GetTaskbarEdge()
    {
        var area = DisplayArea.Primary;
        var screen = area.OuterBounds;
        var work = area.WorkArea;

        var left = work.X - screen.X;
        var top = work.Y - screen.Y;
        var right = screen.X + screen.Width - (work.X + work.Width);
        var bottom = screen.Y + screen.Height - (work.Y + work.Height);

        var max = Math.Max(Math.Max(left, top), Math.Max(right, bottom));
        if (max <= 0) return TaskbarEdge.Bottom;
        if (max == bottom) return TaskbarEdge.Bottom;
        if (max == top) return TaskbarEdge.Top;
        if (max == left) return TaskbarEdge.Left;
        return TaskbarEdge.Right;
    }

    /// <summary>
    /// 从任务栏方向滑入、放大并淡入的弹出动画。变换走 RenderTransform（GPU 合成，不掉帧）。
    /// 窗口背景已交给 DWM 透明，所以面板可以整块从窗口外滑进来，露出的部分直接透出桌面——
    /// 观感就是从任务栏后面冒出来。每次都重建变换与 Storyboard，重复弹出都能重放。
    /// </summary>
    public static void PlayEntrance(FrameworkElement root, TaskbarEdge edge, double distanceDip = 64,
        double durationMs = 420, double startOpacity = 0.25, double startScale = 0.9)
    {
        var transform = new CompositeTransform();
        root.RenderTransform = transform;
        // 缩放围绕内容中心，方向位移才不会把内容推到版面之外
        root.RenderTransformOrigin = new Point(0.5, 0.5);

        var (dx, dy) = edge switch
        {
            TaskbarEdge.Left => (-distanceDip, 0.0),
            TaskbarEdge.Top => (0.0, -distanceDip),
            TaskbarEdge.Right => (distanceDip, 0.0),
            _ => (0.0, distanceDip),
        };

        // 起点朝任务栏方向偏移并略缩小，终点回到原位、原始大小
        transform.TranslateX = dx;
        transform.TranslateY = dy;
        transform.ScaleX = startScale;
        transform.ScaleY = startScale;
        root.Opacity = startOpacity;

        var duration = new Duration(TimeSpan.FromMilliseconds(durationMs));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var storyboard = new Storyboard();

        if (dx != 0) storyboard.Children.Add(Animate(transform, nameof(CompositeTransform.TranslateX), 0, duration, ease));
        if (dy != 0) storyboard.Children.Add(Animate(transform, nameof(CompositeTransform.TranslateY), 0, duration, ease));
        storyboard.Children.Add(Animate(transform, nameof(CompositeTransform.ScaleX), 1, duration, ease));
        storyboard.Children.Add(Animate(transform, nameof(CompositeTransform.ScaleY), 1, duration, ease));
        storyboard.Children.Add(Animate(root, nameof(UIElement.Opacity), 1, duration, ease));
        storyboard.Begin();
    }

    private static DoubleAnimation Animate(DependencyObject target, string property, double to,
        Duration duration, EasingFunctionBase ease)
    {
        var animation = new DoubleAnimation { To = to, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        return animation;
    }

    /// <summary>
    /// 按设置应用窗口背景材质（遮罩 + 材质），行为与 PiezzaKey 一致。
    /// <paramref name="light"/> 是求值那一刻的主题结论，<paramref name="active"/> 是窗口当前激活状态。
    /// </summary>
    public static void ApplyBackdrop(Window window, LuminaTray.Core.Services.Settings settings, bool light, bool active)
        => BackdropMaterial.Apply(window, BackdropMaterial.FromSettings(settings, light, active));

    /// <summary>背景材质是否生效。只有明确关闭时才返回 false。</summary>
    public static bool HasBackdrop(string background) => BackdropMaterial.IsEnabled(background);

    /// <summary>
    /// 标题栏跟随应用主题。窗口内容扩展进标题栏后，系统按钮由系统绘制、
    /// 按 Windows 主题取色（不跟 RequestedTheme），所以前景/悬停底色必须自己刷，
    /// 按钮底色一律透明，否则会在材质上压出三块实色。
    /// </summary>
    public static void ApplyTitleBarTheme(Window window, bool dark)
    {
        try
        {
            var handle = HandleOf(window);
            var value = dark ? 1 : 0;
            NativeShell.DwmSetWindowAttribute(handle, NativeShell.DwmwaUseImmersiveDarkMode, ref value, 4);

            if (!Microsoft.UI.Windowing.AppWindowTitleBar.IsCustomizationSupported()) return;
            var bar = window.AppWindow.TitleBar;
            if (bar is null) return;

            var foreground = dark
                ? Color.FromArgb(255, 255, 255, 255)
                : Color.FromArgb(255, 0, 0, 0);

            bar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
            bar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
            bar.ButtonForegroundColor = foreground;
            bar.ButtonHoverForegroundColor = foreground;
            bar.ButtonPressedForegroundColor = dark
                ? Color.FromArgb(0xB3, 255, 255, 255)
                : Color.FromArgb(0xB3, 0, 0, 0);
            // 失焦用不透明中灰：半透明灰会随材质亮度漂移
            bar.ButtonInactiveForegroundColor = Color.FromArgb(255, 0x80, 0x80, 0x80);
            bar.ButtonHoverBackgroundColor = dark
                ? Color.FromArgb(0x1A, 255, 255, 255)
                : Color.FromArgb(0x0A, 0, 0, 0);
            bar.ButtonPressedBackgroundColor = dark
                ? Color.FromArgb(0x0D, 255, 255, 255)
                : Color.FromArgb(0x06, 0, 0, 0);
        }
        catch (Exception ex)
        {
            // 装饰性能力：窗口关闭中或系统不支持时静默跳过
            Log.Write($"标题栏主题失败: {ex.Message}");
        }
    }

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
