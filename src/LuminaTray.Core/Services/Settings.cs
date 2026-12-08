namespace LuminaTray.Core.Services;

public sealed class HotkeyBinding
{
    /// <summary>Win32 修饰键掩码：ALT=1, CONTROL=2, SHIFT=4, WIN=8。</summary>
    public uint Modifiers { get; set; }
    public uint Key { get; set; }

    public HotkeyBinding Clone() => new() { Modifiers = Modifiers, Key = Key };

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsValid => Key != 0 && !IsModifierOnly(Key);

    public static bool IsModifierOnly(uint key) => key is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;
}

/// <summary>单台显示器的用户覆盖项（隐藏、重命名、排序、功能开关、亮度区间）。</summary>
public sealed class MonitorOptions
{
    /// <summary>自定义名称；留空使用显示器上报的名称。</summary>
    public string? Name { get; set; }
    /// <summary>是否在亮度面板中显示。</summary>
    public bool Visible { get; set; } = true;
    /// <summary>是否禁用该显示器的 DDC/CI（改用 WMI 或仅显示信息）。</summary>
    public bool DdcDisabled { get; set; }
    public bool Brightness { get; set; } = true;
    public bool Contrast { get; set; } = true;
    public bool Volume { get; set; } = true;
    /// <summary>面板中的排序，越小越靠前；999 表示未指定。</summary>
    public int Order { get; set; } = 999;
    /// <summary>亮度区间下限（统一各显示器亮度用）；null 表示使用硬件上报值。</summary>
    public int? BrightnessMin { get; set; }
    public int? BrightnessMax { get; set; }

    public MonitorOptions Clone() => new()
    {
        Name = Name,
        Visible = Visible,
        Brightness = Brightness,
        DdcDisabled = DdcDisabled,
        Contrast = Contrast,
        Volume = Volume,
        Order = Order,
        BrightnessMin = BrightnessMin,
        BrightnessMax = BrightnessMax,
    };
}

public static class HotkeyCommands
{
    public const string BrightnessUp = "brightness-up";
    public const string BrightnessDown = "brightness-down";
    public const string BrightnessSet = "brightness-set";
    public const string BrightnessCycle = "brightness-cycle";
    public const string TogglePanel = "toggle-panel";
    public const string OpenSettings = "open-settings";
    public const string DisplayOff = "display-off";

    public static readonly string[] All =
    {
        BrightnessUp, BrightnessDown, BrightnessSet, BrightnessCycle, TogglePanel, OpenSettings, DisplayOff,
    };
}

/// <summary>一条全局快捷键：动作 + 按键 + 数值（步进 / 目标亮度 / 循环列表）。</summary>
public sealed class HotkeyEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Command { get; set; } = HotkeyCommands.BrightnessUp;
    public uint Modifiers { get; set; }
    public uint Key { get; set; }
    public int Value { get; set; } = 5;
    public string Values { get; set; } = "0,25,50,75,100";

    public HotkeyBinding Binding => new() { Modifiers = Modifiers, Key = Key };

    public HotkeyEntry Clone() => new()
    {
        Id = Id,
        Command = Command,
        Modifiers = Modifiers,
        Key = Key,
        Value = Value,
        Values = Values,
    };
}

/// <summary>定时调整中的一个时间点。</summary>
public sealed class AdjustmentTime
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>一天中的分钟数（0..1439）。</summary>
    public int Minutes { get; set; }
    /// <summary>目标亮度百分比（0..100）。</summary>
    public int Brightness { get; set; } = 50;
    /// <summary>时间点是否改用太阳位置（而不是固定时间）。</summary>
    public bool UseSunCalc { get; set; }
    /// <summary>太阳事件：dawn | sunrise | solarNoon | goldenHour | sunsetStart | sunset | dusk | night</summary>
    public string SunEvent { get; set; } = "sunset";
    /// <summary>在太阳事件时刻上叠加的偏移分钟数（-1440..1440）。</summary>
    public int Offset { get; set; }
    /// <summary>旧版字段，仅用于从更早的设置文件迁移，读写都请用 UseSunCalc/SunEvent。</summary>
    public string Source { get; set; } = "clock";
    /// <summary>「为每个显示器单独设置」时各显示器的目标亮度（Id → 百分比）。</summary>
    public Dictionary<string, int> PerMonitor { get; set; } = new();

    public AdjustmentTime Clone() => new()
    {
        Id = Id,
        Minutes = Minutes,
        Brightness = Brightness,
        UseSunCalc = UseSunCalc,
        SunEvent = SunEvent,
        Offset = Offset,
        Source = Source,
        PerMonitor = new Dictionary<string, int>(PerMonitor),
    };
}

public sealed class Settings
{
    // ---------------------------------------------------------------- 通用

    public bool StartWithWindows { get; set; }
    public bool RestoreBrightnessOnStartup { get; set; } = true;
    public bool DisableOnLockScreen { get; set; } = true;
    /// <summary>system | light | dark</summary>
    public string Theme { get; set; } = "system";
    /// <summary>system | win10 | win11</summary>
    public string UiStyle { get; set; } = "system";
    /// <summary>旧字段：是否开启背景模糊。新版本请用 <see cref="Background"/>。</summary>
    public bool BlurEnabled { get; set; } = true;
    /// <summary>
    /// 窗口背景材质：mica = 云母（默认），acrylic = 亚克力。
    /// </summary>
    public string? Background { get; set; }

    /// <summary>自定义背景值：开启后由 <see cref="BackgroundOpacity"/> 与 <see cref="BackgroundLuminosity"/> 决定观感；关闭时完全使用系统材质。</summary>
    public bool BackgroundCustom { get; set; }

