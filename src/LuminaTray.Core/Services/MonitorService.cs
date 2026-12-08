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

    /// <summary>是否启用 DDC/CI（dxva2）探测；关闭后只依赖 WMI。</summary>
    public bool EnableDdc { get; set; } = true;

    /// <summary>是否允许内置屏通过 WMI 回退。</summary>
    public bool EnableWmi { get; set; } = true;

    /// <summary>DDC/CI 与 WMI 都不可用时，是否用 gamma ramp 做软件调光兜底。</summary>
    public bool EnableGamma { get; set; } = true;

    /// <summary>是否探测对比度/音量等扩展功能。</summary>
    public bool EnableExtended { get; set; } = true;

    /// <summary>合盖/禁用后隐藏不活动的内置屏（没有可用亮度通道的内置屏）。</summary>
    public bool HideInactiveInternal { get; set; } = true;

    /// <summary>暂停所有硬件访问（会话锁定时使用）。</summary>
    public bool Suspended { get; set; }

    /// <summary>暂停期间仍允许读取（用于用户主动刷新）。</summary>
    public bool IncludeSuspendedRead { get; set; }

    /// <summary>按显示器 Id 的用户覆盖项（隐藏、重命名、排序、功能开关、亮度区间）。</summary>
    public Dictionary<string, MonitorOptions> Options { get; set; } = new();

    public MonitorOptions OptionsFor(string monitorId) =>
        Options.TryGetValue(monitorId, out var value) ? value : new MonitorOptions();

    public FeatureWriter Writer => _writer;

    public int MonitorCount
    {
        get { lock (_stateGate) return _entries.Count; }
    }

    /// <summary>面板使用的显示器列表：已应用隐藏、命名、排序与亮度区间覆盖。</summary>
    public IReadOnlyList<MonitorSnapshot> GetSnapshots() => BuildSnapshots(includeHidden: false);

    /// <summary>包含被隐藏显示器的完整列表（设置页需要展示全部）。</summary>
    public IReadOnlyList<MonitorSnapshot> GetAllSnapshots() => BuildSnapshots(includeHidden: true);

    private List<MonitorSnapshot> BuildSnapshots(bool includeHidden)
    {
        lock (_stateGate)
        {
            var list = new List<MonitorSnapshot>(_entries.Count);
            foreach (var e in _entries)
            {
                var option = OptionsFor(e.Id);
                if (!option.Visible && !includeHidden) continue;
                if (HideInactiveInternal && e.IsInternal && !e.SupportsBrightness && !includeHidden) continue;

                var min = option.BrightnessMin is { } customMin ? customMin : e.BrightnessMin;
                var max = option.BrightnessMax is { } customMax ? customMax : e.BrightnessMax;
                if (max <= min) { min = e.BrightnessMin; max = e.BrightnessMax; }

                list.Add(new MonitorSnapshot(
                    e.Id, e.DeviceName,
                    string.IsNullOrWhiteSpace(option.Name) ? e.FriendlyName : option.Name!,
                    e.Number, e.IsPrimary, e.IsInternal, e.X, e.Y, e.Width, e.Height,
                    e.Brightness, min, max, e.SupportsBrightness && option.Brightness,
                    e.Contrast, e.ContrastMin, e.ContrastMax, e.SupportsContrast && option.Contrast,
                    e.Volume, e.VolumeMin, e.VolumeMax, e.SupportsVolume && option.Volume,
                    e.UsesWmi, e.UsesGamma, e.ExtendedProbed,
                    e.InputSource, e.SupportsInput, e.InputSources,
                    e.VcpCodes, e.Error));
            }

            return Sort(list);
        }
    }

    /// <summary>排序：用户自定义顺序优先，其余按 Windows 编号。</summary>
    private List<MonitorSnapshot> Sort(List<MonitorSnapshot> list)
    {
        var order = Options
            .Where(pair => pair.Value.Order < 999)
            .OrderBy(pair => pair.Value.Order)
            .Select(pair => pair.Key)
            .ToList();

        list.Sort((a, b) =>
        {
            var indexA = order.FindIndex(id => string.Equals(id, a.Id, StringComparison.OrdinalIgnoreCase));
            var indexB = order.FindIndex(id => string.Equals(id, b.Id, StringComparison.OrdinalIgnoreCase));
            if (indexA < 0) indexA = int.MaxValue;
            if (indexB < 0) indexB = int.MaxValue;
            return indexA != indexB ? indexA.CompareTo(indexB) : a.Number.CompareTo(b.Number);
        });
        return list;
    }

    /// <summary>包含被隐藏显示器的完整列表（设置页需要展示全部）。</summary>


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

        // 先把当前状态留档：这次枚举可能已经看不到刚断电的显示器，
        // 但它的「支持亮度 + 上次值」必须留着，等它回来时才知道该怎么处理。
        SaveKnownState();

        var entries = Enumerate();

        lock (_ddcGate) DisposeHandlesLocked();

        // 重新枚举会新建 Entry。把留档的状态带过来：
        // 显示器断电重上电、DP 重新协商期间 DDC 会短暂读不到，不能因此判成「不支持」。
        CarryOverState(entries);

        // 先用缓存补齐能力：对比度/音量探测是真实 I²C 往返，启动时不探测，
        // 不补这一步会被当成「不支持」（缓存只写不读的旧漏洞）。
        ApplyCachedCapabilities(entries);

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
    public void RefreshValues(bool includeExtended)    {
        List<Entry> snapshot;
        lock (_stateGate) snapshot = new List<Entry>(_entries);
        foreach (var entry in snapshot) ReadValuesCore(entry, includeExtended, probeGamma: false);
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

    /// <summary>切换显示器输入源（VCP 0x60）。异步执行；切换后显示器通常会短暂黑屏。</summary>
    public void SetInputSource(string monitorId, int value)
    {
        Entry? entry;
        lock (_stateGate) entry = Find(monitorId);
        if (entry is null || !entry.SupportsInput) return;

        _ = Task.Run(() =>
        {
            lock (_ddcGate)
            {
                var monitor = EnsureHandleLocked(entry);
                if (monitor is null) return;
                if (!monitor.SetVcp(PhysicalMonitor.VcpInputSource, (uint)value)) return;
            }

            lock (_stateGate) entry.InputSource = value;
            MonitorsChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>「所有显示器」滑杆：不依赖联动开关，直接对每台显示器各自钳制后写入。</summary>
    public void SetAllBrightness(int value)
    {
        List<Entry> all;
        lock (_stateGate) all = new List<Entry>(_entries);
        foreach (var entry in all) SetFeatureCore(entry, FeatureKind.Brightness, value);
    }

    /// <summary>按百分比设置亮度（定时调整、闲置检测用）。null 表示所有显示器。</summary>
    public void SetBrightnessPercent(string? monitorId, int percent)
    {
        List<Entry> targets;
        lock (_stateGate)
        {
            targets = monitorId is null
                ? new List<Entry>(_entries)
                : _entries.Where(e => string.Equals(e.Id, monitorId, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        foreach (var entry in targets)
        {
            if (!entry.SupportsBrightness) continue;
            var span = Math.Max(1, entry.BrightnessMax - entry.BrightnessMin);
            var raw = entry.BrightnessMin + (int)Math.Round(span * Math.Clamp(percent, 0, 100) / 100.0);
            SetFeatureCore(entry, FeatureKind.Brightness, raw);
        }
    }

    /// <summary>通过 DDC/CI 电源模式（VCP 0xD6）关闭显示器电源。</summary>
    public bool TrySetPowerMode(string monitorId, uint value)
    {
        lock (_ddcGate)
        {
            Entry? entry;
            lock (_stateGate) entry = Find(monitorId);
            if (entry is null) return false;
            var monitor = EnsureHandleLocked(entry);
            if (monitor is null) return false;
            var ok = monitor.SetVcp(PhysicalMonitor.VcpPowerMode, value);
            if (!ok) Log.Write($"{monitorId}: DDC 电源模式写入被拒绝");
            return ok;
        }
    }

    private void SetFeatureCore(Entry entry, FeatureKind kind, int value)
    {
        if (Suspended) return;
        var option = OptionsFor(entry.Id);
        if (kind == FeatureKind.Brightness && !option.Brightness) return;
        if (kind == FeatureKind.Contrast && !option.Contrast) return;
        if (kind == FeatureKind.Volume && !option.Volume) return;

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
        _capabilities.Save(); // 拖滑杆期间只标脏，面板收起时统一落盘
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
            if (entry.UsesGamma)
            {
                ApplyGamma(entry, request.Value);
                return;
            }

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

            // 从未写成功过的显示器失败可能只是显示器正忙，重试一次再判死
            if (!ok && request.Kind == FeatureKind.Brightness && !entry.WriteWorked)
            {
                Thread.Sleep(40);
                ok = monitor.SetBrightness((uint)request.Value);
            }

            if (!ok)
            {
                // 既读不通也写不进：确认硬件通道不可用，改用软件调光并立即应用这次的值
                if (request.Kind == FeatureKind.Brightness && !entry.WriteWorked && EnableGamma)
                {
                    Log.Write($"{entry.FriendlyName}: DDC 读写均失败，切换到软件调光");
                    entry.SupportsBrightness = false;
                    EnableGammaFor(entry);
                    ApplyGamma(entry, request.Value);
                    MonitorsChanged?.Invoke(this, EventArgs.Empty);
                    return;
                }
                RaiseWriteFailed(entry.Id, $"{request.Kind} 写入被显示器拒绝");
            }
            else
            {
                if (entry.Error is not null) entry.Error = null;

                if (request.Kind == FeatureKind.Brightness)
                {
                    entry.EverWorked = true;
                    entry.WriteWorked = true;
                    var caps = _capabilities.Get(entry.Id);
                    caps.Brightness = request.Value;
                    if (entry.WriteOnly && caps.WriteOnly != true)
                    {
                        // 写通了就记住这台屏只能写不能读，重启后不必再猜
                        caps.WriteOnly = true;
                        _capabilities.MarkProbed(entry.Id, caps);
                    }
                    else
                    {
                        _capabilities.MarkDirty();
                    }
                }
            }
        }
    }

    /// <summary>软件调光写入（gamma ramp），并把值持久化以便重启后恢复。</summary>
    private void ApplyGamma(Entry entry, int value)
    {
        if (!GammaBrightness.TrySet(entry.DeviceName, value))
        {
            entry.Error = "软件调光写入失败";
            RaiseWriteFailed(entry.Id, entry.Error);
            return;
        }

        entry.Error = null;
        var caps = _capabilities.Get(entry.Id);
        caps.UsesGamma = true;
        caps.GammaPercent = value;
        caps.Brightness = value;
        // 拖动滑杆会高频写入，这里只标脏，由面板收起/刷新时统一落盘
        _capabilities.MarkDirty();
    }

    private void RaiseWriteFailed(string id, string message)
    {
        Log.Write($"写入失败: {id} {message}");
        WriteFailed?.Invoke(this, $"{id}: {message}");
    }

    private void ReadValuesCore(Entry entry, bool includeExtended, bool probeGamma = true)
    {
        if (Suspended && !IncludeSuspendedRead) return;

        var caps = _capabilities.Get(entry.Id);

        // 已确认只能软件调光的显示器：日常刷新不再反复探测硬件。
        // 完整重枚举（probeGamma=true）仍给一次机会，用户可能换了线或去掉了扩展坞。
        if (!probeGamma && caps.UsesGamma == true && EnableGamma)
        {
            ApplyExistingGamma(entry, caps);
            return;
        }

        lock (_ddcGate)
        {
            var monitor = EnsureHandleLocked(entry);
            entry.HasDdc = monitor is not null;

            if (monitor is not null)
            {
                uint min = 0, current = 0, max = 0;
                var ok = TryReadBrightnessWithRetry(monitor, out min, out current, out max);

                if (!ok)
                {
                    // 显示器断电再上电、DP 链路重新协商后，缓存里的 DDC 句柄会失效，
                    // 表现为「永远读不到」；销毁句柄重建一次再试，否则只能等重新枚举。
                    DisposeHandleLocked(entry);
                    monitor = EnsureHandleLocked(entry);
                    entry.HasDdc = monitor is not null;
                    if (monitor is not null)
                    {
                        ok = TryReadBrightnessWithRetry(monitor, out min, out current, out max);
                    }
                }

                if (ok)
                {
                    entry.SupportsBrightness = true;
                    entry.EverWorked = true;
                    entry.WriteOnly = false;
                    entry.UsesGamma = false;
                    entry.BrightnessMin = (int)min;
                    entry.BrightnessMax = (int)max;
                    entry.Brightness = (int)current;
                    entry.Error = null;

                    if (caps.UsesGamma == true || caps.WriteOnly == true)
                    {
                        caps.UsesGamma = false;
                        caps.WriteOnly = false;
                        _capabilities.MarkProbed(entry.Id, caps);
                        Log.Write($"{entry.FriendlyName}: DDC 亮度已恢复可读");
                    }
                }
                else if (caps.UsesGamma == true && EnableGamma)
                {
                    // 上次已确认这台显示器只能软件调光：本次探测失败就回到 gamma，
                    // 不再当成 write-only（否则滑杆会先走一次注定失败的 DDC 写入）
                    entry.SupportsBrightness = false;
                    entry.Error = null;
                }
                else if (entry.EverWorked && !entry.WriteOnly)
                {
                    // DDC 偶发读失败（显示器正在处理上一条写入等）不要降级能力，保留上次值
                    entry.Error = "读取暂时失败，显示上次的值";
                }
                else
                {
                    // 读不到不等于写不进：部分显示器只实现了 SetVCPFeature，
                    // GetVCPFeature 一直超时。这里不做真实写探测（会改变用户亮度），
                    // 先把滑杆放行，等用户第一次调整时用写入结果确认。
                    entry.SupportsBrightness = true;
                    entry.WriteOnly = true;
                    entry.Error = "亮度读取无响应，调整时以写入结果确认";
                    if (caps.Brightness > 0) entry.Brightness = caps.Brightness;
                    Log.Write($"{entry.FriendlyName}: DDC 亮度读取失败 err={Marshal.GetLastWin32Error()}，进入写入探测模式");
                }

                if (includeExtended && EnableExtended && monitor is not null)
                {
                    ReadExtendedLocked(entry, monitor);
                }
            }
            else
            {
                // 句柄拿不到（扩展坞/转接器吞掉 DDC，或用户禁用了该屏的 DDC）：
                // 先保留上次的值，同时允许末尾的软件调光接管
                entry.SupportsBrightness = false;
                entry.Error = entry.EverWorked ? "读取暂时失败，显示上次的值" : "没有可用的物理显示器句柄";
            }
        }

        // 内置屏优先走 WMI：内置屏通常不透传 DDC/CI
        var preferWmi = entry.IsInternal || !entry.SupportsBrightness;
        if (preferWmi && EnableWmi && WmiBrightness.IsAvailable)
        {
            if (WmiBrightness.TryRead(out var percent))
            {
                entry.UsesWmi = true;
                entry.UsesGamma = false;
                entry.WriteOnly = false;
                entry.SupportsBrightness = true;
                entry.BrightnessMin = 0;
                entry.BrightnessMax = 100;
                entry.Brightness = percent;
                entry.Error = null;
                return;
            }
        }
        else
        {
            entry.UsesWmi = false;
        }

        // 两条硬件通道都不通，退回 gamma 软件调光兜底。
        // 用户主动禁用 DDC/CI 时不接管：那是排查用的开关，不该被悄悄换成软件调光。
        var ddcAllowed = EnableDdc && !OptionsFor(entry.Id).DdcDisabled;
        if (!entry.SupportsBrightness && EnableGamma && ddcAllowed)
        {
            EnableGammaFor(entry, caps);
        }
    }

    /// <summary>把一台显示器切到 gamma 软件调光，并恢复上次的亮度。</summary>
    private void EnableGammaFor(Entry entry, MonitorCapabilities? caps = null)
    {
        caps ??= _capabilities.Get(entry.Id);
        var percent = caps.GammaPercent > 0 ? caps.GammaPercent : 100;

        entry.UsesGamma = true;
        entry.UsesWmi = false;
        entry.WriteOnly = false;
        entry.SupportsBrightness = true;
        entry.BrightnessMin = 0;
        entry.BrightnessMax = 100;
        entry.Brightness = percent;
        // 提示信息由 UI 的「软件调光」标签承担，这里不写 Error，
        // 否则会被启动补读逻辑当成「读取失败」反复重试。
        entry.Error = null;

        if (!GammaBrightness.TrySet(entry.DeviceName, percent))
        {
            entry.Error = "软件调光写入失败";
            Log.Write($"{entry.FriendlyName}: Gamma 调光写入失败");
            return;
        }

        if (caps.UsesGamma != true)
        {
            caps.UsesGamma = true;
            caps.GammaPercent = percent;
            _capabilities.MarkProbed(entry.Id, caps);
        }
        Log.Write($"{entry.FriendlyName}: 启用软件调光（gamma），当前 {percent}%");
    }

    /// <summary>面板刷新时复用已确认的软件调光状态，不触碰硬件。</summary>
    private static void ApplyExistingGamma(Entry entry, MonitorCapabilities caps)
    {
        entry.UsesGamma = true;
        entry.UsesWmi = false;
        entry.SupportsBrightness = true;
        entry.BrightnessMin = 0;
        entry.BrightnessMax = 100;
        entry.Brightness = caps.GammaPercent > 0 ? caps.GammaPercent : 100;
        entry.Error = null;
        GammaBrightness.TrySet(entry.DeviceName, entry.Brightness);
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

    /// <summary>
    /// 把上一轮枚举行的「曾经读成功过」和值带到新行上。
    /// 显示器断电再上电时会被 Windows 重新识别，这期间 DDC 有几十秒读不到；
    /// 如果不继承，新行的 EverWorked 是 false，一次失败就会被判成「不支持」，
    /// 之后每次刷新都从零开始，看起来就是「很久都识别不到」。
    /// </summary>
    /// <summary>
    /// 跨枚举保留的上次成功状态。显示器断电会从系统里消失，中间那次枚举只剩另一台；
    /// 如果只从上一次的 _entries 继承，等它重新出现时等于「从没见过」，
    /// 一次 I2C 超时就被判成不支持，这正是「重新打开显示器后很久识别不到」的原因。
    /// </summary>
    private readonly Dictionary<string, KnownState> _known = new(StringComparer.OrdinalIgnoreCase);

    private readonly record struct KnownState(
        bool SupportsBrightness, int Brightness, int Min, int Max, bool UsesWmi, bool WriteOnly, bool WriteWorked);

    /// <summary>把当前成功的状态留档（含即将消失的显示器）。</summary>
    private void SaveKnownState()
    {
        lock (_stateGate)
        {
            foreach (var entry in _entries)
            {
                if (!entry.EverWorked) continue;
                var state = new KnownState(entry.SupportsBrightness, entry.Brightness,
                    entry.BrightnessMin, entry.BrightnessMax, entry.UsesWmi, entry.WriteOnly, entry.WriteWorked);
                _known[entry.DeviceName] = state;
                _known[entry.Id] = state;
            }
        }
    }

    /// <summary>
    /// 把留档的状态带到新枚举的行上。显示器刚上电时 DDC 要几十秒才响应，
    /// 这期间保留上次的亮度和「支持」结论，只把错误写进 Error，不当成不支持。
    /// </summary>
    private void CarryOverState(List<Entry> entries)
    {
        foreach (var entry in entries)
        {
            KnownState known;
            lock (_stateGate)
            {
                if (!_known.TryGetValue(entry.DeviceName, out known) &&
                    !_known.TryGetValue(entry.Id, out known))
                {
                    continue;
                }
            }

            entry.EverWorked = true;
            entry.SupportsBrightness = known.SupportsBrightness;
            entry.Brightness = known.Brightness;
            entry.BrightnessMin = known.Min;
            entry.BrightnessMax = known.Max;
            entry.UsesWmi = known.UsesWmi;
            entry.WriteOnly = known.WriteOnly;
            entry.WriteWorked = known.WriteWorked;
        }
    }

    /// <summary>
    /// 用能力缓存补齐本次枚举出的条目。缓存的目的是「后续启动跳过探测」，
    /// 但旧实现只写不读，导致启动后对比度/音量一律显示「不支持」。
    /// </summary>
    private void ApplyCachedCapabilities(List<Entry> entries)
    {
        foreach (var entry in entries)
        {
            var caps = _capabilities.Get(entry.Id);

            // 上次已确认「只能写不能读」的显示器，重启后直接按 write-only 处理，
            // 否则第一次写入偶发失败会被误判成硬件不支持。
            if (caps.WriteOnly == true) entry.WriteOnly = true;

            if (caps.SupportsContrast is { } contrast)
            {
                entry.SupportsContrast = contrast;
                entry.ContrastMin = caps.ContrastMin;
                entry.ContrastMax = caps.ContrastMax;
                entry.ExtendedProbed = true;
            }

            if (caps.SupportsVolume is { } volume)
            {
                entry.SupportsVolume = volume;
                entry.VolumeMin = caps.VolumeMin;
                entry.VolumeMax = caps.VolumeMax;
                entry.ExtendedProbed = true;
            }
        }
    }

    private void ReadExtendedLocked(Entry entry, PhysicalMonitor monitor)
    {
        var caps = _capabilities.Get(entry.Id);
        var changed = false;

        // 能力字符串只读一次（DDC 往返较慢）：同时解析 VCP 代码表与输入源可选值
        if ((entry.VcpCodes is null || entry.InputSources is null) && monitor.TryGetCapabilities(out var capabilities))
        {
            entry.VcpCodes ??= ParseVcpCodes(capabilities);
            entry.InputSources ??= ParseInputSources(capabilities);
            Log.Write($"VCP 能力: {entry.FriendlyName} -> {entry.VcpCodes ?? "能力字符串里没有 vcp()"}"
                + $" | 输入源: {entry.InputSources ?? "未报告"}");
        }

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
        else if (caps.SupportsContrast != true)
        {
            // 只有此前从未成功过才降级：DDC 偶发读失败（显示器正忙/休眠）不该把已知能力抹掉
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
        else if (caps.SupportsVolume != true)
        {
            // 同对比度：偶发读失败不降级
            entry.SupportsVolume = false;
        }

        // 输入源：VCP 0x60。读得到就认为可切换（部分显示器读得到但不报可选值）
        if (TryGetVcpWithRetry(monitor, PhysicalMonitor.VcpInputSource, out var iCurrent, out _))
        {
            entry.SupportsInput = true;
            entry.InputSource = (int)iCurrent;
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

    /// <summary>
    /// 从能力字符串里取出 <c>vcp(...)</c> 报告的代码。形如
    /// <c>(prot(monitor)vcp(02 10 12 14(05 08 0B 0C) 60 62 D6)mccs_ver(2.1))</c>，
    /// 返回 <c>"02 10 12 14 60 62 D6"</c>——带子值列表的代码（如 0x14）只保留代码本身。
    /// </summary>
    private static string? ParseVcpCodes(string capabilities)
    {
        const string key = "vcp(";
        var index = capabilities.IndexOf(key, StringComparison.OrdinalIgnoreCase);
        if (index < 0) return null;

        var i = index + key.Length;
        var codes = new List<string>();

        while (i < capabilities.Length)
        {
            while (i < capabilities.Length && char.IsWhiteSpace(capabilities[i])) i++;
            if (i >= capabilities.Length || capabilities[i] == ')') break;

            var start = i;
            while (i < capabilities.Length && Uri.IsHexDigit(capabilities[i])) i++;
            if (i == start)
            {
                i++;
                continue;
            }

            codes.Add(capabilities[start..i].ToUpperInvariant());

            // 代码后面可能跟一组允许值，形如 14(05 08 0B 0C)，整段跳过
            if (i < capabilities.Length && capabilities[i] == '(')
            {
                var depth = 0;
                while (i < capabilities.Length)
                {
                    if (capabilities[i] == '(') depth++;
                    else if (capabilities[i] == ')' && --depth == 0) { i++; break; }
                    i++;
                }
            }
        }

        return codes.Count == 0 ? null : string.Join(" ", codes);
    }

    /// <summary>
    /// 从能力字符串里取 0x60（输入源）报告的可选值，形如 <c>60(0F 11 12)</c>。
    /// 能力字符串里的值写的是十六进制，这里统一转成十进制（空格分隔）方便比较。
    /// </summary>
    private static string? ParseInputSources(string capabilities)
    {
        const string key = "60(";
        var index = capabilities.IndexOf(key, StringComparison.OrdinalIgnoreCase);
        if (index < 0) return null;

        var start = index + key.Length;
        var end = capabilities.IndexOf(')', start);
        if (end <= start) return null;

        var values = new List<string>();
        foreach (var token in capabilities[start..end].Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (int.TryParse(token, System.Globalization.NumberStyles.HexNumber, null, out var value))
                values.Add(value.ToString());
        }

        return values.Count == 0 ? null : string.Join(" ", values);
    }

    private PhysicalMonitor? EnsureHandleLocked(Entry entry)
    {
        if (!EnableDdc || OptionsFor(entry.Id).DdcDisabled) return null;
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

    private void DisposeHandleLocked(Entry entry)
    {
        if (!_handles.Remove(entry.Id, out var monitor)) return;
        try { monitor.Dispose(); } catch { /* 设备可能已被移除 */ }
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

        // 退出前把软件调光还原成原始输出，否则卸载程序后屏幕会一直偏暗
        List<Entry> gamma;
        lock (_stateGate) gamma = _entries.Where(e => e.UsesGamma).ToList();
        foreach (var entry in gamma) GammaBrightness.TrySet(entry.DeviceName, 100);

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
        /// <summary>只能写不能读（只在写探测中确认过），读失败不代表不支持。</summary>
        public bool WriteOnly;
        /// <summary>至少成功写入过一次亮度；没写成功过时才允许判定硬件通道不可用。</summary>
        public bool WriteWorked;
        /// <summary>亮度由 gamma 软件调光接管。</summary>
        public bool UsesGamma;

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
        /// <summary>显示器报告支持的 VCP 代码（空格分隔的十六进制）。null 表示还没读到。</summary>
        public string? VcpCodes;

        public int InputSource;
        public bool SupportsInput;
        /// <summary>可选输入源（空格分隔的十进制值）。</summary>
        public string? InputSources;

        public string? Error;
    }
}
