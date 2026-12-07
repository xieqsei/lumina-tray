using LuminaTray.App.Services;
using LuminaTray.App.Views.Settings;
using LuminaTray.Core.Services;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;
using Windows.UI.Core;

namespace LuminaTray.App.Views;

/// <summary>
/// 设置窗口：左侧原生 NavigationView（六个一级入口，可折叠成图标栏）+ 右侧分区内容。
/// 壳层与 AutoHotPie 一致：侧栏展开/收起、选中指示条都由 NavigationView 自带动画完成。
/// </summary>
internal sealed class SettingsWindow : Window
{
    private const double OpenPaneLength = 216;

    private readonly SettingsContext _context;
    private readonly Dictionary<string, (string Label, string Glyph, Func<SettingsContext, UIElement> Build)> _pages = new();
    private readonly NavigationView _nav;
    private readonly ScrollViewer _pageScroll;
    private readonly Grid _titleBar;
    private readonly TextBlock _titleText;
    private readonly Image _titleIcon;

    private Palette _palette;
    private string _currentPage = "general";
    private Border? _root;
    private Action<HotkeyBinding?>? _captureCallback;
    private string _monitorSignature = string.Empty;
    private bool _windowActive = true;

    public SettingsWindow(SettingsContext context)
    {
        _context = context;
        _palette = context.Palette;

        Title = Strings.T("settings_title");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1020, 720));
        CenterOnPrimary(1020, 720);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));

        RegisterPages();

        // ---------------------------------------------------------------- 标题栏
        // 系统标题栏是纯色，和「材质 + 30% 遮罩」的内容区必然有色差。
        // 这里把标题栏并入内容区（照 AutoHotPie），整窗共用同一层材质。

        // 标题栏是自绘的（标题栏并进了内容区），左上角图标得自己放图片，
        // 系统窗口图标只管任务栏和 Alt+Tab
        _titleIcon = new Image
        {
            Width = 16,
            Height = 16,
            HorizontalAlignment = HorizontalAlignment.Left,
            Source = LogoSource(_palette.IsDark),
        };

        _titleText = new TextBlock
        {
            Text = Strings.T("settings_title"),
            FontSize = 12,
            Foreground = UiKit.Brush(_palette.TextPrimary),
            VerticalAlignment = VerticalAlignment.Center,
        };

        _titleBar = new Grid
        {
            Height = 40,
            Padding = new Thickness(16, 0, 0, 0),
            ColumnSpacing = 8,
        };
        _titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_titleIcon, 0);
        Grid.SetColumn(_titleText, 1);
        _titleBar.Children.Add(_titleIcon);
        _titleBar.Children.Add(_titleText);

        // ---------------------------------------------------------------- 内容区

        _pageScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            // 面板空白处点击不把焦点代理给第一个控件（AutoHotPie 踩过的坑）
            IsTabStop = true,
            // 与 PiezzaKey 设置页一致：四周 16，顶部 12
            Padding = new Thickness(16, 12, 16, 16),
        };

        // ---------------------------------------------------------------- 侧栏

        _nav = new NavigationView
        {
            PaneDisplayMode = NavigationViewPaneDisplayMode.Left,
            IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            IsSettingsVisible = false,
            IsPaneToggleButtonVisible = true,
            IsPaneOpen = false,
            OpenPaneLength = OpenPaneLength,
            CompactPaneLength = 48,
            // 标题栏已经并入内容区（上方单独一行），NavigationView 不需要再让出 32px
            IsTitleBarAutoPaddingEnabled = false,
            Content = _pageScroll,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
        };
        _nav.SelectionChanged += OnNavSelectionChanged;

        foreach (var (id, (label, glyph, _)) in _pages)
        {
            var item = new NavigationViewItem
            {
                Tag = id,
                Content = label,
                // 底部入口在图标栏里居中显示，放大一档更醒目（同 PiezzaKey 的「关于」）
                Icon = new FontIcon { Glyph = glyph, FontSize = id == "updates" ? 20 : 16 },
            };
            // 与 PiezzaKey 的壳层一致：维护类入口固定在侧栏底部
            if (id == "updates") _nav.FooterMenuItems.Add(item);
            else _nav.MenuItems.Add(item);
        }

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(_titleBar, 0);
        Grid.SetRow(_nav, 1);
        layout.Children.Add(_titleBar);
        layout.Children.Add(_nav);

        var root = new Border { Child = layout };
        _root = root;

        var backdropMode = context.Settings.BackgroundMode;
        WindowFx.ApplyTheme(root, context.Settings.Theme);
        root.RequestedTheme = _palette.ElementTheme;
        Content = root;
        // 内容已进树：扩展标题栏并指定拖动区域（标题栏因此与页面共用同一层材质）
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(_titleBar);
        WindowFx.ApplyTitleBarTheme(this, _palette.IsDark);
        // 背景：遮罩 + 材质（顺序同 PiezzaKey）。窗口尚未激活，先按激活态落一次。
        WindowFx.ApplyBackdrop(this, context.Settings, light: !_palette.IsDark, active: true);

        // 折叠状态的侧栏自带一层「应用内亚克力」，会盖在窗口材质上形成一条色带；
        // 整窗共用同一层材质，侧栏底色必须透明。
        _nav.Resources["NavigationViewDefaultPaneBackground"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);

        // 遮罩色、材质主题、标题栏三键都跟着根元素主题走（不回读 Window 属性，关闭过程中会崩）。
        root.ActualThemeChanged += OnRootThemeChanged;
        Activated += OnWindowActivated;

        // XAML 里的 IsPaneOpen=False 会被 NavigationView 加载后的自适应状态覆盖，这里再钉一次
        _nav.Loaded += (_, _) => _nav.IsPaneOpen = false;

        var startPage = context.StartPage is not null && _pages.ContainsKey(context.StartPage)
            ? context.StartPage
            : "general";
        ShowPage(startPage);
        SelectNavItem(startPage);
        _monitorSignature = MonitorSignature();

        // 启动时枚举可能还没完成，显示器到位后重建当前页，避免出现「未检测到显示器」。
        // 窗口关闭后必须退订，否则事件会拽着已销毁的窗口不放。
        void OnMonitorsChangedEvent(object? sender, EventArgs e) =>
            DispatcherQueue.TryEnqueue(OnMonitorsChanged);
        context.Monitors.MonitorsChanged += OnMonitorsChangedEvent;
        Closed += (_, _) =>
        {
            context.Monitors.MonitorsChanged -= OnMonitorsChangedEvent;
            if (_root is not null) BackdropMaterial.ReleaseWindow(_root);
        };
    }

    /// <summary>窗口激活状态变化：失焦时材质着色压到 100%（灰化），回焦还原。</summary>
    private void OnWindowActivated(object sender, Microsoft.UI.Xaml.WindowActivatedEventArgs args)
    {
        var active = args.WindowActivationState != WindowActivationState.Deactivated;
        if (active == _windowActive) return;
        _windowActive = active;
        if (_root is not null) BackdropMaterial.RefreshOverlay(_root, active);
    }

    private void OnRootThemeChanged(FrameworkElement sender, object args)
    {
        BackdropMaterial.RefreshOverlay(sender, _windowActive);
        WindowFx.ApplyTitleBarTheme(this, sender.ActualTheme != ElementTheme.Light);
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
    /// <summary>品牌图标：深色主题取浅色线条版，浅色主题取深色线条版。</summary>
    private static ImageSource LogoSource(bool dark) => new BitmapImage(new Uri(
        Path.Combine(AppContext.BaseDirectory, "Assets", dark ? "logo-light.png" : "logo-dark.png")));

    public void ApplyAppearance()
    {
        try
        {            var theme = _context.Settings.Theme;
            var themeChanged = _palette.IsDark != WindowFx.IsDarkTheme(theme);
            _palette = Palette.For(WindowFx.IsDarkTheme(theme));
            // 各设置页都从 context 取色：必须同步换掉，否则重建出来的卡片仍是旧主题的颜色。
            _context.Palette = _palette;

            var backdropMode = _context.Settings.BackgroundMode;

            // 先落主题（根元素 ActualTheme 变化会驱动材质按新主题重推默认值），再重铺背景。
            if (_root is not null)
            {
                WindowFx.ApplyTheme(_root, theme);
                _root.RequestedTheme = _palette.ElementTheme;
            }
            WindowFx.ApplyBackdrop(this, _context.Settings, light: !_palette.IsDark, active: _windowActive);
            WindowFx.ApplyTitleBarTheme(this, _palette.IsDark);
            _titleText.Foreground = UiKit.Brush(_palette.TextPrimary);
            if (themeChanged) _titleIcon.Source = LogoSource(_palette.IsDark);
            var title = Strings.T("settings_title");
            var languageChanged = _titleText.Text != title;
            _titleText.Text = title;

            // 只有主题或语言真的变了才重建页面：只换背景时页面颜色没变，
            // 重建会让开关重播「打开」动画、滚动位置回到顶部。
            if (languageChanged) RefreshNavLabels();
            if (themeChanged || languageChanged) RefreshCurrentPage();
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
        // 底部入口是「关于」：图标用信息图标，与 PiezzaKey 的壳层一致
        _pages["updates"] = (Strings.T("nav_updates"), Glyphs.Info, UpdatesPage.Build);
    }

    private void CenterOnPrimary(int widthPx, int heightPx)
    {
        var area = Microsoft.UI.Windowing.DisplayArea.Primary.WorkArea;
        AppWindow.Move(new Windows.Graphics.PointInt32(
            area.X + (area.Width - widthPx) / 2,
            area.Y + Math.Max(0, (area.Height - heightPx) / 2)));
    }

    // ---------------------------------------------------------------- 导航

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem item && item.Tag is string id)
        {
            ShowPage(id);
        }
    }

    private void SelectNavItem(string id)
    {
        foreach (var item in NavItems())
        {
            if (item.Tag is string tag && tag == id)
            {
                if (!ReferenceEquals(_nav.SelectedItem, item)) _nav.SelectedItem = item;
                return;
            }
        }
    }

    /// <summary>主区 + 底部两组的导航项（选中与文案刷新都要覆盖）。</summary>
    private IEnumerable<NavigationViewItem> NavItems()
    {
        foreach (var item in _nav.MenuItems.OfType<NavigationViewItem>()) yield return item;
        foreach (var item in _nav.FooterMenuItems.OfType<NavigationViewItem>()) yield return item;
    }

    /// <summary>切换语言后侧栏文字要跟着变（导航项是构造期建的，不会自己重取文案）。</summary>
    private void RefreshNavLabels()
    {
        foreach (var item in NavItems())
        {
            if (item.Tag is string id && _pages.TryGetValue(id, out var page)) item.Content = page.Label;
        }
    }

    private void ShowPage(string id, bool animate = true)
    {
        if (!_pages.TryGetValue(id, out var page)) return;
        _currentPage = id;

        var content = new StackPanel { Spacing = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        // 关于页的品牌区（图标 + 名字 + 版本）就是它的标题，不再叠一层页面大标题
        if (id != "updates") content.Children.Add(SettingsUi.PageTitle(page.Label, _palette));
        content.Children.Add(page.Build(_context));
        _pageScroll.Content = content;
        _pageScroll.ChangeView(null, 0, null, true);
        if (animate) UiKit.SlideFadeIn(content);
    }

    /// <summary>某一页内部结构变化（增删时间点、快捷键等）后重建该页。</summary>
    public void RefreshCurrentPage()
    {
        // 重建会把滚动位置打回顶部；对「页内某一张卡片里的开关」来说这很难受，
        // 所以记住原位置，等下一帧布局完成后再还原。
        var offset = _pageScroll.VerticalOffset;
        ShowPage(_currentPage, animate: false);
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