    /// <summary>背景不透明度 0~100：根元素遮罩浓度，0 = 只剩材质（不叠遮罩）。仅自定义背景值开启时生效。</summary>
    public int BackgroundOpacity { get; set; } = 30;

    /// <summary>亮度不透明度 0~100（LuminosityOpacity），越大越亮。仅自定义背景值开启时生效。</summary>
    public int BackgroundLuminosity { get; set; } = 85;

    /// <summary>读取背景材质（旧设置迁移后仍可能为空，此时用云母）。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string BackgroundMode => Background == "acrylic" ? "acrylic" : "mica";
    /// <summary>system | zh-CN | en-US</summary>
    public string Language { get; set; } = "system";
    /// <summary>sun | mdl2 | fluent</summary>
    public string TrayIcon { get; set; } = "sun";
    public bool Analytics { get; set; }

    // ---------------------------------------------------------------- 通用·疑难解答

    /// <summary>启用 DDC/CI（dxva2）探测。</summary>
    public bool EnableDdc { get; set; } = true;
    /// <summary>允许内置屏通过 WMI 亮度回退。</summary>
    public bool EnableWmi { get; set; } = true;
    /// <summary>DDC/CI 与 WMI 都不可用时，用显卡 gamma 做软件调光兜底。</summary>
    public bool EnableGamma { get; set; } = true;
    /// <summary>探测对比度/音量等扩展功能。</summary>
    public bool EnableExtendedFeatures { get; set; } = true;
    /// <summary>显示拓扑变化后自动重新应用已知亮度。</summary>
    public bool AutoApplyOnDisplayChange { get; set; } = true;
    /// <summary>写入合并延迟（毫秒），越大越不容易让显示器闪烁。</summary>
    public int WriteCoalesceMs { get; set; } = 40;

    // ---------------------------------------------------------------- 显示器设置

    public Dictionary<string, MonitorOptions> Monitors { get; set; } = new();
    /// <summary>合盖/禁用后隐藏不活动的内置屏。</summary>
    public bool HideInactiveInternal { get; set; } = true;
    /// <summary>面板显示顺序（显示器 Id 列表）。</summary>
    public List<string> MonitorOrder { get; set; } = new();

    // ---------------------------------------------------------------- DDC/CI 功能

    /// <summary>打开面板时是否重新从显示器读取当前值。</summary>
    public bool CheckCurrentValues { get; set; } = true;
    /// <summary>关闭显示器时发送的电源状态值：4=待机，5=关机。</summary>
    public int PowerOffValue { get; set; } = 4;
    /// <summary>关闭显示器按钮的行为：none | ps | ddcci | both。</summary>
    public string SleepAction { get; set; } = "ps";

    // ---------------------------------------------------------------- 定时调整

    public List<AdjustmentTime> AdjustmentTimes { get; set; } = new();
    public bool AdjustmentIndividualDisplays { get; set; }
    public bool AdjustmentAnimate { get; set; }
    /// <summary>slowest | slow | normal | faster | fastest | instant</summary>
    public string AdjustmentSpeed { get; set; } = "normal";
    public bool AdjustmentAtStartup { get; set; } = true;
    public bool UseSunPosition { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public bool IdleEnabled { get; set; }
    public int IdleMinutes { get; set; }
    public int IdleSeconds { get; set; } = 30;
    /// <summary>闲置时应用的目标亮度百分比。</summary>
    public int IdleBrightness { get; set; } = 20;

    // ---------------------------------------------------------------- 快捷键

    public List<HotkeyEntry> Hotkeys { get; set; } = new()
    {
        new HotkeyEntry { Command = HotkeyCommands.BrightnessUp, Modifiers = 3 /* Ctrl+Alt */, Key = 0x26, Value = 5 },
        new HotkeyEntry { Command = HotkeyCommands.BrightnessDown, Modifiers = 3, Key = 0x28, Value = 5 },
    };
    public bool BreakLinkedLevels { get; set; }
    public bool ScrollAdjust { get; set; } = true;
    /// <summary>stable | beta</summary>
    public string UpdateChannel { get; set; } = "stable";
    public bool CheckForUpdates { get; set; }
    public int ScrollAmount { get; set; } = 5;
    public bool InvertScroll { get; set; }

    // ---------------------------------------------------------------- 兼容旧字段

    public HotkeyBinding? BrightnessUp { get; set; }
    public HotkeyBinding? BrightnessDown { get; set; }
    /// <summary>显示器硬件 ID → 上次亮度，用于开机恢复。</summary>
    public Dictionary<string, int> SavedBrightness { get; set; } = new();

    // ---------------------------------------------------------------- 旧版兼容开关

    public bool SyncBrightness { get; set; }
    public bool ShowContrastAndVolume { get; set; } = true;
    public int BrightnessStep { get; set; } = 5;

    public Settings Clone()
    {
        var copy = (Settings)MemberwiseClone();
        copy.Monitors = Monitors.ToDictionary(pair => pair.Key, pair => pair.Value.Clone());
        copy.MonitorOrder = new List<string>(MonitorOrder);
        copy.AdjustmentTimes = AdjustmentTimes.Select(item => item.Clone()).ToList();
        copy.Hotkeys = Hotkeys.Select(item => item.Clone()).ToList();
        copy.SavedBrightness = new Dictionary<string, int>(SavedBrightness);
        copy.BrightnessUp = BrightnessUp?.Clone();
        copy.BrightnessDown = BrightnessDown?.Clone();
        return copy;
    }
}
