using System.Text.Json;
using System.Text.Json.Serialization;

namespace LuminaTray.Core.Services;

/// <summary>
/// 设置读写：%APPDATA%\LuminaTray\settings.json。
/// 写入采用「临时文件 + 原子替换」，并做了 1.5s 防抖，避免拖动滑块时反复刷盘。
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // 允许手工编辑或旧版本写入的字段名大小写不一致
        PropertyNameCaseInsensitive = true,
    };

    private readonly object _gate = new();
    private CancellationTokenSource? _debounce;
    private Settings _current = new();

    public SettingsStore(string? path = null)
    {
        FilePath = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LuminaTray", "settings.json");
    }

    public string FilePath { get; }

    public Settings Current
    {
        get { lock (_gate) return _current; }
    }

    public void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            var json = File.ReadAllText(FilePath);
            var loaded = JsonSerializer.Deserialize<Settings>(json, JsonOptions);
            if (loaded is null) return;
            loaded.SavedBrightness ??= new Dictionary<string, int>();
            loaded.Monitors ??= new Dictionary<string, MonitorOptions>();
            loaded.MonitorOrder ??= new List<string>();
            loaded.AdjustmentTimes ??= new List<AdjustmentTime>();
            foreach (var time in loaded.AdjustmentTimes) time.PerMonitor ??= new Dictionary<string, int>();
            // 旧版本用 Source 表示「固定时间 / 日出 / 日落」，迁移到 UseSunCalc + SunEvent
            foreach (var time in loaded.AdjustmentTimes)
            {
                if (time.UseSunCalc) continue;
                if (time.Source == "sunrise") { time.UseSunCalc = true; time.SunEvent = "sunrise"; }
                else if (time.Source == "sunset") { time.UseSunCalc = true; time.SunEvent = "sunset"; }
            }
            loaded.Hotkeys ??= new List<HotkeyEntry>();

            // 旧版本用 UiStyle 表示背景材质（win10 = 亚克力、win11 = 云母），迁移到 Background
            if (string.IsNullOrEmpty(loaded.Background))
            {
                loaded.Background = loaded.UiStyle == "win10" ? "acrylic" : "mica";
            }

            // 旧版本只有一对固定快捷键，升级时迁移为快捷键列表
            if (loaded.Hotkeys.Count == 0)
            {
                loaded.Hotkeys.Add(new HotkeyEntry
                {
                    Command = HotkeyCommands.BrightnessUp,
                    Modifiers = loaded.BrightnessUp?.Modifiers ?? 3,
                    Key = loaded.BrightnessUp?.Key ?? 0x26,
                    Value = Math.Max(1, loaded.BrightnessStep),
                });
                loaded.Hotkeys.Add(new HotkeyEntry
                {
                    Command = HotkeyCommands.BrightnessDown,
                    Modifiers = loaded.BrightnessDown?.Modifiers ?? 3,
                    Key = loaded.BrightnessDown?.Key ?? 0x28,
                    Value = Math.Max(1, loaded.BrightnessStep),
                });
            }

            lock (_gate) _current = loaded;
        }
        catch (Exception ex)
        {
            Log.Write($"设置读取失败，使用默认值: {ex.Message}");
        }
    }

    /// <summary>修改设置（可以是就地修改）并安排一次延迟保存。</summary>
    public void Update(Action<Settings> mutate)
    {
        lock (_gate) mutate(_current);
        ScheduleSave();
    }

    public void ScheduleSave()
    {
        CancellationToken token;
        lock (_gate)
        {
            _debounce?.Cancel();
            _debounce?.Dispose();
            _debounce = new CancellationTokenSource();
            token = _debounce.Token;
        }
        _ = SaveAfterDelayAsync(token);
    }

    private async Task SaveAfterDelayAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(1500, token).ConfigureAwait(false);
            SaveNow();
        }
        catch (OperationCanceledException)
        {
            // 被下一次修改取代
        }
    }

    /// <summary>恢复出厂设置（保留文件路径）。</summary>
    public void Reset()
    {
        lock (_gate) _current = new Settings();
        SaveNow();
    }

    public void SaveNow()
    {
        Settings snapshot;
        lock (_gate) snapshot = _current;
        try
        {
            var dir = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(dir);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(snapshot, JsonOptions));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Write($"设置保存失败: {ex.Message}");
        }
    }
}
