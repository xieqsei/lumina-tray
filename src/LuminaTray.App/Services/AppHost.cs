using System.Diagnostics;
using LuminaTray.App.Views;
using LuminaTray.App.Views.Settings;
using LuminaTray.Core.Models;
using LuminaTray.Core.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace LuminaTray.App.Services;

/// <summary>
/// 应用编排层：托盘、面板、设置、快捷键、显示器事件之间的胶水。
///
/// 线程约定：
///  - UI 线程：只做窗口与控件操作；
///  - 后台线程：所有 DDC/WMI 读写与显示器枚举（可能阻塞几十到几百毫秒）；
///  - 消息线程：托盘与热键（ShellHost 内部），事件通过 DispatcherQueue 回到 UI。
/// </summary>
internal sealed class AppHost
{
    private const int MaxHotkeys = 30;

    private readonly DispatcherQueue _dispatcher;
    private readonly SettingsStore _settings = new();
    private readonly MonitorService _monitors;
    private readonly ShellHost _shell = new();
    private readonly ScheduleService _schedule;
    private readonly Dictionary<string, int> _cycleIndex = new();

    private BrightnessPanel? _panel;
    private SettingsWindow? _settingsWindow;
    private TrayMenuWindow? _trayMenu;
    private CancellationTokenSource? _displayDebounce;
    private CancellationTokenSource? _ddcRetry;
    private Timer? _trimTimer;
    private Mutex? _instanceMutex;
    private EventWaitHandle? _showPanelEvent;
    private EventWaitHandle? _showSettingsEvent;
    private bool _openSettingsOnStart;
    private string? _startPage;
    private int _refreshGate;
    private bool _exiting;

    public AppHost()
    {
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _settings.Load();
        Strings.SetLanguage(_settings.Current.Language);

        _monitors = new MonitorService(new CapabilityStore());
        _schedule = new ScheduleService(_monitors, _settings);
        _monitors.WriteFailed += (_, message) => Log.Write($"写入失败: {message}");

        SyncRuntimeSettings();
    }

    public void Start(string[] commandLine)
    {
        var wantSettings = commandLine.Any(argument =>
            argument.Equals("--settings", StringComparison.OrdinalIgnoreCase));
        _openSettingsOnStart = wantSettings;
        _startPage = commandLine
            .FirstOrDefault(argument => argument.StartsWith("--page=", StringComparison.OrdinalIgnoreCase))
            ?.Substring("--page=".Length);

        if (!AcquireSingleInstance(wantSettings))
        {
            Log.Write("已有实例在运行，唤醒后退出");
            try
            {
                if (wantSettings) _showSettingsEvent?.Set();
                else _showPanelEvent?.Set();
            }
            catch { /* 忽略 */ }
            Application.Current.Exit();
            return;
        }

        var started = Stopwatch.StartNew();
        var icons = IconPaths();
        _shell.Start(icons.Light, icons.Dark);
        _shell.TrayLeftClick += () => _dispatcher.TryEnqueue(TogglePanel);
        _shell.TrayRightClick += (x, y) => _dispatcher.TryEnqueue(() => ShowTrayMenu(x, y));
        _shell.TrayScrolled += delta => _dispatcher.TryEnqueue(() => OnTrayScrolled(delta));
        _shell.HotkeyPressed += OnHotkey;
        _shell.DisplayChanged += OnDisplayChanged;
        _shell.SessionLockChanged += locked => _dispatcher.TryEnqueue(() => ApplyLockState(locked));
        _shell.SystemThemeChanged += () => Log.Write("系统主题变化");

        ApplyHotkeys();
        UpdateTooltip();

        if (_openSettingsOnStart) _dispatcher.TryEnqueue(OpenSettings);

        _ = Task.Run(InitialRefresh);

        Log.Write($"外壳启动完成 {started.ElapsedMilliseconds}ms");
        Log.Flush();
    }

    // ------------------------------------------------------------ 设置同步

    /// <summary>把设置推进到各个服务（不落盘）。</summary>
    private void SyncRuntimeSettings()
    {
        var current = _settings.Current;
        _monitors.Options = current.Monitors;
        _monitors.EnableDdc = current.EnableDdc;
        _monitors.EnableWmi = current.EnableWmi;
        _monitors.EnableGamma = current.EnableGamma;
        _monitors.EnableExtended = current.EnableExtendedFeatures;
        _monitors.HideInactiveInternal = current.HideInactiveInternal;
        _monitors.SyncBrightness = current.SyncBrightness && !current.BreakLinkedLevels;
        _monitors.Writer.DebounceMs = Math.Clamp(current.WriteCoalesceMs, 10, 2000);

        foreach (var monitor in _monitors.GetAllSnapshots())
        {
            if (current.Monitors.ContainsKey(monitor.Id)) continue;
            current.Monitors[monitor.Id] = new MonitorOptions();
        }
    }

