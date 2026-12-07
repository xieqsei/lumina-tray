using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using LuminaTray.Core.Services;
using Microsoft.Win32;

namespace LuminaTray.App.Services;

/// <summary>
/// 托盘图标 + 全局热键 + 系统事件宿主。
///
/// 所有 Win32 窗口/消息都跑在一条独立的专用线程上（阻塞在 GetMessage），
/// 不占用 WinUI 的 UI 线程，也没有任何轮询定时器：
/// 显示器插拔/分辨率变化由 WM_DISPLAYCHANGE 广播驱动，睡眠唤醒由 WM_POWERBROADCAST 驱动。
/// </summary>
internal sealed class ShellHost : IDisposable
{
    private const string ClassName = "LuminaTray.ShellWindow";

    private readonly ManualResetEventSlim _ready = new(false);
    private readonly ConcurrentQueue<Action> _commands = new();
    private readonly Dictionary<int, (uint Modifiers, uint Key)> _hotkeys = new();
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _hwnd;
    private NativeShell.WndProcDelegate? _wndProc;
    private uint _taskbarCreatedMessage;
    private IntPtr _iconLight;
    private IntPtr _iconDark;
    private IntPtr _iconCurrent;
    private string _tooltip = "Lumina Tray";
    private bool _iconAdded;
    private volatile bool _disposed;

    public event Action? TrayLeftClick;
    public event Action<int, int>? TrayRightClick;
    /// <summary>在托盘图标上滚动滚轮（正数向上）。</summary>
    public event Action<int>? TrayScrolled;
    /// <summary>会话锁定状态变化。</summary>
    public event Action<bool>? SessionLockChanged;
    public event Action<int>? HotkeyPressed;
    public event Action? DisplayChanged;
    public event Action? SystemThemeChanged;

    public void Start(string lightIconPath, string darkIconPath)
    {
        _iconLight = LoadIcon(lightIconPath);
        _iconDark = LoadIcon(darkIconPath);
        _iconCurrent = IsSystemLightTheme() ? _iconDark : _iconLight;

        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "LuminaTray.Shell",
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();

        if (!_ready.Wait(TimeSpan.FromSeconds(5)))
        {
            Log.Write("托盘消息窗口启动超时");
        }
    }

    public void SetTooltip(string text) =>
        Post(() =>
        {
            _tooltip = text;
            ModifyIcon();
        });

    /// <summary>切换托盘图标（相对当前已加载的图标重新指定文件）。</summary>
    public void SwitchIcons(string lightIconPath, string darkIconPath)
    {
        Post(() =>
        {
            var light = LoadIcon(lightIconPath);
            var dark = LoadIcon(darkIconPath);
            if (light == IntPtr.Zero || dark == IntPtr.Zero) return;

            var oldLight = _iconLight;
            var oldDark = _iconDark;
            _iconLight = light;
            _iconDark = dark;
            _iconCurrent = IsSystemLightTheme() ? _iconDark : _iconLight;
            ModifyIcon();

            if (oldLight != IntPtr.Zero) NativeShell.DestroyIcon(oldLight);
            if (oldDark != IntPtr.Zero) NativeShell.DestroyIcon(oldDark);
        });
    }

    public void RefreshIconForTheme() =>
        Post(() =>
        {
            _iconCurrent = IsSystemLightTheme() ? _iconDark : _iconLight;
            ModifyIcon();
        });

    /// <summary>注册一组全局热键，返回注册失败的 ID 列表（通常是被其它程序占用）。</summary>
    public IReadOnlyList<int> ApplyHotkeys(IReadOnlyList<(int Id, uint Modifiers, uint Key)> bindings)
    {
        return Invoke(() =>
        {
            var failed = new List<int>();
            foreach (var id in _hotkeys.Keys.ToList())
            {
                NativeShell.UnregisterHotKey(_hwnd, id);
            }
            _hotkeys.Clear();

            foreach (var (id, modifiers, key) in bindings)
            {
                if (key == 0) continue;
                if (NativeShell.RegisterHotKey(_hwnd, id, modifiers, key)) _hotkeys[id] = (modifiers, key);
                else failed.Add(id);
            }

            Log.Write($"注册热键 {_hotkeys.Count} 个，失败 {failed.Count} 个");
            return (IReadOnlyList<int>)failed;
        });
    }

