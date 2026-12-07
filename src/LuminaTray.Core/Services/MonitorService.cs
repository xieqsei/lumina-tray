using System.Runtime.InteropServices;
using LuminaTray.Core.Interop;
using LuminaTray.Core.Models;

namespace LuminaTray.Core.Services;

/// <summary>
/// 显示器发现与亮度/对比度/音量读写。
///
/// 设计要点（后台占用优化的核心）：
/// 1. 枚举只做一次廉价的 EnumDisplayMonitors，DDC 句柄按需懒打开；
/// 2. 面板隐藏后可以释放全部 DDC 句柄，后台待机不持有任何硬件资源；
/// 3. 能力探测结果持久化，第二次启动不再逐台探测；
/// 4. 显示器插拔/分辨率变化由 App 层的 WM_DISPLAYCHANGE 消息驱动，这里没有任何轮询。
/// </summary>
public sealed class MonitorService : IDisposable
{
    private static readonly string[] InternalPanelPrefixes =
    {
        "AUO", "BOE", "CMN", "CSO", "EDO", "HSD", "INL", "IVO", "LGD", "MDO", "NCP", "SDC", "SHP", "TMX",
    };

    private readonly object _stateGate = new();
    private readonly object _ddcGate = new();
    private readonly Dictionary<string, PhysicalMonitor> _handles = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Entry> _entries = new();
    private readonly CapabilityStore _capabilities;
    private readonly FeatureWriter _writer;

    public MonitorService(CapabilityStore? capabilities = null, int debounceMs = 40)
    {
        _capabilities = capabilities ?? new CapabilityStore();
        _writer = new FeatureWriter(ApplyFeature, debounceMs);
    }

    public event EventHandler? MonitorsChanged;
    public event EventHandler<string>? WriteFailed;

    /// <summary>联动：调整任意一台显示器的亮度时，其余显示器跟随同一绝对值。</summary>
    public bool SyncBrightness { get; set; }

    public FeatureWriter Writer => _writer;

    public int MonitorCount
    {
        get { lock (_stateGate) return _entries.Count; }
    }

    public IReadOnlyList<MonitorSnapshot> GetSnapshots()
    {
        lock (_stateGate)
        {
            var list = new List<MonitorSnapshot>(_entries.Count);
            foreach (var e in _entries)
            {
                list.Add(new MonitorSnapshot(
                    e.Id, e.DeviceName, e.FriendlyName, e.Number, e.IsPrimary, e.IsInternal, e.X, e.Y, e.Width, e.Height,
                    e.Brightness, e.BrightnessMin, e.BrightnessMax, e.SupportsBrightness,
                    e.Contrast, e.ContrastMin, e.ContrastMax, e.SupportsContrast,
                    e.Volume, e.VolumeMin, e.VolumeMax, e.SupportsVolume,
                    e.UsesWmi, e.ExtendedProbed, e.Error));
            }
            return list;
        }
    }

    public FeatureRange GetRange(string monitorId, FeatureKind kind)
    {
        lock (_stateGate)
        {
            var e = Find(monitorId);
            if (e is null) return new FeatureRange(0, 100);
            return kind switch
            {
                FeatureKind.Brightness => new FeatureRange(e.BrightnessMin, e.BrightnessMax),
                FeatureKind.Contrast => new FeatureRange(e.ContrastMin, e.ContrastMax),
                _ => new FeatureRange(e.VolumeMin, e.VolumeMax),
            };
        }
    }