    // ------------------------------------------------------------ 初始化 / 事件

    private void InitialRefresh()
    {
        var started = Stopwatch.StartNew();
        _monitors.Refresh(probeExtended: false);
        SyncRuntimeSettings();
        Log.Write($"首次枚举 + 读取亮度 {started.ElapsedMilliseconds}ms");

        if (_settings.Current.RestoreBrightnessOnStartup) RestoreBrightness();

        _schedule.Start();
        _schedule.ApplyAtStartup();

        _dispatcher.TryEnqueue(UpdateTooltip);

        // 开机时显示器往往还没初始化完，DDC 要过一会儿才响应。首次枚举失败的话
        // 托盘会一直少算一台，所以隔两秒对有问题的显示器再枚举一次。
        _ = Task.Run(async () =>
        {
            try
            {
                if (!_settings.Current.EnableDdc) return;
                await Task.Delay(2000).ConfigureAwait(false);
                if (!_monitors.GetSnapshots().Any(s => !s.SupportsBrightness)) return;
                Log.Write("启动后有显示器未识别到亮度，重新枚举");
                _monitors.Refresh(probeExtended: false);
                _dispatcher.TryEnqueue(UpdateTooltip);
            }
            catch (Exception ex) { Log.Write($"启动重试枚举失败: {ex}"); }
        });
    }

    private void RestoreBrightness()
    {
        var saved = _settings.Current.SavedBrightness;
        if (saved.Count == 0) return;

        var applied = 0;
        foreach (var monitor in _monitors.GetSnapshots())
        {
            if (!monitor.SupportsBrightness) continue;
            if (!saved.TryGetValue(monitor.Id, out var value)) continue;
            if (Math.Abs(value - monitor.Brightness) < 1) continue;
            _monitors.SetFeature(monitor.Id, FeatureKind.Brightness, value);
            applied++;
        }
        if (applied > 0) Log.Write($"已恢复 {applied} 台显示器的上次亮度");
    }

    private void PersistBrightness()
    {
        var snapshots = _monitors.GetSnapshots();
        if (snapshots.Count == 0) return;
        _settings.Update(s =>
        {
            s.SavedBrightness.Clear();
            foreach (var monitor in snapshots)
            {
                if (monitor.SupportsBrightness) s.SavedBrightness[monitor.Id] = monitor.Brightness;
            }
        });
    }

