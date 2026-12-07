using LuminaTray.App.Services;
using LuminaTray.App.Views.Settings;
using LuminaTray.Core.Services;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;

namespace LuminaTray.App.Views;

/// <summary>
/// 设置窗口：左侧六项导航（可折叠，默认折叠为图标栏）+ 右侧分区内容。
/// 排布对齐 Twinkle Tray 1.17 的设置界面。
/// </summary>
internal sealed class SettingsWindow : Window
{
    private const double ExpandedWidth = 264;
    private const double CollapsedWidth = 56;

    private readonly SettingsContext _context;
    private Palette _palette;
    private readonly Dictionary<string, (string Label, string Glyph, Func<SettingsContext, UIElement> Build)> _pages = new();
    private readonly Border _sidebar;
    private readonly TextBlock _collapseGlyph;
    private readonly Button _collapseButton;
    private readonly ScrollViewer _pageScroll;
    private readonly StackPanel _nav;
    private readonly Border _navIndicator;
    private readonly TranslateTransform _navIndicatorShift = new();
    private readonly DispatcherTimer _navIndicatorTimer;
    private readonly List<(string Id, Grid Item, TextBlock Label, Border Background)> _navItems = new();

    private string _currentPage = "general";
    private bool _collapsed = true;
    private Border? _root;
    private Action<HotkeyBinding?>? _captureCallback;
    private string _monitorSignature = string.Empty;
    private double _navIndicatorY;
    private double _navIndicatorTargetY;

