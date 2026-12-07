using LuminaTray.Core.Services;
using CoreSettings = LuminaTray.Core.Services.Settings;

namespace LuminaTray.App.Views.Settings;

/// <summary>设置页与宿主（AppHost）之间的回调集合。</summary>
internal sealed class SettingsContext
{
    public required SettingsStore Store { get; init; }
    public required MonitorService Monitors { get; init; }
    /// <summary>设置页取色用的调色板。切换主题时由设置窗口就地更新（所有页面都从这里取色）。</summary>
    public required Palette Palette { get; set; }

    /// <summary>主题 / 语言 / 模糊 / 图标等外观变化，需要重建窗口。</summary>
    public required Action AppearanceChanged { get; init; }

    /// <summary>重新枚举显示器（可能会创建新的覆盖项）。</summary>
    public required Action RescanMonitors { get; init; }

    /// <summary>快捷键列表变化后重新注册。</summary>
    public required Action HotkeysChanged { get; init; }

    /// <summary>定时调整设置变化后重新计算。</summary>
    public required Action ScheduleChanged { get; init; }

    /// <summary>恢复默认设置。</summary>
    public required Action ResetSettings { get; init; }

    /// <summary>让设置窗口重新构建当前页（增删行之后调用）。</summary>
    public required Action RefreshPage { get; init; }

    /// <summary>启动时直接打开的页面 Id（--page= 参数）。</summary>
    public string? StartPage { get; init; }

    /// <summary>开始录制快捷键；回调传 null 表示取消。</summary>
    public required Action<Action<HotkeyBinding?>> CaptureHotkey { get; init; }

    public CoreSettings Settings => Store.Current;

    public MonitorOptions OptionsOf(string monitorId)
    {
        lock (Settings)
        {
            if (!Settings.Monitors.TryGetValue(monitorId, out var option))
            {
                option = new MonitorOptions();
                Settings.Monitors[monitorId] = option;
            }
            return option;
        }
    }

    public void Save() => Store.SaveNow();

    public void Update(Action<CoreSettings> mutate) => Store.Update(mutate);
}