    private void OnDisplayChanged()
    {
        _displayDebounce?.Cancel();
        _displayDebounce?.Dispose();
        _displayDebounce = new CancellationTokenSource();
        var token = _displayDebounce.Token;

        _ = Task.Run(async () =>
        {
            try { await Task.Delay(600, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }

            // 显示拓扑变化可能短时间连发多次，这里做单飞保护
            if (Interlocked.Exchange(ref _refreshGate, 1) == 1) return;
            try
            {
                Log.Write("检测到显示拓扑变化，重新枚举");
                _monitors.Refresh(probeExtended: false);
                SyncRuntimeSettings();
                if (_settings.Current.AutoApplyOnDisplayChange) RestoreBrightness();
                _dispatcher.TryEnqueue(UpdateTooltip);
                RetryFailedMonitors();
            }
            finally
            {
                Volatile.Write(ref _refreshGate, 0);
            }
        });
    }

    /// <summary>
    /// 显示器刚上电时 DDC 要几十秒才响应（dxva2 返回 I2C 错误）。枚举后如果还有
    /// 显示器暂时读不到，就在后台隔一段时间补读几次，不用等用户下次打开面板。
    /// </summary>
    private void RetryFailedMonitors()
    {
        _ddcRetry?.Cancel();
        _ddcRetry?.Dispose();
        var cts = new CancellationTokenSource();
        _ddcRetry = cts;
        var token = cts.Token;

        _ = Task.Run(async () =>
        {
            foreach (var delay in new[] { 20_000, 45_000, 90_000 })
            {
                try
                {
                    if (!_monitors.GetSnapshots().Any(s => s.Error is not null)) return;
                    await Task.Delay(delay, token).ConfigureAwait(false);
                    if (token.IsCancellationRequested) return;
                    if (!_monitors.GetSnapshots().Any(s => s.Error is not null)) return;
                    Log.Write("补读暂时失败的显示器");
                    _monitors.RefreshValues(includeExtended: false);
                    _dispatcher.TryEnqueue(UpdateTooltip);
                }
                catch (OperationCanceledException) { return; }
                catch (Exception ex) { Log.Write($"补读显示器失败: {ex.Message}"); return; }
            }
        });
    }

    private void ApplyLockState(bool locked)
    {
        var suspended = locked && _settings.Current.DisableOnLockScreen;
        _monitors.Suspended = suspended;
        _schedule.IsPaused = suspended;
        Log.Write(locked ? "会话已锁定，暂停显示器访问" : "会话已解锁，恢复显示器访问");
        if (!locked) _schedule.Reapply();
    }

    // ------------------------------------------------------------ 快捷键

    private void OnHotkey(int id)
    {
        var entries = _settings.Current.Hotkeys;
        var index = id - 1;
        if (index < 0 || index >= entries.Count) return;

        var entry = entries[index];
        switch (entry.Command)
        {
            case HotkeyCommands.BrightnessUp:
                _monitors.AdjustBrightness(Math.Max(1, entry.Value));
                break;
            case HotkeyCommands.BrightnessDown:
                _monitors.AdjustBrightness(-Math.Max(1, entry.Value));
                break;
            case HotkeyCommands.BrightnessSet:
                _monitors.SetBrightnessPercent(null, entry.Value);
                break;
            case HotkeyCommands.BrightnessCycle:
                CycleBrightness(entry);
                break;
            case HotkeyCommands.TogglePanel:
                _dispatcher.TryEnqueue(TogglePanel);
                break;
            case HotkeyCommands.OpenSettings:
                _dispatcher.TryEnqueue(OpenSettings);
                break;
            case HotkeyCommands.DisplayOff:
                TurnOffDisplays();
                break;
        }

        _dispatcher.TryEnqueue(UpdateTooltip);
    }

    private void CycleBrightness(HotkeyEntry entry)
    {
        var values = (entry.Values ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(text => int.TryParse(text.Trim(), out var value) ? Math.Clamp(value, 0, 100) : -1)
            .Where(value => value >= 0)
            .ToList();
        if (values.Count == 0) return;

        var index = _cycleIndex.TryGetValue(entry.Id, out var current) ? current : -1;
        index = (index + 1) % values.Count;
        _cycleIndex[entry.Id] = index;
        _monitors.SetBrightnessPercent(null, values[index]);
    }

    private void OnTrayScrolled(int delta)
    {
        var current = _settings.Current;
        if (!current.ScrollAdjust || delta == 0) return;

        var step = Math.Max(1, current.ScrollAmount);
        var direction = delta > 0 ? 1 : -1;
        if (current.InvertScroll) direction = -direction;

        var snapshots = _monitors.GetSnapshots().Where(item => item.SupportsBrightness).ToList();
        if (snapshots.Count == 0) return;

        var average = snapshots.Average(item =>
            (item.Brightness - item.BrightnessMin) * 100.0 / Math.Max(1, item.BrightnessMax - item.BrightnessMin));
        var target = (int)Math.Round(Math.Clamp(average + step * direction, 0, 100));
        _monitors.SetBrightnessPercent(null, target);
        UpdateTooltip();
    }

    private void TurnOffDisplays()
    {
        var current = _settings.Current;
        switch (current.SleepAction)
        {
            case "none":
                return;
            case "ddcci":
                HardwarePowerOff(current.PowerOffValue);
                break;
            case "ps_ddcci":
                HardwarePowerOff(current.PowerOffValue);
                DisplayPower.SoftwareOff();
                break;
            default:
                DisplayPower.SoftwareOff();
                break;
        }
    }

    private void HardwarePowerOff(int value)
    {
        var snapshots = _monitors.GetSnapshots().Where(item => item.SupportsBrightness).ToList();
        foreach (var monitor in snapshots)
        {
            if (value == 6)
            {
                _monitors.TrySetPowerMode(monitor.Id, 4);
                Thread.Sleep(120);
                _monitors.TrySetPowerMode(monitor.Id, 5);
            }
            else
            {
                _monitors.TrySetPowerMode(monitor.Id, (uint)Math.Clamp(value, 4, 5));
            }
        }
        Log.Write($"已发送 DDC 电源关闭信号（{snapshots.Count} 台）");
    }

    private IReadOnlyList<int> ApplyHotkeys()
    {
        var entries = _settings.Current.Hotkeys;
        var bindings = new List<(int, uint, uint)>(entries.Count);
        for (var i = 0; i < entries.Count && i < MaxHotkeys; i++)
        {
            var binding = entries[i].Binding;
            if (binding.IsValid) bindings.Add((i + 1, binding.Modifiers, binding.Key));
        }
        return _shell.ApplyHotkeys(bindings);
    }

    private void UpdateTooltip()
    {
        var snapshots = _monitors.GetSnapshots();
        var supported = snapshots.Where(s => s.SupportsBrightness).ToList();
        if (supported.Count == 0)
        {
            _shell.SetTooltip("Lumina Tray");
            return;
        }

        var average = (int)Math.Round(supported.Average(s =>
            (s.Brightness - s.BrightnessMin) * 100.0 / Math.Max(1, s.BrightnessMax - s.BrightnessMin)));

        _shell.SetTooltip($"Lumina Tray · {average}%");
    }

    // ------------------------------------------------------------ 窗口

    private void TogglePanel()
    {
        if (_panel is { IsPanelVisible: true })
        {
            _panel.HidePanel();
            return;
        }
        // 点击托盘时面板刚因失焦关闭，这一次点击视为“关闭”
        if (_panel is { HiddenVeryRecently: true }) return;
        ShowPanel();
    }

    private void ShowPanel()
    {
        CancelWorkingSetTrim();
        _trayMenu?.HideMenu();
        if (_panel is null)
        {
            _panel = new BrightnessPanel(_monitors, _settings, OpenSettings, TurnOffDisplays);
            _panel.Hidden += OnPanelHidden;
        }
        _panel.ShowPanel();
    }

    private void OnPanelHidden()
    {
        PersistBrightness();
        _settings.SaveNow();
        _ = Task.Run(() => _monitors.ReleaseIdleHandles());
        UpdateTooltip();
        ScheduleWorkingSetTrim();
    }

    private void ShowTrayMenu(int x, int y)
    {
        CancelWorkingSetTrim();
        if (_trayMenu is null)
        {
            _trayMenu = new TrayMenuWindow(_settings);
            _trayMenu.OpenPanel += ShowPanel;
            _trayMenu.OpenSettings += OpenSettings;
            _trayMenu.Rescan += RescanMonitors;
            _trayMenu.DisplayOff += TurnOffDisplays;
            _trayMenu.ExitRequested += ExitApplication;
            _trayMenu.Hidden += ScheduleWorkingSetTrim;
        }
        _trayMenu.ShowAt(x, y);
    }

    private void OpenSettings()
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }

        CancelWorkingSetTrim();
        var context = new SettingsContext
        {
            Store = _settings,
            Monitors = _monitors,
            Palette = Palette.For(WindowFx.IsDarkTheme(_settings.Current.Theme)),
            AppearanceChanged = OnAppearanceChanged,
            RescanMonitors = RescanMonitors,
            HotkeysChanged = OnHotkeysChanged,
            ScheduleChanged = () => _schedule.Reapply(),
            ResetSettings = OnResetSettings,
            RefreshPage = () => _settingsWindow?.RefreshCurrentPage(),
            CaptureHotkey = capture => _settingsWindow?.BeginCapture(capture),
            StartPage = _startPage,
        };

        try
        {
            _settingsWindow = new SettingsWindow(context);
            _settingsWindow.Closed += (_, _) =>
            {
                _settingsWindow = null;
                ScheduleWorkingSetTrim();
            };
            _settingsWindow.Activate();
            NativeShell.SetForegroundWindow(WindowFx.HandleOf(_settingsWindow));
            Log.Write("设置窗口已打开");
        }
        catch (Exception ex)
        {
            _settingsWindow = null;
            Log.Write($"打开设置窗口失败: {ex}");
        }
        finally
        {
            Log.Flush();
        }
    }

