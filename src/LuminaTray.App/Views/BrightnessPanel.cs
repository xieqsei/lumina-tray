using LuminaTray.App.Services;
using LuminaTray.App.Views.Settings;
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
    /// <summary>面板宽度，与 Windows 11 快速设置面板一致（实测 360）。</summary>
    private const double PanelWidth = 360;
    /// <summary>内容到面板边缘的距离，对齐系统面板（实测左右各 24）。</summary>
    private const double EdgePadding = 24;
    /// <summary>内容到面板上下边缘的距离，对齐系统面板。</summary>
    private const double VerticalPadding = 16;
    /// <summary>
    /// 面板圆角半径。必须与系统给窗口裁的圆角一致（Win11 的 DWMWCP_ROUND 约 8 DIP），
    /// 半径不一致时四角会在描边外侧露出一条底色，看着像重影；一致才能贴合。
    /// </summary>
    private const double CornerRadius = 8;

    private readonly MonitorService _monitors;
    private readonly SettingsStore _settings;
    private readonly Palette _palette;
    private readonly Action _openSettings;
    private readonly Action _displayOff;
    private readonly StackPanel _rowPanel = new() { Spacing = 2 };
    private readonly Dictionary<string, MonitorRowView> _rowMap = new();
    private readonly Border _root;
    private readonly StackPanel _layout;
    private Slider? _allSlider;
    private TextBlock? _allValue;
    private bool _suppressAll;
    private string _signature = string.Empty;
    private bool _isVisible;
    /// <summary>窗口是否已经移入可见区域。屏外结算尺寸期间为 false。</summary>
    private bool _revealed;
    /// <summary>弹出动画是否正在播放。期间不要移动窗口，否则会把它拽到终点造成闪跳。</summary>
    private bool _entrancePlaying;
    /// <summary>动画期间被推迟的贴合，动画结束后补做。</summary>
    private bool _pendingRefit;

    public BrightnessPanel(MonitorService monitors, SettingsStore settings,
        Action openSettings, Action displayOff)
    {
        _monitors = monitors;
        _settings = settings;
        _openSettings = openSettings;
        _displayOff = displayOff;
        _palette = Palette.For(WindowFx.IsDarkTheme(settings.Current.Theme));

        Title = "Lumina Tray";
        // 浮层只挂材质、不铺遮罩（面板自己画底板）。用自建控制器：内置 DesktopAcrylicBackdrop
        // 按应用级主题取色，深色主题下仍是浅色兜底，表现为无边框窗口四周一圈白边。
        if (WindowFx.HasBackdrop(settings.Current.BackgroundMode)) BackdropMaterial.ApplyChrome(this);

        var footer = BuildFooter();

        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(_rowPanel);

        // 不用 ScrollViewer：它在测量时会把「视口高度」当作内容高度回传，
        // 导致窗口贴合计算偏小、最后一行被裁掉。面板高度本来就不需要滚动。
        _layout = new StackPanel { Spacing = 8 };
        _layout.Children.Add(body);
        _layout.Children.Add(UiKit.Divider(_palette));
        _layout.Children.Add(footer);

        // 圆角半径与系统裁剪一致（见 CornerRadius），描边才能沿弧线贴合而不露缝。
        _root = new Border
        {
            Child = _layout,
            Background = UiKit.Brush(_palette.PanelBackground),
            BorderBrush = UiKit.Brush(_palette.PanelStroke),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(CornerRadius),
            Padding = new Thickness(EdgePadding, VerticalPadding, EdgePadding, VerticalPadding),
        };
        WindowFx.ApplyTheme(_root, settings.Current.Theme);
        Content = _root;

        WindowFx.MakePopup(this, _palette.IsDark);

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

    /// <summary>
    /// 底部：三个图标按钮（同步设置 / 关闭显示器 / 打开设置），右对齐。
    /// 版式照 Twinkle Tray 的托盘面板。
    /// </summary>
    private UIElement BuildFooter()
    {
        // 同步设置：亮着的图标表示已开启，点击切换
        var sync = UiKit.IconButton(Glyphs.Sync, _palette, Strings.T("sync_brightness"), 30);
        void PaintSync()
        {
            var on = _settings.Current.SyncBrightness;
            if (sync.Content is TextBlock glyph)
            {
                glyph.Foreground = UiKit.Brush(on ? _palette.Accent : _palette.TextPrimary);
            }
        }
        PaintSync();
        sync.Click += (_, _) =>
        {
            var next = !_settings.Current.SyncBrightness;
            _settings.Update(s => s.SyncBrightness = next);
            _settings.SaveNow();
            _monitors.SyncBrightness = next && !_settings.Current.BreakLinkedLevels;
            PaintSync();
            // 同步开了就合成一条滑块、关了才逐台列，行数变了要重建并重新贴合高度
            Rebuild(force: true);
            _root.UpdateLayout();
            Refit();
        };

        var power = UiKit.IconButton(Glyphs.Power, _palette, Strings.T("h_action_display_off"), 30);
        power.Click += (_, _) => _displayOff();

        var settings = UiKit.IconButton(UiKit.GlyphSettings, _palette, Strings.T("settings"), 30);
        settings.Click += (_, _) => _openSettings();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        buttons.Children.Add(sync);
        buttons.Children.Add(power);
        buttons.Children.Add(settings);
        return buttons;
    }

    private void OnMonitorsChanged(object? sender, EventArgs e)
    {
        if (!_isVisible) return;
        // 事件来自后台 DDC 线程，必须切回 UI 线程再碰控件
        DispatcherQueue.TryEnqueue(() =>
        {
            // 还没移入可见区域时不要贴合：窗口此时停在屏幕外做尺寸结算，
            // 这里一移动就会把半成品尺寸的面板摆到用户眼前。
            if (!_isVisible || !_revealed) return;
            Rebuild(force: false);
            // 弹出动画正在播时也不能移动窗口：那会把面板一把拽到终点，看起来就是闪一下。
            if (_entrancePlaying)
            {
                _pendingRefit = true;
                return;
            }
            // 后台刷新可能补出对比度/音量行，窗口高度要跟着重新贴合内容
            Refit();
        });
    }

    /// <summary>按内容算窗口尺寸并应用（宽度固定）。只测量内层内容，不依赖窗口当前尺寸，随时可调用。</summary>
    private Windows.Graphics.SizeInt32 MeasureSize()
    {
        // extra：Border 上下内边距 + 上下边框 2
        return WindowFx.FitToInnerContent(this, _layout, PanelWidth, extraDip: VerticalPadding * 2 + 2);
    }

    /// <summary>
    /// 窗口此刻在屏幕外，反复量高度直到连续两次相同（布局结算完），再移入可见区域并播放弹出动画。
    /// </summary>
    private void RevealWhenStable()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(25);
        timer.IsRepeating = true;

        Windows.Graphics.SizeInt32 last = default;
        var hasLast = false;
        var ticks = 0;

        timer.Tick += (_, _) =>
        {
            ticks++;
            if (!_isVisible)
            {
                timer.Stop();
                return;
            }

            var size = MeasureSize();
            var stable = hasLast && size.Width == last.Width && size.Height == last.Height;
            if (!stable && ticks <= 12)
            {
                last = size;
                hasLast = true;
                return;
            }

            timer.Stop();
            Reveal(size);
        };
        timer.Start();
    }

    /// <summary>把量好的窗口移入右下角并播放弹出动画。到这里窗口才第一次出现在用户眼前。</summary>
    private void Reveal(Windows.Graphics.SizeInt32 size)
    {
        try
        {
            var target = WindowFx.PanelPosition(this, size, 10);
            BringToFront();
            _revealed = true;
            _entrancePlaying = true;
            // 不要先 Move 到 target：那样用户会先看到一个完整的面板，动画才随后开始。
            // 交给 PlayWindowEntrance 直接从屏幕外摆到起点再滑入。
            WindowFx.PlayWindowEntrance(this, target, WindowFx.GetTaskbarEdge(), completed: () =>
            {
                _entrancePlaying = false;
                if (!_pendingRefit) return;
                _pendingRefit = false;
                Refit();
            });
        }
        catch (Exception ex)
        {
            Log.Write($"面板弹出失败: {ex}");
        }
    }

    private void Refit()
    {
        try
        {
            WindowFx.PlacePanel(this, MeasureSize(), 10);
        }
        catch (Exception ex)
        {
            Log.Write($"面板贴合失败: {ex}");
        }
    }

    private void Rebuild(bool force)
    {
        var snapshots = _monitors.GetSnapshots();
        // 同步状态也是布局的一部分：开了只有一条滑块、关了逐台列。不写进签名的话，
        // 在设置页改了同步开关再打开面板，行列表不会跟着变。
        var synced = _settings.Current.SyncBrightness && !_settings.Current.BreakLinkedLevels;
        var signature = (synced ? "sync|" : "split|") + string.Join("|", snapshots.Select(s =>
            $"{s.Id}/{s.SupportsBrightness}/{s.SupportsContrast}/{s.SupportsVolume}/{s.Number}/{s.FriendlyName}"));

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

        // 同步调整开着时只显示一个「所有显示器」滑块，一起调所有显示器；
        // 关掉才逐台显示。和原版面板的操作逻辑一致。
        if (synced && snapshots.Count > 1)
        {
            _rowPanel.Children.Add(BuildAllRow());
            UpdateAllSlider(snapshots);
            return;
        }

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
        var stack = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 0, 6) };

        // 标题行：显示器图标 + 「所有显示器」 + 当前值
        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleIcon = UiKit.Glyph(Glyphs.Monitor, 14, _palette.TextPrimary);
        titleIcon.Width = 18;
        titleIcon.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(titleIcon, 0);
        header.Children.Add(titleIcon);

        var title = UiKit.Text(Strings.T("all_monitors"), 12, _palette.TextPrimary, semiBold: true);
        title.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(title, 1);
        header.Children.Add(title);

        _allValue = UiKit.Text("0%", 12, _palette.TextSecondary, semiBold: true);
        _allValue.MinWidth = 36;
        _allValue.TextAlignment = TextAlignment.Right;
        _allValue.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_allValue, 2);
        header.Children.Add(_allValue);
        stack.Children.Add(header);

        // 滑块行：亮度图标 + 滑块，图标列与标题行同宽以便左对齐
        var sliderRow = new Grid { ColumnSpacing = 8 };
        sliderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sliderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var sliderIcon = UiKit.Glyph(Glyphs.Brightness, 14, _palette.TextSecondary);
        sliderIcon.Width = 18;
        sliderIcon.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(sliderIcon, 0);
        sliderRow.Children.Add(sliderIcon);

        _allSlider = new Slider
        {
            Minimum = 0,
            Maximum = 100,
            StepFrequency = 1,
            IsThumbToolTipEnabled = false,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(_allSlider, 1);
        sliderRow.Children.Add(_allSlider);
        stack.Children.Add(sliderRow);
        _allSlider.ValueChanged += (_, e) =>
        {
            if (_suppressAll) return;
            var value = (int)Math.Round(e.NewValue);
            _allValue!.Text = $"{value}%";
            _monitors.SetAllBrightness(value);
        };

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

        // 窗口隐藏时 XAML 树没有实例化，测量结果不可信：先给一个近似高度显示出来，
        // 布局完成后才能量出真实高度。这段「改尺寸」的过程必须发生在屏幕外——
        // 在可见状态下做的话，会看到面板先大后小地跳一下，像是背后还压着另一个窗口。
        var scale = WindowFx.ScaleOf(this);
        var approx = new Windows.Graphics.SizeInt32(
            (int)Math.Ceiling(PanelWidth * scale), (int)Math.Ceiling(420 * scale));
        var screen = Microsoft.UI.Windowing.DisplayArea.Primary.OuterBounds;
        AppWindow.Resize(approx);
        AppWindow.Move(new Windows.Graphics.PointInt32(screen.X, screen.Y - approx.Height - 40));
        AppWindow.Show();
        Activate();
        // 显示之后再摘一次 DWM 边框（最外 1px 的系统边框色）
        WindowFx.RemoveWindowBorder(this);
        NativeShell.SetForegroundWindow(WindowFx.HandleOf(this));
        _isVisible = true;
        _revealed = false;
        _root.UpdateLayout();

        // 尺寸在屏幕外贴合好再移回。首次布局未必一帧就结算完（字体、模板首次应用），
        // 所以要量到「连续两次结果相同」才移入，否则移入后还会再变一次尺寸，
        // 看起来像面板背后压着另一个窗口。
        RevealWhenStable();

        // 值在后台线程重新读取，读完后通过 MonitorsChanged 回填到滑块
        _ = Task.Run(async () =>
        {
            try
            {
                if (!_settings.Current.CheckCurrentValues) return;
                var extended = _settings.Current.EnableExtendedFeatures;

                // 有显示器从来没读成功过（启动时它可能还在休眠、DP 链路没协商好），
                // 只重读值救不回来：HMONITOR 与 DDC 句柄都可能已经失效，必须重新枚举。
                if (_settings.Current.EnableDdc && _monitors.GetSnapshots().Any(s => !s.SupportsBrightness))
                {
                    _monitors.Refresh(probeExtended: extended);
                }
                else
                {
                    _monitors.RefreshValues(includeExtended: extended);
                }

                // 显示器刚上电/唤醒时 DDC 要好几秒才响应，再补两次读取
                foreach (var delay in new[] { 1500, 5000 })
                {
                    if (!_monitors.GetSnapshots().Any(s => s.Error is not null)) break;
                    await Task.Delay(delay).ConfigureAwait(false);
                    _monitors.RefreshValues(includeExtended: false);
                }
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

        // 沿任务栏方向滑出屏幕，到位后再真正隐藏
        WindowFx.PlayWindowExit(this, WindowFx.GetTaskbarEdge(), completed: () =>
        {
            AppWindow.Hide();
            LastHiddenAt = Environment.TickCount64;
            Hidden?.Invoke();
        });
    }

    public bool HiddenVeryRecently => Environment.TickCount64 - LastHiddenAt < 400;
}
