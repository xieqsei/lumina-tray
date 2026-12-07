using System.Runtime.InteropServices;

namespace LuminaTray.Core.Services;

/// <summary>
/// 关闭显示器（软件信号）。向所有顶层窗口广播 SC_MONITORPOWER，
/// 显示器进入低功耗状态，任意键鼠输入会自动点亮。
/// </summary>
public static class DisplayPower
{
    private const uint WmSysCommand = 0x0112;
    private const int ScMonitorPower = 0xF170;
    private const uint SmtoAbortIfHung = 0x0002;
    private static readonly IntPtr HwndBroadcast = new(0xFFFF);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

    /// <summary>发送软件熄屏信号（等同于「关闭显示器」菜单项）。</summary>
    public static bool SoftwareOff()
    {
        try
        {
            SendMessageTimeout(HwndBroadcast, WmSysCommand, (IntPtr)ScMonitorPower, (IntPtr)2,
                SmtoAbortIfHung, 1000, out _);
            Log.Write("已发送软件熄屏信号");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"软件熄屏失败: {ex.Message}");
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    /// <summary>距离上一次键鼠输入的毫秒数。</summary>
    public static uint IdleMilliseconds()
    {
        var info = new LastInputInfo { cbSize = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info)) return 0;
        return (uint)Environment.TickCount - info.dwTime;
    }
}