    // ------------------------------------------------------------ 工作集

    /// <summary>窗口收起后等这么久再修剪，避免用户来回开关面板时反复 page-in。</summary>
    private static readonly TimeSpan TrimDelay = TimeSpan.FromSeconds(30);

    private void ScheduleWorkingSetTrim()
    {
        _trimTimer?.Dispose();
        _trimTimer = new Timer(_ => _dispatcher.TryEnqueue(TrimWorkingSetIfIdle),
            null, TrimDelay, Timeout.InfiniteTimeSpan);
    }

    private void CancelWorkingSetTrim()
    {
        _trimTimer?.Dispose();
        _trimTimer = null;
    }

    /// <summary>
    /// WinUI 的原生资源一旦初始化就不会归还，所以打开过窗口后私有工作集会停在 40-50MB。
    /// 所有窗口都收起时把工作集换出到 pagefile，后台常驻就只剩几 MB；
    /// 下次打开面板多一次 page-in（SSD 上几十毫秒），换来闲置时不再占物理内存。
    /// </summary>
    private void TrimWorkingSetIfIdle()
    {
        if (_panel is { IsPanelVisible: true }) return;
        if (_trayMenu is { IsMenuVisible: true }) return;
        if (_settingsWindow is not null) return;
        NativeShell.TrimWorkingSet();
        Log.Write("已修剪工作集");
    }

