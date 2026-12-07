using System.Diagnostics;
using LuminaTray.App.Views;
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
    private const int HotkeyUpId = 1;
    private const int HotkeyDownId = 2;

    private readonly DispatcherQueue _dispatcher;
    private readonly SettingsStore _settings = new();
    private readonly MonitorService _monitors;
    private readonly ShellHost _shell = new();
    private readonly string _lightIcon;
    private readonly string _darkIcon;

    private BrightnessPanel? _panel;
    private SettingsWindow? _settingsWindow;
    private TrayMenuWindow? _trayMenu;
    private CancellationTokenSource? _displayDebounce;
    private Mutex? _instanceMutex;
    private EventWaitHandle? _showPanelEvent;
    private EventWaitHandle? _showSettingsEvent;
    private bool _openSettingsOnStart;
    private int _refreshGate;
    private bool _exiting;

    public AppHost()
    {
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _settings.Load();
        Strings.SetLanguage(_settings.Current.Language);

        _monitors = new MonitorService(new CapabilityStore())
        {
            SyncBrightness = _settings.Current.SyncBrightness,
        };
        _monitors.WriteFailed += (_, message) => Log.Write($"写入失败: {message}");

        var assets = Path.Combine(AppContext.BaseDirectory, "Assets");
        _lightIcon = Path.Combine(assets, "tray-light.ico");
        _darkIcon = Path.Combine(assets, "tray-dark.ico");
    }

    public void Start(string[] commandLine)
    {
        var wantSettings = commandLine.Any(argument =>
            argument.Equals("--settings", StringComparison.OrdinalIgnoreCase));
        _openSettingsOnStart = wantSettings;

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
        _shell.Start(_lightIcon, _darkIcon);
        _shell.TrayLeftClick += () => _dispatcher.TryEnqueue(TogglePanel);
        _shell.TrayRightClick += (x, y) => _dispatcher.TryEnqueue(() => ShowTrayMenu(x, y));
        _shell.HotkeyPressed += OnHotkey;
        _shell.DisplayChanged += OnDisplayChanged;

        ApplyHotkeys();
        UpdateTooltip();

        if (_openSettingsOnStart) _dispatcher.TryEnqueue(OpenSettings);

        _ = Task.Run(InitialRefresh);

        Log.Write($"外壳启动完成 {started.ElapsedMilliseconds}ms");
        Log.Flush();
    }

    // ------------------------------------------------------------ 初始化 / 事件

    private void InitialRefresh()
    {
        var started = Stopwatch.StartNew();
        _monitors.Refresh(probeExtended: false);
        Log.Write($"首次枚举 + 读取亮度 {started.ElapsedMilliseconds}ms");

        if (_settings.Current.RestoreBrightnessOnStartup) RestoreBrightness();

        _dispatcher.TryEnqueue(UpdateTooltip);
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
                _dispatcher.TryEnqueue(UpdateTooltip);
            }
            finally
            {
                Volatile.Write(ref _refreshGate, 0);
            }
        });
    }

    private void OnMonitorsChanged()
    {
        _dispatcher.TryEnqueue(UpdateTooltip);
    }

    private void OnHotkey(int id)
    {
        var step = Math.Max(1, _settings.Current.BrightnessStep);
        switch (id)
        {
            case HotkeyUpId:
                _monitors.AdjustBrightness(step);
                break;
            case HotkeyDownId:
                _monitors.AdjustBrightness(-step);
                break;
        }
        _dispatcher.TryEnqueue(UpdateTooltip);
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
        _trayMenu?.HideMenu();
        if (_panel is null)
        {
            _panel = new BrightnessPanel(_monitors, _settings, OpenSettings, RescanMonitors);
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
    }

    private void ShowTrayMenu(int x, int y)
    {
        if (_trayMenu is null)
        {
            _trayMenu = new TrayMenuWindow(_settings);
            _trayMenu.OpenPanel += ShowPanel;
            _trayMenu.OpenSettings += OpenSettings;
            _trayMenu.Rescan += RescanMonitors;
            _trayMenu.ExitRequested += ExitApplication;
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
        _settingsWindow = new SettingsWindow(_settings, TryBindHotkey, OnAppearanceChanged);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Activate();
    }

    private void RescanMonitors()
    {
        _ = Task.Run(() =>
        {
            _monitors.Refresh(probeExtended: true);
            _dispatcher.TryEnqueue(UpdateTooltip);
        });
    }

    /// <summary>主题/语言变化：销毁并重建弹窗，让新样式立即生效。</summary>
    private void OnAppearanceChanged()
    {
        _dispatcher.TryEnqueue(() =>
        {
            _monitors.SyncBrightness = _settings.Current.SyncBrightness;

            if (_panel is not null)
            {
                _panel.Hidden -= OnPanelHidden;
                _panel.Close();
                _panel = null;
            }
            _trayMenu?.Close();
            _trayMenu = null;

            var previous = _settingsWindow;
            _settingsWindow = null;
            previous?.Close();
            OpenSettings();
        });
    }

    // ------------------------------------------------------------ 快捷键

    private IReadOnlyList<int> ApplyHotkeys()
    {
        var current = _settings.Current;
        var bindings = new List<(int, uint, uint)>(2);
        if (current.BrightnessUp.IsValid) bindings.Add((HotkeyUpId, current.BrightnessUp.Modifiers, current.BrightnessUp.Key));
        if (current.BrightnessDown.IsValid) bindings.Add((HotkeyDownId, current.BrightnessDown.Modifiers, current.BrightnessDown.Key));
        return _shell.ApplyHotkeys(bindings);
    }

    private bool TryBindHotkey(int slot, HotkeyBinding binding)
    {
        var previous = (slot == HotkeyUpId ? _settings.Current.BrightnessUp : _settings.Current.BrightnessDown).Clone();

        _settings.Update(s =>
        {
            if (slot == HotkeyUpId) s.BrightnessUp = binding.Clone();
            else s.BrightnessDown = binding.Clone();
        });

        var failed = ApplyHotkeys();
        if (!failed.Contains(slot)) return true;

        _settings.Update(s =>
        {
            if (slot == HotkeyUpId) s.BrightnessUp = previous;
            else s.BrightnessDown = previous;
        });
        ApplyHotkeys();
        return false;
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
        _shell.Dispose();
        _monitors.Dispose();
        Log.Write("退出应用");
        Log.Flush();
        Application.Current.Exit();
    }
}