    /// <summary>完整重新枚举显示器（由显示器变化事件或用户点击刷新触发）。</summary>
    /// <param name="probeExtended">是否探测对比度/音量能力。启动时传 false，打开面板时传 true。</param>
    public void Refresh(bool probeExtended = false)
    {
        var started = Environment.TickCount64;
        var entries = Enumerate();

        lock (_ddcGate) DisposeHandlesLocked();

        foreach (var entry in entries) ReadValuesCore(entry, probeExtended);

        lock (_stateGate)
        {
            _entries.Clear();
            _entries.AddRange(entries);
        }

        _capabilities.Save();
        Log.Write($"枚举显示器 {entries.Count} 台，耗时 {Environment.TickCount64 - started}ms");
        MonitorsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>只重新读取当前值，不重新枚举（面板每次打开时调用）。</summary>
    public void RefreshValues(bool includeExtended)
    {
        List<Entry> snapshot;
        lock (_stateGate) snapshot = new List<Entry>(_entries);
        foreach (var entry in snapshot) ReadValuesCore(entry, includeExtended);
        MonitorsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetFeature(string monitorId, FeatureKind kind, int value)
    {
        List<Entry> cascade = new();
        lock (_stateGate)
        {
            var target = Find(monitorId);
            if (target is null) return;
            if (kind == FeatureKind.Brightness && SyncBrightness) cascade.AddRange(_entries);
            else cascade.Add(target);
        }

        foreach (var entry in cascade) SetFeatureCore(entry, kind, value);
    }

    /// <summary>「全部显示器」滑杆：不依赖联动开关，直接对每台显示器各自钳制后写入。</summary>
    public void SetAllBrightness(int value)
    {
        List<Entry> all;
        lock (_stateGate) all = new List<Entry>(_entries);
        foreach (var entry in all) SetFeatureCore(entry, FeatureKind.Brightness, value);
    }

    private void SetFeatureCore(Entry entry, FeatureKind kind, int value)
    {
        var (min, max, supported) = kind switch
        {
            FeatureKind.Brightness => (entry.BrightnessMin, entry.BrightnessMax, entry.SupportsBrightness),
            FeatureKind.Contrast => (entry.ContrastMin, entry.ContrastMax, entry.SupportsContrast),
            _ => (entry.VolumeMin, entry.VolumeMax, entry.SupportsVolume),
        };
        if (!supported) return;

        var clamped = Math.Clamp(value, min, max);
        lock (_stateGate)
        {
            switch (kind)
            {
                case FeatureKind.Brightness: entry.Brightness = clamped; break;
                case FeatureKind.Contrast: entry.Contrast = clamped; break;
                default: entry.Volume = clamped; break;
            }
        }
        _writer.Enqueue(entry.Id, kind, clamped);
    }

    /// <summary>全局快捷键用：所有支持亮度的显示器同幅调整。</summary>
    public void AdjustBrightness(int delta)
    {
        List<(string Id, int Target)> work = new();
        lock (_stateGate)
        {
            foreach (var e in _entries)
            {
                if (!e.SupportsBrightness) continue;
                work.Add((e.Id, Math.Clamp(e.Brightness + delta, e.BrightnessMin, e.BrightnessMax)));
            }
        }
        foreach (var (id, target) in work) SetFeature(id, FeatureKind.Brightness, target);
    }

    /// <summary>面板隐藏后调用：把 DDC 句柄还给系统，后台待机时不再占用。</summary>
    public void ReleaseIdleHandles()
    {
        if (_writer.HasPending) return; // 还有未落盘的写入，等写完再释放
        lock (_ddcGate) DisposeHandlesLocked();
        Log.Write("已释放 DDC 句柄（空闲状态）");
    }

    private Entry? Find(string monitorId) =>
        _entries.FirstOrDefault(e => string.Equals(e.Id, monitorId, StringComparison.OrdinalIgnoreCase));

    // ---------------------------------------------------------------- DDC 读写

    private void ApplyFeature(FeatureRequest request)
    {
        Entry? entry;
        lock (_stateGate) entry = Find(request.MonitorId);
        if (entry is null) return;

        lock (_ddcGate)
        {
            if (entry.UsesWmi)
            {
                if (!WmiBrightness.TryWrite(request.Value))
                {
                    entry.Error = "WMI 写入失败";
                    RaiseWriteFailed(entry.Id, entry.Error);
                }
                return;
            }

            var monitor = EnsureHandleLocked(entry);
            if (monitor is null)
            {
                entry.Error = "无法打开 DDC 句柄";
                RaiseWriteFailed(entry.Id, entry.Error);
                return;
            }

            var ok = request.Kind switch
            {
                FeatureKind.Brightness => monitor.SetBrightness((uint)request.Value),
                FeatureKind.Contrast => monitor.SetContrast((uint)request.Value),
                _ => monitor.SetVcp(PhysicalMonitor.VcpVolume, (uint)request.Value),
            };

            if (!ok)
            {
                RaiseWriteFailed(entry.Id, $"{request.Kind} 写入被显示器拒绝");
            }
            else if (entry.Error is not null)
            {
                entry.Error = null;
            }
        }
    }

    private void RaiseWriteFailed(string id, string message)
    {
        Log.Write($"写入失败: {id} {message}");
        WriteFailed?.Invoke(this, $"{id}: {message}");
    }

    private void ReadValuesCore(Entry entry, bool includeExtended)
    {
        lock (_ddcGate)
        {
            var monitor = EnsureHandleLocked(entry);
            entry.HasDdc = monitor is not null;

            if (monitor is not null)
            {
                if (TryReadBrightnessWithRetry(monitor, out var min, out var current, out var max))
                {
                    entry.SupportsBrightness = true;
                    entry.EverWorked = true;
                    entry.BrightnessMin = (int)min;
                    entry.BrightnessMax = (int)max;
                    entry.Brightness = (int)current;
                    entry.Error = null;
                }
                else if (entry.EverWorked)
                {
                    // DDC 偶发读失败（显示器正在处理上一条写入等）不要降级能力，保留上次值
                    entry.Error = "读取暂时失败，显示上次的值";
                }
                else
                {
                    entry.SupportsBrightness = false;
                    entry.Error ??= "DDC 亮度不可用";
                }

                if (includeExtended) ReadExtendedLocked(entry, monitor);
            }
            else
            {
                entry.SupportsBrightness = false;
                entry.Error ??= "没有可用的物理显示器句柄";
            }
        }

        // 内置屏优先走 WMI：内置屏通常不透传 DDC/CI
        var preferWmi = entry.IsInternal || (!entry.SupportsBrightness && !entry.EverWorked);
        if (preferWmi && WmiBrightness.IsAvailable)
        {
            if (WmiBrightness.TryRead(out var percent))
            {
                entry.UsesWmi = true;
                entry.SupportsBrightness = true;
                entry.BrightnessMin = 0;
                entry.BrightnessMax = 100;
                entry.Brightness = percent;
                entry.Error = null;
            }
        }
        else
        {
            entry.UsesWmi = false;
        }
    }

    /// <summary>DDC 读取偶发失败很常见（写入进行中、显示器休眠），重试一次再判定失败。</summary>
    private static bool TryReadBrightnessWithRetry(PhysicalMonitor monitor, out uint minimum, out uint current, out uint maximum)
    {
        if (monitor.TryGetBrightness(out minimum, out current, out maximum)) return true;
        Thread.Sleep(40);
        return monitor.TryGetBrightness(out minimum, out current, out maximum);
    }

    private static bool TryGetVcpWithRetry(PhysicalMonitor monitor, byte code, out uint current, out uint maximum)
    {
        if (monitor.TryGetVcp(code, out current, out maximum)) return true;
        Thread.Sleep(30);
        return monitor.TryGetVcp(code, out current, out maximum);
    }

    private void ReadExtendedLocked(Entry entry, PhysicalMonitor monitor)
    {
        var caps = _capabilities.Get(entry.Id);
        var changed = false;

        // 对比度：先试高层 API，再退到 VCP 0x12
        var contrastOk = monitor.TryGetContrast(out var cMin, out var cCurrent, out var cMax);
        if (!contrastOk && TryGetVcpWithRetry(monitor, PhysicalMonitor.VcpContrast, out cCurrent, out cMax))
        {
            cMin = 0;
            contrastOk = cMax > 0;
        }

        if (contrastOk && cMax > cMin)
        {
            entry.SupportsContrast = true;
            entry.ContrastMin = (int)cMin;
            entry.ContrastMax = (int)cMax;
            entry.Contrast = (int)cCurrent;
        }
        else
        {
            entry.SupportsContrast = false;
        }

        if (caps.SupportsContrast != entry.SupportsContrast)
        {
            caps.SupportsContrast = entry.SupportsContrast;
            changed = true;
        }
        caps.ContrastMin = entry.ContrastMin;
        caps.ContrastMax = entry.ContrastMax;

        // 音量：VCP 0x62
        if (TryGetVcpWithRetry(monitor, PhysicalMonitor.VcpVolume, out var vCurrent, out var vMax) && vMax > 0)
        {
            entry.SupportsVolume = true;
            entry.VolumeMin = 0;
            entry.VolumeMax = (int)vMax;
            entry.Volume = (int)vCurrent;
        }
        else
        {
            entry.SupportsVolume = false;
        }

        if (caps.SupportsVolume != entry.SupportsVolume)
        {
            caps.SupportsVolume = entry.SupportsVolume;
            changed = true;
        }
        caps.VolumeMin = entry.VolumeMin;
        caps.VolumeMax = entry.VolumeMax;

        entry.ExtendedProbed = true;
        if (changed) _capabilities.MarkProbed(entry.Id, caps);
    }

    private PhysicalMonitor? EnsureHandleLocked(Entry entry)
    {
        if (_handles.TryGetValue(entry.Id, out var existing)) return existing;
        if (entry.HMonitor == IntPtr.Zero) return null;

        uint count = 0;
        if (!Native.GetNumberOfPhysicalMonitorsFromHMONITOR(entry.HMonitor, ref count) || count == 0) return null;

        var array = new PHYSICAL_MONITOR[count];
        if (!Native.GetPhysicalMonitorsFromHMONITOR(entry.HMonitor, count, array)) return null;

        // 一个逻辑显示器一般只对应一个物理面板；多余的句柄立刻销毁，避免泄漏
        for (var i = 1u; i < count; i++) Native.DestroyPhysicalMonitor(array[i].hPhysicalMonitor);

        var description = array[0].szPhysicalMonitorDescription ?? string.Empty;
        if (string.IsNullOrWhiteSpace(entry.FriendlyName) && !string.IsNullOrWhiteSpace(description))
        {
            entry.FriendlyName = description;
        }

        var monitor = new PhysicalMonitor(array[0].hPhysicalMonitor, description);
        _handles[entry.Id] = monitor;
        return monitor;
    }

    private void DisposeHandlesLocked()
    {
        foreach (var monitor in _handles.Values)
        {
            try { monitor.Dispose(); } catch { /* 设备可能已被移除 */ }
        }
        _handles.Clear();
    }

    // ---------------------------------------------------------------- 枚举

    private static List<Entry> Enumerate()
    {
        var found = new List<(IntPtr Handle, MONITORINFOEX Info)>();

        Native.MonitorEnumProc callback = (hMonitor, _, _, _) =>
        {
            var info = new MONITORINFOEX
            {
                cbSize = Marshal.SizeOf<MONITORINFOEX>(),
                szDevice = string.Empty,
            };
            if (Native.GetMonitorInfo(hMonitor, ref info))
            {
                found.Add((hMonitor, info));
            }
            return true;
        };

        Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        GC.KeepAlive(callback);

        var entries = new List<Entry>(found.Count);
        var duplicateCounter = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var (handle, info) in found)
        {
            var (hardwareId, friendlyName) = ResolveDevice(info.szDevice);
            var isInternal = hardwareId.Length >= 3 &&
                             InternalPanelPrefixes.Any(p => hardwareId.StartsWith(p, StringComparison.OrdinalIgnoreCase));

            var id = hardwareId.Length > 0 ? hardwareId : info.szDevice;
            if (hardwareId.Length > 0)
            {
                // 同型号双屏时硬件 ID 相同，加序号区分，保证设置/缓存键唯一
                duplicateCounter.TryGetValue(id, out var seen);
                duplicateCounter[id] = seen + 1;
                if (seen > 0) id = $"{id}#{seen + 1}";
            }

            entries.Add(new Entry
            {
                Id = id,
                DeviceName = info.szDevice,
                FriendlyName = string.IsNullOrWhiteSpace(friendlyName) ? info.szDevice : friendlyName,
                Number = ParseDisplayNumber(info.szDevice),
                IsPrimary = (info.dwFlags & Native.MONITORINFOF_PRIMARY) != 0,
                IsInternal = isInternal,
                X = info.rcMonitor.Left,
                Y = info.rcMonitor.Top,
                Width = info.rcMonitor.Right - info.rcMonitor.Left,
                Height = info.rcMonitor.Bottom - info.rcMonitor.Top,
                HMonitor = handle,
            });
        }

        entries.Sort((a, b) => a.Number.CompareTo(b.Number));
        return entries;
    }

    private static int ParseDisplayNumber(string deviceName)
    {
        var digits = new string(deviceName.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out var number) ? number : 0;
    }

    /// <summary>从 \\.\DISPLAY1 解析出显示器硬件 ID（如 DELA1C4）与友好名称。</summary>
    private static (string HardwareId, string FriendlyName) ResolveDevice(string deviceName)
    {
        var adapterName = string.Empty;
        for (uint i = 0; i < 32; i++)
        {
            var probe = new DISPLAY_DEVICE
            {
                cb = Marshal.SizeOf<DISPLAY_DEVICE>(),
                DeviceName = string.Empty,
                DeviceString = string.Empty,
                DeviceID = string.Empty,
                DeviceKey = string.Empty,
            };
            if (!Native.EnumDisplayDevices(null, i, ref probe, 0)) break;
            if (string.Equals(probe.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase))
            {
                adapterName = probe.DeviceName;
                break;
            }
        }

        if (adapterName.Length == 0) return (string.Empty, string.Empty);

        var monitor = new DISPLAY_DEVICE
        {
            cb = Marshal.SizeOf<DISPLAY_DEVICE>(),
            DeviceName = string.Empty,
            DeviceString = string.Empty,
            DeviceID = string.Empty,
            DeviceKey = string.Empty,
        };
        // flags=0 得到 "MONITOR\DELA1C4\{guid}\0002" 形式，符合 Twinkle Tray 的 monitor-rules 约定
        var resolved = Native.EnumDisplayDevices(adapterName, 0, ref monitor, 0);
        if (!resolved && !Native.EnumDisplayDevices(adapterName, 0, ref monitor, Native.EDD_GET_DEVICE_INTERFACE_NAME))
        {
            return (string.Empty, string.Empty);
        }

        return (ParseHardwareId(monitor.DeviceID), monitor.DeviceString ?? string.Empty);
    }

    /// <summary>兼容 "MONITOR\DELA1C4\{guid}" 与 "\\?\DISPLAY#DELA1C4#5&amp;...#{guid}" 两种格式。</summary>
    private static string ParseHardwareId(string deviceId)
    {
        if (string.IsNullOrEmpty(deviceId)) return string.Empty;

        var parts = deviceId.Split('\\');
        if (parts.Length >= 2 && parts[0].Equals("MONITOR", StringComparison.OrdinalIgnoreCase)) return parts[1];

        var hashIndex = deviceId.IndexOf("DISPLAY#", StringComparison.OrdinalIgnoreCase);
        if (hashIndex >= 0)
        {
            var rest = deviceId[(hashIndex + 8)..];
            var end = rest.IndexOf('#');
            if (end > 0) return rest[..end];
        }

        return string.Empty;
    }

    public void Dispose()
    {
        _writer.Dispose();
        lock (_ddcGate) DisposeHandlesLocked();
        _capabilities.Save();
    }

    private sealed class Entry
    {
        public string Id = string.Empty;
        public string DeviceName = string.Empty;
        public string FriendlyName = string.Empty;
        public int Number;
        public bool IsPrimary;
        public bool IsInternal;
        public int X, Y, Width, Height;
        public IntPtr HMonitor;
        public bool HasDdc;
        public bool UsesWmi;
        public bool EverWorked;

        public int Brightness;
        public int BrightnessMin;
        public int BrightnessMax = 100;
        public bool SupportsBrightness = true;

        public int Contrast;
        public int ContrastMin;
        public int ContrastMax = 100;
        public bool SupportsContrast;

        public int Volume;
        public int VolumeMin;
        public int VolumeMax = 100;
        public bool SupportsVolume;

        public bool ExtendedProbed;
        public string? Error;
    }
}
