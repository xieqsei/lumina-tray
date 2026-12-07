using LuminaTray.App.Services;
using LuminaTray.App.Views.Settings;
using LuminaTray.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace LuminaTray.App.Views;

/// <summary>
/// 托盘右键菜单。刻意不用 MenuFlyout：WinUI 的 Flyout 需要一个可视宿主元素，
/// 而托盘没有宿主窗口；用一个贴光标的小窗口更干净，样式也能和面板保持一致。
/// </summary>
internal sealed class TrayMenuWindow : Window
{
    private const double MenuWidth = 208;
    /// <summary>描边圆角半径，必须与系统给窗口裁的圆角一致（约 8 DIP），否则四角会露缝。</summary>
    private const double CornerRadius = 8;
    private readonly Border _root;
    private readonly StackPanel _items;
    private bool _isVisible;

    public TrayMenuWindow(SettingsStore settings)
    {
        var palette = Palette.For(WindowFx.IsDarkTheme(settings.Current.Theme));
        Title = "Lumina Tray";

        _items = new StackPanel { Spacing = 1 };
        var stack = _items;
        stack.Children.Add(CreateItem(palette, UiKit.GlyphBrightness, Strings.T("open_panel"), () => OpenPanel?.Invoke()));
        if (settings.Current.SleepAction != "none")
        {
            stack.Children.Add(CreateItem(palette, Glyphs.Power, Strings.T("h_action_display_off"), () => DisplayOff?.Invoke()));
        }
        stack.Children.Add(CreateItem(palette, UiKit.GlyphRefresh, Strings.T("refresh"), () => Rescan?.Invoke()));
        stack.Children.Add(CreateItem(palette, UiKit.GlyphSettings, Strings.T("settings"), () => OpenSettings?.Invoke()));
        stack.Children.Add(new Border
        {
            Height = 1,
            Background = UiKit.Brush(palette.PanelStroke),
            Margin = new Thickness(6, 4, 6, 4),
        });
        stack.Children.Add(CreateItem(palette, UiKit.GlyphExit, Strings.T("exit"), () => ExitRequested?.Invoke()));

        // 圆角半径与系统裁剪一致（见 CornerRadius），描边才能沿弧线贴合而不露缝。
        _root = new Border
        {
            Child = stack,
            Background = UiKit.Brush(palette.PanelBackground),
            BorderBrush = UiKit.Brush(palette.PanelStroke),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(CornerRadius),
            Padding = new Thickness(5),
        };
        WindowFx.ApplyTheme(_root, settings.Current.Theme);
        Content = _root;

        // 弹窗材质走自建控制器：内置 DesktopAcrylicBackdrop 按应用级主题取色，深色下会露白边
        if (WindowFx.HasBackdrop(settings.Current.BackgroundMode)) BackdropMaterial.ApplyChrome(this);
        WindowFx.MakePopup(this, palette.IsDark);

        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated && _isVisible) HideMenu();
        };
    }

    public event Action? OpenPanel;
    public event Action? OpenSettings;
    public event Action? DisplayOff;
    public event Action? Rescan;
    public event Action? ExitRequested;
    public event Action? Hidden;

    public long LastHiddenAt { get; private set; }

    public bool IsMenuVisible => _isVisible;

    public bool HiddenVeryRecently => Environment.TickCount64 - LastHiddenAt < 400;

    private FrameworkElement CreateItem(Palette palette, string glyph, string text, Action invoke)
    {
        var grid = new Grid { ColumnSpacing = 10, Padding = new Thickness(8, 7, 8, 7) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var icon = UiKit.Glyph(glyph, 14, palette.TextPrimary);
        icon.Width = 18;
        Grid.SetColumn(icon, 0);
        grid.Children.Add(icon);

        var label = UiKit.Text(text, 13, palette.TextPrimary);
        Grid.SetColumn(label, 1);
        grid.Children.Add(label);

        var background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
        var item = new Border
        {
            Child = grid,
            Background = background,
            CornerRadius = new CornerRadius(6),
        };

        item.PointerEntered += (_, _) =>
        {
            background.Color = palette.IsDark
                ? Windows.UI.Color.FromArgb(28, 255, 255, 255)
                : Windows.UI.Color.FromArgb(20, 15, 40, 80);
        };
        item.PointerExited += (_, _) => background.Color = Windows.UI.Color.FromArgb(0, 0, 0, 0);
        item.Tapped += (_, _) =>
        {
            HideMenu();
            invoke();
        };
        return item;
    }

    public void ShowAt(int cursorX, int cursorY)
    {
        // extra：Border 内边距 10 + 上下边框 2
        var size = WindowFx.FitToInnerContent(this, _items, MenuWidth, extraDip: 12);
        var target = WindowFx.CursorPosition(cursorX, cursorY, size);
        AppWindow.Show();
        Activate();
        // 显示之后再摘一次 DWM 边框（最外 1px 的系统边框色）
        WindowFx.RemoveWindowBorder(this);
        NativeShell.SetForegroundWindow(WindowFx.HandleOf(this));
        // 整块菜单从任务栏方向滑到光标处
        WindowFx.PlayWindowEntrance(this, target, WindowFx.GetTaskbarEdge(), distanceDip: 28, durationMs: 180);
        _isVisible = true;
    }

    public void HideMenu()
    {
        if (!_isVisible) return;
        _isVisible = false;
        LastHiddenAt = Environment.TickCount64;
        AppWindow.Hide();
        Hidden?.Invoke();
    }
}
