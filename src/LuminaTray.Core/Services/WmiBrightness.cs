using System.Management;

namespace LuminaTray.Core.Services;

/// <summary>
/// 笔记本内置屏的亮度通道（root\wmi）。内置屏通常不透传 DDC/CI，
/// 只能通过 WmiMonitorBrightnessMethods 调节，与 Twinkle Tray 的做法一致。
/// 该 WMI 类在台式机上一般不存在，探测一次失败后永久短路，不重复开销。
/// </summary>
public static class WmiBrightness
{
    private static readonly object Gate = new();
    private static bool _probed;
    private static bool _available;

    public static bool IsAvailable
    {
        get
        {
            lock (Gate)
            {
                if (!_probed) ProbeLocked();
                return _available;
            }
        }
    }

    private static void ProbeLocked()
    {
        _probed = true;
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            using var results = searcher.Get();
            foreach (ManagementBaseObject _ in results)
            {
                _available = true;
                break;
            }
        }
        catch (Exception ex)
        {
            _available = false;
            Log.Write($"WMI 亮度不可用: {ex.Message}");
        }
        Log.Write($"WMI 亮度探测: {(_available ? "可用" : "不可用")}");
    }

    public static bool TryRead(out int percent)
    {
        percent = 0;
        if (!IsAvailable) return false;
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            using var results = searcher.Get();
            foreach (ManagementBaseObject item in results)
            {
                percent = Convert.ToInt32(item["CurrentBrightness"]);
                return true;
            }
        }
        catch (Exception ex)
        {
            Log.Write($"WMI 亮度读取失败: {ex.Message}");
        }
        return false;
    }

    public static bool TryWrite(int percent)
    {
        if (!IsAvailable) return false;
        try
        {
            using var cls = new ManagementClass(@"root\wmi", "WmiMonitorBrightnessMethods", null);
            using var instances = cls.GetInstances();
            var applied = false;
            foreach (ManagementObject instance in instances)
            {
                instance.InvokeMethod("WmiSetBrightness", new object[] { 0u, (byte)Math.Clamp(percent, 0, 100) });
                applied = true;
            }
            return applied;
        }
        catch (Exception ex)
        {
            Log.Write($"WMI 亮度写入失败: {ex.Message}");
            return false;
        }
    }
}
