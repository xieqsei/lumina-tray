using System.Runtime.InteropServices;
using LuminaTray.Core.Services;

namespace LuminaTray.Core.Interop;

/// <summary>
/// 软件调光回退通道：通过 GDI 的 gamma ramp 压缩显卡输出。
/// 显示器不支持 DDC/CI（或 DDC 被扩展坞吞掉）时使用；不改变背光，只压低输出信号，
/// 因此会损失对比度，也不省电，只在硬件通道完全不可用时兜底。
/// </summary>
internal static class GammaBrightness
{
    private const int RampSize = 256;

    /// <summary>
    /// 线性压缩的下限。Windows 会拒绝最大输出低于 32768 的 ramp，
    /// 因此 55% 以下不能继续线性压，只能靠提高 gamma 压中间调。
    /// 取 0.6 而不是 0.55 是为了给不同显卡驱动留一点余量。
    /// </summary>
    private const double LinearFloor = 0.6;

    /// <summary>
    /// gamma 上限。实测 0.6 增益下 gamma 超过 3.0 会被系统拒绝（0.55 时 2.8 就被拒），
    /// 这里取 2.6 留余量。
    /// </summary>
    private const double GammaCeiling = 2.6;

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateDCW", SetLastError = true)]
    private static extern IntPtr CreateDC(string? driver, string device, string? port, IntPtr initData);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetDeviceGammaRamp(IntPtr hdc, ushort[] ramp);

    /// <summary>按百分比写入 gamma ramp。100 表示恢复原始输出。</summary>
    internal static bool TrySet(string deviceName, int percent)
    {
        if (string.IsNullOrWhiteSpace(deviceName)) return false;

        var hdc = CreateDC(null, deviceName, null, IntPtr.Zero);
        if (hdc == IntPtr.Zero)
        {
            Log.Write($"Gamma 设备打开失败 {deviceName} err={Marshal.GetLastWin32Error()}");
            return false;
        }

        try
        {
            return SetDeviceGammaRamp(hdc, BuildRamp(percent));
        }
        catch (Exception ex)
        {
            Log.Write($"Gamma 写入失败 {deviceName}: {ex.Message}");
            return false;
        }
        finally
        {
            DeleteDC(hdc);
        }
    }

    /// <summary>
    /// 构造 256 级三通道 ramp：55% 以上走线性压缩（等价于压低背光），
    /// 更低的亮度保持增益不变、提高 gamma 继续压暗中间调。
    /// 两级都受系统校验限制，因此软件调光最低只能到约 15% 的观感亮度。
    /// </summary>
    internal static ushort[] BuildRamp(int percent)
    {
        var scale = Math.Clamp(percent, 0, 100) / 100.0;
        var gain = Math.Max(LinearFloor, scale);
        var gamma = scale >= gain
            ? 1.0
            : Math.Min(GammaCeiling, 1.0 + (gain - scale) * 3.0);

        var ramp = new ushort[RampSize * 3];
        var previous = 0;
        for (var i = 0; i < RampSize; i++)
        {
            var normalized = i / (double)(RampSize - 1);
            var value = (ushort)Math.Min(ushort.MaxValue,
                Math.Round(Math.Pow(normalized, gamma) * ushort.MaxValue * gain));

            // 低亮度的暗部会被压成连续相同的值，系统要求 ramp 单调递增，这里强制 +1
            if (value <= previous) value = (ushort)Math.Min(ushort.MaxValue, previous + 1);
            ramp[i] = value;
            ramp[RampSize + i] = value;
            ramp[RampSize * 2 + i] = value;
            previous = value;
        }
        return ramp;
    }
}