    private void RescanMonitors()
    {
        _ = Task.Run(() =>
        {
            _monitors.Refresh(probeExtended: true);
            SyncRuntimeSettings();
            _dispatcher.TryEnqueue(UpdateTooltip);
            // 扫描会改变「支持/不支持」的结论，设置页开着就重建当前页，
            // 否则用户在 DDC/CI 功能页切了开关后卡片内容不会更新。
            _dispatcher.TryEnqueue(() => _settingsWindow?.RefreshCurrentPage());
        });
    }

    private void OnHotkeysChanged()
    {
        SyncRuntimeSettings();
        var failed = ApplyHotkeys();
        if (failed.Count > 0) Log.Write($"有 {failed.Count} 个快捷键注册失败（可能被占用）");
    }

    private void OnResetSettings()
    {
        _settings.Reset();
        Strings.SetLanguage(_settings.Current.Language);
        SyncRuntimeSettings();
        ApplyHotkeys();
        StartupRegistrar.SetEnabled(_settings.Current.StartWithWindows);
        Log.Write("设置已重置为默认值");
    }

    /// <summary>主题/语言/模糊/图标变化：重建弹窗与设置窗口，让新样式立即生效。</summary>
    private void OnAppearanceChanged()
    {
        _dispatcher.TryEnqueue(() =>
        {
            SyncRuntimeSettings();

            var icons = IconPaths();
            _shell.SwitchIcons(icons.Light, icons.Dark);

            if (_panel is not null)
            {
                _panel.Hidden -= OnPanelHidden;
                _panel.Close();
                _panel = null;
            }
            _trayMenu?.Close();
            _trayMenu = null;

            // 在原窗口上换材质/主题。重建窗口会触发 WinUI「最后一个窗口关闭即退出」，
            // 导致进程直接消失。
            _settingsWindow?.ApplyAppearance();
        });
    }

    private (string Light, string Dark) IconPaths()
    {
        var assets = Path.Combine(AppContext.BaseDirectory, "Assets");
        var style = _settings.Current.TrayIcon;
        var light = Path.Combine(assets, $"tray-{style}-light.ico");
        var dark = Path.Combine(assets, $"tray-{style}-dark.ico");
        if (!File.Exists(light)) light = Path.Combine(assets, "tray-light.ico");
        if (!File.Exists(dark)) dark = Path.Combine(assets, "tray-dark.ico");
        return (light, dark);
    }

    // ------------------------------------------------------------ 生命周期

    private bool AcquireSingleInstance(bool wantSettings)
    {
        const string mutexName = @"Local\LuminaTray.SingleInstance";
        const string panelEventName = @"Local\LuminaTray.ShowPanel";
        const string settingsEventName = @"Local\LuminaTray.ShowSettings";

        try
        {
            _instanceMutex = new Mutex(true, mutexName, out var created);
            if (!created)
            {
                _showPanelEvent = EventWaitHandle.OpenExisting(panelEventName);
                _showSettingsEvent = EventWaitHandle.OpenExisting(settingsEventName);
                return false;
            }

            _showPanelEvent = new EventWaitHandle(false, EventResetMode.AutoReset, panelEventName);
            _showSettingsEvent = new EventWaitHandle(false, EventResetMode.AutoReset, settingsEventName);
            var handles = new WaitHandle[] { _showPanelEvent, _showSettingsEvent };
            var listener = new Thread(() =>
            {
                while (true)
                {
                    var index = WaitHandle.WaitAny(handles);
                    if (index == 0) _dispatcher.TryEnqueue(ShowPanel);
                    else if (index == 1) _dispatcher.TryEnqueue(OpenSettings);
                }
            })
            {
                IsBackground = true,
                Name = "LuminaTray.InstanceSignal",
            };
            listener.Start();
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"单实例初始化失败（继续运行）: {ex.Message}");
            return true;
        }
    }

    private void ExitApplication()
    {
        if (_exiting) return;
        _exiting = true;

        PersistBrightness();
        _settings.SaveNow();
        CancelWorkingSetTrim();
        _schedule.Dispose();
        _shell.Dispose();
        _monitors.Dispose();
        Log.Write("退出应用");
        Log.Flush();
        Application.Current.Exit();
    }
}
