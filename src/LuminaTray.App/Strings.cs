namespace LuminaTray.App;

/// <summary>
/// 极简本地化。不引入 .resw / x:Uid 体系，保持单文件可读，
/// 也避免 WinUI 资源加载在无包（unpackaged）模式下的坑。
/// </summary>
internal static class Strings
{
    public static string Language { get; private set; } = "zh-CN";

    public static bool IsChinese => Language.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

    private static readonly Dictionary<string, (string Zh, string En)> Map = new()
    {
        ["app_name"] = ("Lumina Tray", "Lumina Tray"),
        ["panel_subtitle"] = ("显示器亮度", "Monitor brightness"),
        ["brightness"] = ("亮度", "Brightness"),
        ["contrast"] = ("对比度", "Contrast"),
        ["volume"] = ("音量", "Volume"),
        ["all_monitors"] = ("全部显示器", "All monitors"),
        ["settings"] = ("设置", "Settings"),
        ["refresh"] = ("重新检测显示器", "Rescan monitors"),
        ["exit"] = ("退出", "Exit"),
        ["open_panel"] = ("亮度面板", "Brightness panel"),
        ["start_with_windows"] = ("开机自动启动", "Start with Windows"),
        ["restore_on_startup"] = ("启动时恢复上次的亮度", "Restore brightness on startup"),
        ["sync_brightness"] = ("调节时联动所有显示器", "Sync all monitors when adjusting"),
        ["show_extended"] = ("显示对比度与音量（若显示器支持）", "Show contrast and volume when supported"),
        ["step"] = ("快捷键步进", "Hotkey step"),
        ["theme"] = ("主题", "Theme"),
        ["theme_system"] = ("跟随系统", "Follow system"),
        ["theme_light"] = ("浅色", "Light"),
        ["theme_dark"] = ("深色", "Dark"),
        ["language"] = ("语言", "Language"),
        ["hotkeys"] = ("全局快捷键", "Global hotkeys"),
        ["hotkey_up"] = ("提高亮度", "Brightness up"),
        ["hotkey_down"] = ("降低亮度", "Brightness down"),
        ["recording"] = ("请按下组合键…", "Press a key combo…"),
        ["hotkey_conflict"] = ("该组合键已被其他程序占用", "Shortcut is already used by another app"),
        ["hotkey_hint"] = ("点击按钮后按下组合键，Esc 取消", "Click, then press a combination. Esc to cancel"),
        ["general"] = ("常规", "General"),
        ["appearance"] = ("外观", "Appearance"),
        ["about"] = ("关于", "About"),
        ["version"] = ("版本", "Version"),
        ["license"] = ("MIT 许可证", "MIT License"),
        ["credits"] = ("界面与功能参考 Twinkle Tray（Xander Frangos，MIT）", "Inspired by Twinkle Tray (Xander Frangos, MIT)"),
        ["ddc_unavailable"] = ("DDC/CI 不可用", "DDC/CI unavailable"),
        ["no_monitors"] = ("未检测到显示器", "No monitors detected"),
        ["identify_note"] = ("编号顺序与 Windows 显示设置一致", "Numbers match Windows display settings"),
        ["close"] = ("关闭", "Close"),
        ["saved"] = ("已保存", "Saved"),
        ["hotkey_brightness_up"] = ("亮度 +", "Brightness +"),
        ["hotkey_brightness_down"] = ("亮度 −", "Brightness −"),
        ["wmi_panel"] = ("内置屏（WMI）", "Internal panel (WMI)"),
        ["source_note"] = ("Lumina Tray 是 Twinkle Tray 的 WinUI 3 复刻分支，专注低占用。", "A WinUI 3 reimplementation of Twinkle Tray, focused on low overhead."),
    };

    public static string T(string key) =>
        Map.TryGetValue(key, out var value) ? (IsChinese ? value.Zh : value.En) : key;

    public static void SetLanguage(string language)
    {
        Language = string.Equals(language, "en-US", StringComparison.OrdinalIgnoreCase) ? "en-US" : "zh-CN";
    }
}
