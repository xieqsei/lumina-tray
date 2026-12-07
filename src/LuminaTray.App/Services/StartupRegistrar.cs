using LuminaTray.Core.Services;
using Microsoft.Win32;

namespace LuminaTray.App.Services;

/// <summary>开机启动：写入 HKCU 的 Run 键（无包应用最轻的方式，不需要计划任务或服务）。</summary>
internal static class StartupRegistrar
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "LuminaTray";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(ValueName) is string value && value.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    public static void SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (key is null) return;

            if (enabled)
            {
                var executable = Environment.ProcessPath;
                if (string.IsNullOrEmpty(executable)) return;
                key.SetValue(ValueName, $"\"{executable}\"");
                Log.Write($"已写入开机启动: {executable}");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                Log.Write("已移除开机启动");
            }
        }
        catch (Exception ex)
        {
            Log.Write($"开机启动设置失败: {ex.Message}");
        }
    }
}
