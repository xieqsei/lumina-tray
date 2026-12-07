using LuminaTray.App.Services;
using LuminaTray.Core.Models;
using LuminaTray.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace LuminaTray.App.Views;

/// <summary>
/// 托盘左键唤出的亮度面板：毛玻璃背景 + 每台显示器一行滑块。
/// 面板只在你打开它时才读 DDC 值，关闭后连 DDC 句柄都会释放，后台不再有任何活动。
/// </summary>
internal sealed class BrightnessPanel : Window
{
    private const double PanelWidth = 372;

    private readonly MonitorService _monitors;
    private readonly SettingsStore _settings;
    private readonly Palette _palette;
    private readonly Action _openSettings;
    private readonly Action _rescan;
    private readonly StackPanel _rowPanel = new() { Spacing = 2 };
    private readonly Dictionary<string, MonitorRowView> _rowMap = new();
    private readonly TextBlock _subtitle;
    private readonly Border _root;
    private readonly StackPanel _layout;
    private Slider? _allSlider;
    private TextBlock? _allValue;
    private bool _suppressAll;
    private string _signature = string.Empty;
    private bool _isVisible;

    public BrightnessPanel(MonitorService monitors, SettingsStore settings, Action openSettings, Action rescan)
    {
        _monitors = monitors;
        _settings = settings;
        _openSettings = openSettings;
        _rescan = rescan;
        _palette = Palette.For(WindowFx.IsDarkTheme(settings.Current.Theme));

        Title = "Lumina Tray";
        // 浮层统一用亚克力（瞬时浮层的标准材质），但尊重「背景 = 无」
        if (WindowFx.HasBackdrop(settings.Current.BackgroundMode)) SystemBackdrop = new DesktopAcrylicBackdrop();

        _subtitle = UiKit.Text(Strings.T("panel_subtitle"), 11, _palette.TextSecondary);

        var header = BuildHeader();
        var footer = BuildFooter();

        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(header);
        body.Children.Add(UiKit.Divider(_palette));
        body.Children.Add(_rowPanel);

        // 不用 ScrollViewer：它在测量时会把「视口高度」当作内容高度回传，
        // 导致窗口贴合计算偏小、最后一行被裁掉。面板高度本来就不需要滚动。
        _layout = new StackPanel { Spacing = 8 };
        _layout.Children.Add(body);
        _layout.Children.Add(footer);

        _root = new Border
        {
            Child = _layout,
            Background = UiKit.Brush(_palette.PanelBackground),
            BorderBrush = UiKit.Brush(_palette.PanelStroke),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 12, 14, 10),
        };
        WindowFx.ApplyTheme(_root, settings.Current.Theme);
        Content = _root;

