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

        _root = new Border
        {
            Child = stack,
            Background = UiKit.Brush(palette.PanelBackground),
            BorderBrush = UiKit.Brush(palette.PanelStroke),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(5),
        };
        WindowFx.ApplyTheme(_root, settings.Current.Theme);
        Content = _root;

        if (WindowFx.HasBackdrop(settings.Current.BackgroundMode)) SystemBackdrop = new DesktopAcrylicBackdrop();
        WindowFx.MakePopup(this);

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
        var size = WindowFx.FitToInnerContent(this, _items, MenuWidth, extraDip: 12);
        WindowFx.PlaceAtCursor(this, cursorX, cursorY, size);
        AppWindow.Show();
        Activate();
        NativeShell.SetForegroundWindow(WindowFx.HandleOf(this));
        _isVisible = true;
    }

    public void HideMenu()
    {
        if (!_isVisible) return;
        _isVisible = false;
        LastHiddenAt = Environment.TickCount64;
        AppWindow.Hide();
    }
}
