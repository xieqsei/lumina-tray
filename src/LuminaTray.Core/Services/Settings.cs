namespace LuminaTray.Core.Services;

public sealed class HotkeyBinding
{
    /// <summary>Win32 修饰键掩码：ALT=1, CONTROL=2, SHIFT=4, WIN=8。</summary>
    public uint Modifiers { get; set; }
    public uint Key { get; set; }

    public HotkeyBinding Clone() => new() { Modifiers = Modifiers, Key = Key };

    public bool IsValid => Key != 0 && !IsModifierOnly(Key);

    public static bool IsModifierOnly(uint key) => key is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;
}

public sealed class Settings
{
    public bool StartWithWindows { get; set; }
    public bool RestoreBrightnessOnStartup { get; set; } = true;
    public bool SyncBrightness { get; set; }
    public int BrightnessStep { get; set; } = 5;
    /// <summary>system | light | dark</summary>
    public string Theme { get; set; } = "system";
    /// <summary>zh-CN | en-US</summary>
    public string Language { get; set; } = "zh-CN";
    public bool ShowContrastAndVolume { get; set; } = true;
    public HotkeyBinding BrightnessUp { get; set; } = new() { Modifiers = 3 /* Ctrl+Alt */, Key = 0x26 };
    public HotkeyBinding BrightnessDown { get; set; } = new() { Modifiers = 3 /* Ctrl+Alt */, Key = 0x28 };
    /// <summary>显示器硬件 ID → 上次亮度，用于开机恢复。</summary>
    public Dictionary<string, int> SavedBrightness { get; set; } = new();

    public Settings Clone()
    {
        var copy = (Settings)MemberwiseClone();
        copy.BrightnessUp = BrightnessUp.Clone();
        copy.BrightnessDown = BrightnessDown.Clone();
        copy.SavedBrightness = new Dictionary<string, int>(SavedBrightness);
        return copy;
    }
}