        WindowFx.MakePopup(this);

        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escape.Invoked += (_, args) =>
        {
            args.Handled = true;
            HidePanel();
        };
        _root.KeyboardAccelerators.Add(escape);

        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated && _isVisible) HidePanel();
        };

        _monitors.MonitorsChanged += OnMonitorsChanged;
        Rebuild(force: true);
    }

    public bool IsPanelVisible => _isVisible;

    public long LastHiddenAt { get; private set; }

    public event Action? Hidden;

    private UIElement BuildHeader()
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleStack = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(UiKit.Text(Strings.T("app_name"), 15, _palette.TextPrimary, semiBold: true));
        titleStack.Children.Add(_subtitle);
        Grid.SetColumn(titleStack, 0);
        grid.Children.Add(titleStack);

        var refresh = UiKit.IconButton(UiKit.GlyphRefresh, _palette, Strings.T("refresh"));
        refresh.Click += (_, _) => _rescan();
        Grid.SetColumn(refresh, 1);
        grid.Children.Add(refresh);

        var settings = UiKit.IconButton(UiKit.GlyphSettings, _palette, Strings.T("settings"));
        settings.Click += (_, _) => _openSettings();
        Grid.SetColumn(settings, 2);
        grid.Children.Add(settings);

        return grid;
    }

    private UIElement BuildFooter()
    {
        var steps = Strings.IsChinese
            ? $"{HotkeyText.Format(PrimaryBinding(HotkeyCommands.BrightnessDown))} / {HotkeyText.Format(PrimaryBinding(HotkeyCommands.BrightnessUp))} 调节亮度"
            : $"{HotkeyText.Format(PrimaryBinding(HotkeyCommands.BrightnessDown))} / {HotkeyText.Format(PrimaryBinding(HotkeyCommands.BrightnessUp))} to adjust";

        var stack = new StackPanel { Spacing = 2 };
        stack.Children.Add(UiKit.Text(steps, 10, _palette.TextSecondary));
        stack.Children.Add(UiKit.Text(Strings.T("identify_note"), 10, _palette.TextSecondary));
        return stack;
    }

    private void OnMonitorsChanged(object? sender, EventArgs e)
    {
        if (!_isVisible) return;
        // 事件来自后台 DDC 线程，必须切回 UI 线程再碰控件
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_isVisible) return;
            Rebuild(force: false);
            // 后台刷新可能补出对比度/音量行，窗口高度要跟着重新贴合内容
            Refit();
        });
    }

    /// <summary>按当前内容重新计算窗口高度并贴回右下角。</summary>
    private HotkeyBinding? PrimaryBinding(string command)
    {
        var entry = _settings.Current.Hotkeys.FirstOrDefault(item => item.Command == command);
        return entry?.Binding;
    }

    private void Refit()
    {
        try
        {
            // extra：Border 上下内边距 22 + 边框 2
            var size = WindowFx.FitToInnerContent(this, _layout, PanelWidth, extraDip: 24);
            WindowFx.PlaceBottomRight(this, size, 10, 10);
        }
        catch (Exception ex)
        {
            Log.Write($"面板贴合失败: {ex}");
        }
    }

    private void Rebuild(bool force)
    {
        var snapshots = _monitors.GetSnapshots();
        var signature = string.Join("|", snapshots.Select(s =>
            $"{s.Id}/{s.SupportsBrightness}/{s.SupportsContrast}/{s.SupportsVolume}/{s.Number}/{s.FriendlyName}"));

        _subtitle.Text = snapshots.Count == 0
            ? Strings.T("no_monitors")
            : Strings.IsChinese
                ? $"{Strings.T("panel_subtitle")} · {snapshots.Count} 台"
                : $"{Strings.T("panel_subtitle")} · {snapshots.Count} display{(snapshots.Count > 1 ? "s" : "")}";

        if (!force && signature == _signature)
        {
            foreach (var row in _rowMap)
            {
                var snapshot = snapshots.FirstOrDefault(s => s.Id == row.Key);
                if (snapshot is not null) row.Value.Apply(snapshot);
            }
            UpdateAllSlider(snapshots);
            return;
        }

        _signature = signature;
        _rowMap.Clear();
        _rowPanel.Children.Clear();
        _allSlider = null;
        _allValue = null;

        if (snapshots.Count == 0)
        {
            _rowPanel.Children.Add(new TextBlock
            {
                Text = Strings.T("no_monitors"),
                FontSize = 12,
                Foreground = UiKit.Brush(_palette.TextSecondary),
                Margin = new Thickness(2, 8, 2, 8),
            });
            return;
        }

        if (snapshots.Count > 1) _rowPanel.Children.Add(BuildAllRow());

        var showExtended = _settings.Current.ShowContrastAndVolume;
        foreach (var snapshot in snapshots)
        {
            var row = new MonitorRowView(snapshot, _palette, showExtended, OnValueChanged);
            _rowMap[snapshot.Id] = row;
            _rowPanel.Children.Add(row);
        }

        UpdateAllSlider(snapshots);
    }

    private UIElement BuildAllRow()
    {
        var stack = new StackPanel { Spacing = 0, Margin = new Thickness(0, 0, 0, 6) };

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(UiKit.Text(Strings.T("all_monitors"), 12, _palette.TextPrimary, semiBold: true));
        _allValue = UiKit.Text("0%", 12, _palette.TextSecondary, semiBold: true);
        _allValue.MinWidth = 36;
        _allValue.TextAlignment = TextAlignment.Right;
        Grid.SetColumn(_allValue, 1);
        header.Children.Add(_allValue);
        stack.Children.Add(header);

        _allSlider = new Slider
        {
            Minimum = 0,
            Maximum = 100,
            StepFrequency = 1,
            IsThumbToolTipEnabled = false,
            Margin = new Thickness(22, 0, 0, 0),
        };
        _allSlider.ValueChanged += (_, e) =>
        {
            if (_suppressAll) return;
            var value = (int)Math.Round(e.NewValue);
            _allValue!.Text = $"{value}%";
            _monitors.SetAllBrightness(value);
        };
        stack.Children.Add(_allSlider);

        return stack;
    }

    private void UpdateAllSlider(IReadOnlyList<MonitorSnapshot> snapshots)
    {
        if (_allSlider is null || _allValue is null) return;
        var supported = snapshots.Where(s => s.SupportsBrightness).ToList();
        if (supported.Count == 0) return;

        var average = (int)Math.Round(supported.Average(s => (s.Brightness - s.BrightnessMin) * 100.0 /
                                                              Math.Max(1, s.BrightnessMax - s.BrightnessMin)));
        _suppressAll = true;
        _allSlider.Value = Math.Clamp(average, 0, 100);
        _suppressAll = false;
        _allValue.Text = $"{average}%";
    }

    private void OnValueChanged(string monitorId, FeatureKind kind, int value)
    {
        _monitors.SetFeature(monitorId, kind, value);
        UpdateAllSlider(_monitors.GetSnapshots());
    }

    public void ShowPanel()
    {
        Rebuild(force: false);

        // 窗口隐藏时 XAML 树没有实例化，测量结果不可信；
        // 先给一个近似高度并显示，强制布局完成后再精确贴合成内容高度。
        var scale = WindowFx.ScaleOf(this);
        AppWindow.ResizeClient(new Windows.Graphics.SizeInt32(
            (int)Math.Ceiling(PanelWidth * scale), (int)Math.Ceiling(420 * scale)));
        AppWindow.Show();
        Activate();
        NativeShell.SetForegroundWindow(WindowFx.HandleOf(this));
        _isVisible = true;
        _root.UpdateLayout();
        Refit();
        BringToFront();

        // 值在后台线程重新读取，读完后通过 MonitorsChanged 回填到滑块
        _ = Task.Run(() =>
        {
            try
            {
                if (_settings.Current.CheckCurrentValues)
                    _monitors.RefreshValues(includeExtended: _settings.Current.EnableExtendedFeatures);
            }
            catch (Exception ex) { Log.Write($"面板刷新失败: {ex}"); }
        });
    }

    /// <summary>Hide/Show 之后 WinUI 的置顶状态可能失效，这里重新压到最上层。</summary>
    private void BringToFront()
    {
        try
        {
            var presenter = AppWindow.Presenter as Microsoft.UI.Windowing.OverlappedPresenter;
            if (presenter is not null) presenter.IsAlwaysOnTop = true;
            // 直接走 Win32：OverlappedPresenter 的置顶在某些情况下会被前台窗口压住
            var handle = WindowFx.HandleOf(this);
            NativeShell.SetWindowPos(handle, NativeShell.HwndTopmost, 0, 0, 0, 0,
                NativeShell.SwpNomove | NativeShell.SwpNosize | NativeShell.SwpNoactivate);
        }
        catch (Exception ex)
        {
            Log.Write($"置顶失败: {ex.Message}");
        }
    }

    public void HidePanel()
    {
        if (!_isVisible) return;
        _isVisible = false;
        LastHiddenAt = Environment.TickCount64;
        AppWindow.Hide();
        Hidden?.Invoke();
    }

    public bool HiddenVeryRecently => Environment.TickCount64 - LastHiddenAt < 400;
}
