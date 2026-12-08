using System.Text.Json;

namespace LuminaTray.Core.Services;

public sealed class MonitorCapabilities
{
    public bool SupportsBrightness { get; set; } = true;
    public int BrightnessMin { get; set; }
    public int BrightnessMax { get; set; } = 100;
    public bool? SupportsContrast { get; set; }
    public int ContrastMin { get; set; }
    public int ContrastMax { get; set; } = 100;
    public bool? SupportsVolume { get; set; }
    public int VolumeMin { get; set; }
    public int VolumeMax { get; set; } = 100;
    public bool UsesWmi { get; set; }

    /// <summary>该显示器确认过只能走软件调光（gamma）。null 表示还没判定过。</summary>
    public bool? UsesGamma { get; set; }

    /// <summary>该显示器确认过「只能写不能读」，读失败不代表不支持。</summary>
    public bool? WriteOnly { get; set; }

    /// <summary>软件调光的上次亮度（0-100），重启后据此恢复。</summary>
    public int GammaPercent { get; set; } = 100;

    /// <summary>上次成功写入的亮度，供只写不读（write-only）的显示器恢复显示值。</summary>
    public int Brightness { get; set; } = 100;
}

/// <summary>
/// 显示器能力缓存。DDC/CI 的每次能力探测都是一次真实的 I²C 往返（几十到几百毫秒），
/// 因此把结果按硬件 ID 持久化，后续启动就能跳过探测——这是启动耗时和闪烁的关键优化。
/// </summary>
public sealed class CapabilityStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly object _gate = new();
    private Dictionary<string, MonitorCapabilities> _map = new();
    private bool _dirty;

    public CapabilityStore(string? path = null)
    {
        FilePath = path ?? Path.Combine(Log.DirectoryPath, "capabilities.json");
        Load();
    }

    public string FilePath { get; }

    public MonitorCapabilities Get(string monitorId)
    {
        lock (_gate)
        {
            if (_map.TryGetValue(monitorId, out var caps)) return caps;
            caps = new MonitorCapabilities();
            _map[monitorId] = caps;
            _dirty = true;
            return caps;
        }
    }

    public void MarkProbed(string monitorId, MonitorCapabilities caps)
    {
        lock (_gate)
        {
            _map[monitorId] = caps;
            _dirty = true;
        }
        Save();
    }

    /// <summary>标记为待保存：高频写入时只置脏，等下一次 Save() 落盘，避免拖滑杆时反复写文件。</summary>
    public void MarkDirty()
    {
        lock (_gate) _dirty = true;
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            var loaded = JsonSerializer.Deserialize<Dictionary<string, MonitorCapabilities>>(File.ReadAllText(FilePath), JsonOptions);
            if (loaded is not null) _map = loaded;
        }
        catch (Exception ex)
        {
            Log.Write($"能力缓存读取失败: {ex.Message}");
        }
    }

    public void Save()
    {
        lock (_gate)
        {
            if (!_dirty) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(_map, JsonOptions));
                _dirty = false;
            }
            catch (Exception ex)
            {
                Log.Write($"能力缓存写入失败: {ex.Message}");
            }
        }
    }
}