    public SettingsWindow(SettingsContext context)
    {
        _context = context;
        _palette = context.Palette;

        Title = Strings.T("settings_title");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1020, 720));
        CenterOnPrimary(1020, 720);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));

        RegisterPages();

        // ---------------------------------------------------------------- 侧栏

        _nav = new StackPanel { Spacing = 2 };
        _collapseGlyph = UiKit.Glyph(Glyphs.Menu, 15, _palette.TextSecondary);

        _collapseButton = new Button
        {
            Content = _collapseGlyph,
            Width = 34,
            Height = 30,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(4),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(10, 0, 0, 10),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
        };
        ToolTipService.SetToolTip(_collapseButton, Strings.T("nav_collapse"));
        _collapseButton.Click += (_, _) => SetCollapsed(!_collapsed);

        // 导航项高亮条：单独一个元素，切换页面时用缓动动画滑到新位置。
        _navIndicator = new Border
        {
            Width = 3,
            Height = 18,
            CornerRadius = new CornerRadius(2),
            Background = UiKit.Brush(_palette.Accent),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(8, 0, 0, 0),
            RenderTransform = _navIndicatorShift,
        };

        var navHost = new Grid();
        navHost.Children.Add(_nav);
        navHost.Children.Add(_navIndicator);

        _navIndicatorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(12) };
        _navIndicatorTimer.Tick += (_, _) => StepNavIndicator();

        var sidebarStack = new Grid();
        sidebarStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sidebarStack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        sidebarStack.Children.Add(_collapseButton);
        Grid.SetRow(navHost, 1);
        sidebarStack.Children.Add(navHost);

        var backdropMode = context.Settings.BackgroundMode;
        _sidebar = new Border
        {
            // 开启背景材质时侧栏保持透明，云母/亚克力才能透出来（WinUI 3 的标准观感）
            Background = WindowFx.HasBackdrop(backdropMode)
                ? new SolidColorBrush(Microsoft.UI.Colors.Transparent)
                : UiKit.Brush(_palette.SidebarBackground),
            BorderBrush = UiKit.Brush(_palette.CardStroke),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(0, 12, 0, 6),
            Child = sidebarStack,
        };

        // ---------------------------------------------------------------- 页面

        _pageScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(40, 26, 40, 0),
        };

        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_sidebar, 0);
        Grid.SetColumn(_pageScroll, 1);
        layout.Children.Add(_sidebar);
        layout.Children.Add(_pageScroll);

        // 有背景材质时根元素必须透明，否则材质被自己的纯色底挡住，看起来就不像 WinUI 3
        var root = new Border
        {
            Child = layout,
            Background = WindowFx.HasBackdrop(backdropMode)
                ? new SolidColorBrush(Microsoft.UI.Colors.Transparent)
                : UiKit.Brush(_palette.PageBackground),
        };
        WindowFx.ApplyTheme(root, context.Settings.Theme);
        root.RequestedTheme = _palette.ElementTheme;
        _root = root;
        Content = root;

        BuildNav();
        SetCollapsed(true);
        ShowPage(context.StartPage is not null && _pages.ContainsKey(context.StartPage)
            ? context.StartPage
            : "general");
        MoveNavIndicator(instant: true);
        _monitorSignature = MonitorSignature();

        // 启动时枚举可能还没完成，显示器到位后重建当前页，避免出现「未检测到显示器」。
        // 窗口关闭后必须退订，否则事件会拽着已销毁的窗口不放。
        void OnMonitorsChangedEvent(object? sender, EventArgs e) =>
            DispatcherQueue.TryEnqueue(OnMonitorsChanged);
        context.Monitors.MonitorsChanged += OnMonitorsChangedEvent;
        Closed += (_, _) => context.Monitors.MonitorsChanged -= OnMonitorsChangedEvent;
        WindowFx.ApplyBackdrop(this, backdropMode);
    }

    private void OnMonitorsChanged()
    {
        var signature = MonitorSignature();
        if (signature == _monitorSignature) return;
        _monitorSignature = signature;
        RefreshCurrentPage();
    }

    /// <summary>数量 + 扩展能力探测状态，任一变化都意味着页面需要重建。</summary>
    private string MonitorSignature()
    {
        var snapshots = _context.Monitors.GetAllSnapshots();
        return string.Join("|", snapshots.Select(item =>
            $"{item.Id}:{(item.ExtendedProbed ? 1 : 0)}:{(item.SupportsBrightness ? 1 : 0)}:{(item.SupportsContrast ? 1 : 0)}:{(item.SupportsVolume ? 1 : 0)}"));
    }

    /// <summary>
    /// 主题 / 背景材质变化后，在原窗口上就地更新。
    /// 不能靠「关掉旧窗口再开新窗口」来换外观：WinUI 3 在窗口关闭时可能直接结束应用，
    /// 而且用户会丢失当前滚动位置。
    /// </summary>
    public void ApplyAppearance()
    {
        try
        {
            var theme = _context.Settings.Theme;
            _palette = Palette.For(WindowFx.IsDarkTheme(theme));

            var backdropMode = _context.Settings.BackgroundMode;
            WindowFx.ApplyBackdrop(this, backdropMode);

            if (_root is not null)
            {
                _root.Background = WindowFx.HasBackdrop(backdropMode)
                    ? new SolidColorBrush(Microsoft.UI.Colors.Transparent)
                    : UiKit.Brush(_palette.PageBackground);
                WindowFx.ApplyTheme(_root, theme);
                _root.RequestedTheme = _palette.ElementTheme;
            }

            _sidebar.Background = WindowFx.HasBackdrop(backdropMode)
                ? new SolidColorBrush(Microsoft.UI.Colors.Transparent)
                : UiKit.Brush(_palette.SidebarBackground);
            _sidebar.BorderBrush = UiKit.Brush(_palette.CardStroke);
            _navIndicator.Background = UiKit.Brush(_palette.Accent);
            _collapseGlyph.Foreground = UiKit.Brush(_palette.TextSecondary);

            BuildNav();
            SetCollapsed(_collapsed);
            ShowPage(_currentPage);
            MoveNavIndicator(instant: true);
            Core.Services.Log.Write($"外观已切换: 背景={backdropMode} 主题={theme}");
        }
        catch (Exception ex)
        {
            // 换外观失败不能把整个应用带崩，记日志后继续用当前外观
            Core.Services.Log.Write($"切换外观失败: {ex}");
        }
    }

    private void RegisterPages()
    {
        _pages["general"] = (Strings.T("nav_general"), Glyphs.Settings, GeneralPage.Build);
        _pages["monitors"] = (Strings.T("nav_monitors"), Glyphs.Monitor, MonitorsPage.Build);
        _pages["features"] = (Strings.T("nav_features"), Glyphs.Sliders, FeaturesPage.Build);
        _pages["time"] = (Strings.T("nav_time"), Glyphs.Clock, SchedulePage.Build);
        _pages["hotkeys"] = (Strings.T("nav_hotkeys"), Glyphs.Keyboard, HotkeysPage.Build);
        _pages["updates"] = (Strings.T("nav_updates"), Glyphs.Update, UpdatesPage.Build);
    }

    private void CenterOnPrimary(int widthPx, int heightPx)
    {
        var area = Microsoft.UI.Windowing.DisplayArea.Primary.WorkArea;
        AppWindow.Move(new Windows.Graphics.PointInt32(
            area.X + (area.Width - widthPx) / 2,
            area.Y + Math.Max(0, (area.Height - heightPx) / 2)));
    }

    // ---------------------------------------------------------------- 侧栏

    private void BuildNav()
    {
        _nav.Children.Clear();
        _navItems.Clear();

        foreach (var (id, (label, glyph, _)) in _pages)
        {
            var item = new Grid { Height = 40, Margin = new Thickness(8, 0, 8, 0) };

            var content = new Grid { ColumnSpacing = 12, Padding = new Thickness(11, 0, 0, 0) };
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var icon = UiKit.Glyph(glyph, 15, _palette.TextPrimary);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(icon, 0);
            content.Children.Add(icon);

            var textLabel = new TextBlock
            {
                Text = label,
                FontSize = 13.5,
                Foreground = UiKit.Brush(_palette.TextPrimary),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Grid.SetColumn(textLabel, 1);
            content.Children.Add(textLabel);

            // 内容必须先挂到背景容器上，再整体加入 Grid；
            // 同一个元素不能同时属于两个父级。
            var background = new Border
            {
                CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Child = content,
            };
            item.Children.Add(background);

            var navId = id;
            item.PointerEntered += (_, _) =>
            {
                if (navId != _currentPage)
                    background.Background = UiKit.Brush(_palette.NavHover);
            };
            item.PointerExited += (_, _) =>
            {
                if (navId != _currentPage)
                    background.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            };
            item.Tapped += (_, _) => ShowPage(navId);

            ToolTipService.SetToolTip(item, label);
            _nav.Children.Add(item);
            _navItems.Add((id, item, textLabel, background));
        }
    }

    private void SetCollapsed(bool collapsed)
    {
        _collapsed = collapsed;
        _sidebar.Width = collapsed ? CollapsedWidth : ExpandedWidth;
        ToolTipService.SetToolTip(_collapseButton,
            collapsed ? Strings.T("nav_expand") : Strings.T("nav_collapse"));

        foreach (var (_, item, label, _) in _navItems)
        {
            label.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>把高亮条滑到当前页面对应导航项的位置。</summary>
    private void MoveNavIndicator(bool instant = false)
    {
        var index = _navItems.FindIndex(entry => entry.Id == _currentPage);
        if (index < 0) return;

        // 导航项：Height 40 + StackPanel Spacing 2；高亮条 18 高，居中后偏移 11。
        _navIndicatorTargetY = index * 42 + 11;
        if (instant)
        {
            _navIndicatorY = _navIndicatorTargetY;
            _navIndicatorShift.Y = _navIndicatorY;
            _navIndicatorTimer.Stop();
            return;
        }
        _navIndicatorTimer.Start();
    }

    private void StepNavIndicator()
    {
        var delta = _navIndicatorTargetY - _navIndicatorY;
        if (Math.Abs(delta) < 0.5)
        {
            _navIndicatorY = _navIndicatorTargetY;
            _navIndicatorShift.Y = _navIndicatorY;
            _navIndicatorTimer.Stop();
            return;
        }
        // 指数缓动：起手快、收尾稳，约 150ms 落位
        _navIndicatorY += delta * 0.32;
        _navIndicatorShift.Y = _navIndicatorY;
    }

    private void ShowPage(string id)
    {
        if (!_pages.TryGetValue(id, out var page)) return;
        _currentPage = id;

        foreach (var (navId, _, label, background) in _navItems)
        {
            var active = navId == id;
            background.Background = active
                ? UiKit.Brush(_palette.NavSelected)
                : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            label.FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        }
        MoveNavIndicator();

        var content = new StackPanel { Spacing = 0 };
        content.Children.Add(SettingsUi.PageTitle(page.Label, _palette));
        content.Children.Add(page.Build(_context));
        _pageScroll.Content = content;
        _pageScroll.ChangeView(null, 0, null, true);
    }

    /// <summary>某一页内部结构变化（增删时间点、快捷键等）后重建该页。</summary>
    public void RefreshCurrentPage()
    {
        // 重建会把滚动位置打回顶部；对「页内某一张卡片里的开关」来说这很难受，
        // 所以记住原位置，等下一帧布局完成后再还原。
        var offset = _pageScroll.VerticalOffset;
        ShowPage(_currentPage);
        if (offset > 0)
        {
            DispatcherQueue.TryEnqueue(() => _pageScroll.ChangeView(null, offset, null, true));
        }
    }

    // ---------------------------------------------------------------- 快捷键录制

    public void BeginCapture(Action<HotkeyBinding?> done)
    {
        if (_root is null) return;
        _captureCallback = done;
        _root.KeyDown -= OnCaptureKeyDown;
        _root.KeyDown += OnCaptureKeyDown;
    }

    private void OnCaptureKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_captureCallback is null) return;
        e.Handled = true;

        var key = (uint)e.Key;
        if (key == 0x1B)
        {
            EndCapture(null);
            return;
        }
        if (HotkeyBinding.IsModifierOnly(key)) return;

        var modifiers = CurrentModifiers();
        if (modifiers == 0) return;

        EndCapture(new HotkeyBinding { Modifiers = modifiers, Key = key });
    }

    private void EndCapture(HotkeyBinding? binding)
    {
        if (_root is not null) _root.KeyDown -= OnCaptureKeyDown;
        var callback = _captureCallback;
        _captureCallback = null;
        callback?.Invoke(binding);
    }

    private static uint CurrentModifiers()
    {
        uint modifiers = 0;
        if (IsDown(VirtualKey.Control)) modifiers |= NativeShell.ModControl;
        if (IsDown(VirtualKey.Menu)) modifiers |= NativeShell.ModAlt;
        if (IsDown(VirtualKey.Shift)) modifiers |= NativeShell.ModShift;
        if (IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows)) modifiers |= NativeShell.ModWin;
        return modifiers;
    }

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
}