    public void Post(Action action)
    {
        if (_disposed) return;
        _commands.Enqueue(action);
        if (_hwnd != IntPtr.Zero) NativeShell.PostMessage(_hwnd, NativeShell.WmAppCommands, IntPtr.Zero, IntPtr.Zero);
    }

    private T Invoke<T>(Func<T> func)
    {
        if (NativeShell.GetCurrentThreadId() == _threadId) return func();

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            try { tcs.TrySetResult(func()); }
            catch (Exception ex) { tcs.TrySetException(ex); }
        });
        return tcs.Task.Wait(TimeSpan.FromSeconds(3)) ? tcs.Task.Result : default!;
    }

    private void DrainCommands()
    {
        while (_commands.TryDequeue(out var action))
        {
            try { action(); }
            catch (Exception ex) { Log.Write($"消息线程命令失败: {ex.Message}"); }
        }
    }

    private void Run()
    {
        _threadId = NativeShell.GetCurrentThreadId();
        _wndProc = WndProc;
        _taskbarCreatedMessage = NativeShell.RegisterWindowMessage("TaskbarCreated");

        var instance = NativeShell.GetModuleHandle(null);
        var windowClass = new NativeShell.WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<NativeShell.WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = instance,
            lpszClassName = ClassName,
        };
        NativeShell.RegisterClassEx(ref windowClass);

        // 隐藏的顶层窗口：既接收 Shell_NotifyIcon 回调，也接收 WM_DISPLAYCHANGE 广播
        _hwnd = NativeShell.CreateWindowEx(
            0x00000080 /* WS_EX_TOOLWINDOW */, ClassName, "LuminaTray", 0,
            0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);

        if (_hwnd == IntPtr.Zero)
        {
            Log.Write("创建托盘消息窗口失败");
            _ready.Set();
            return;
        }

        NativeShell.WTSRegisterSessionNotification(_hwnd, NativeShell.NotifyForThisSession);
        AddIcon();
        _ready.Set();

        while (NativeShell.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            NativeShell.TranslateMessage(ref msg);
            NativeShell.DispatchMessage(ref msg);
        }

        Log.Write("托盘消息线程退出");
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            switch (msg)
            {
                case NativeShell.WmAppTrayCallback:
                {
                    var mouseMessage = (uint)(lParam.ToInt64() & 0xFFFF);
                    if (mouseMessage == NativeShell.WmLButtonUp) TrayLeftClick?.Invoke();
                    else if (mouseMessage == NativeShell.WmRButtonUp)
                    {
                        NativeShell.GetCursorPos(out var point);
                        TrayRightClick?.Invoke(point.X, point.Y);
                    }
                    else if (mouseMessage == NativeShell.WmMouseWheel)
                    {
                        // wParam 高 16 位是有符号的滚轮增量
                        var delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
                        TrayScrolled?.Invoke(delta);
                    }
                    return IntPtr.Zero;
                }
                case NativeShell.WmHotkey:
                    HotkeyPressed?.Invoke(wParam.ToInt32());
                    return IntPtr.Zero;
                case NativeShell.WmAppCommands:
                    DrainCommands();
                    return IntPtr.Zero;
                case NativeShell.WmDisplayChange:
                    DisplayChanged?.Invoke();
                    return IntPtr.Zero;
                case NativeShell.WmWtsSessionChange:
                {
                    var code = wParam.ToInt32();
                    if (code == NativeShell.WtsSessionLock) SessionLockChanged?.Invoke(true);
                    else if (code == NativeShell.WtsSessionUnlock) SessionLockChanged?.Invoke(false);
                    return IntPtr.Zero;
                }
                case NativeShell.WmPowerBroadcast:
                    if (wParam.ToInt64() == NativeShell.PbtApmResumeAutomatic) DisplayChanged?.Invoke();
                    return IntPtr.Zero;
                case NativeShell.WmSettingChange:
                    if (lParam != IntPtr.Zero &&
                        string.Equals(Marshal.PtrToStringUni(lParam), "ImmersiveColorSet", StringComparison.OrdinalIgnoreCase))
                    {
                        RefreshIconThemeOnThread();
                        SystemThemeChanged?.Invoke();
                    }
                    return IntPtr.Zero;
                case NativeShell.WmDestroy:
                    NativeShell.PostQuitMessage(0);
                    return IntPtr.Zero;
            }

            if (msg == _taskbarCreatedMessage && _taskbarCreatedMessage != 0)
            {
                // 资源管理器重启后需要重新挂上托盘图标
                _iconAdded = false;
                AddIcon();
                return IntPtr.Zero;
            }
        }
        catch (Exception ex)
        {
            Log.Write($"WndProc 异常: {ex.Message}");
        }

        return NativeShell.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private void RefreshIconThemeOnThread()
    {
        _iconCurrent = IsSystemLightTheme() ? _iconDark : _iconLight;
        ModifyIcon();
    }

    private void AddIcon()
    {
        if (_hwnd == IntPtr.Zero) return;
        var data = CreateIconData(NativeShell.NifMessage | NativeShell.NifIcon | NativeShell.NifTip);
        _iconAdded = NativeShell.Shell_NotifyIcon(NativeShell.NimAdd, ref data);
        if (!_iconAdded)
        {
            data.uFlags = NativeShell.NifIcon | NativeShell.NifTip;
            _iconAdded = NativeShell.Shell_NotifyIcon(NativeShell.NimAdd, ref data);
        }
        if (!_iconAdded) Log.Write("添加托盘图标失败");
    }

    private void ModifyIcon()
    {
        if (_hwnd == IntPtr.Zero) return;
        if (!_iconAdded)
        {
            AddIcon();
            return;
        }
        var data = CreateIconData(NativeShell.NifMessage | NativeShell.NifIcon | NativeShell.NifTip);
        NativeShell.Shell_NotifyIcon(NativeShell.NimModify, ref data);
    }

    private NativeShell.NOTIFYICONDATA CreateIconData(uint flags) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NativeShell.NOTIFYICONDATA>(),
        hWnd = _hwnd,
        uID = 1,
        uFlags = flags,
        uCallbackMessage = NativeShell.WmAppTrayCallback,
        hIcon = _iconCurrent,
        szTip = _tooltip,
        szInfo = string.Empty,
        szInfoTitle = string.Empty,
    };

    private static IntPtr LoadIcon(string path)
    {
        if (!File.Exists(path))
        {
            Log.Write($"图标文件不存在: {path}");
            return IntPtr.Zero;
        }
        var handle = NativeShell.LoadImage(IntPtr.Zero, path, NativeShell.ImageIcon, 0, 0,
            NativeShell.LrLoadFromFile | NativeShell.LrDefaultSize);
        if (handle == IntPtr.Zero) Log.Write($"图标加载失败: {path}");
        return handle;
    }

    private static bool IsSystemLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is int value && value == 1;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            Post(() =>
            {
                var data = CreateIconData(NativeShell.NifMessage | NativeShell.NifIcon | NativeShell.NifTip);
                NativeShell.Shell_NotifyIcon(NativeShell.NimDelete, ref data);
                foreach (var id in _hotkeys.Keys) NativeShell.UnregisterHotKey(_hwnd, id);
                NativeShell.DestroyWindow(_hwnd);
            });
            _thread?.Join(1500);
        }
        catch (Exception ex)
        {
            Log.Write($"托盘清理失败: {ex.Message}");
        }

        if (_iconLight != IntPtr.Zero) NativeShell.DestroyIcon(_iconLight);
        if (_iconDark != IntPtr.Zero) NativeShell.DestroyIcon(_iconDark);
    }
}
