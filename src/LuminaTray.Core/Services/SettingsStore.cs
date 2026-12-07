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
            loaded.BrightnessUp ??= new HotkeyBinding { Modifiers = 3, Key = 0x26 };
            loaded.BrightnessDown ??= new HotkeyBinding { Modifiers = 3, Key = 0x28 };
            loaded.SavedBrightness ??= new Dictionary<string, int>();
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
