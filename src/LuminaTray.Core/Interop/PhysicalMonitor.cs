namespace LuminaTray.Core.Interop;

/// <summary>
/// 一个物理显示器句柄的托管包装。所有方法都是同步的 DDC/CI 调用（可能阻塞几十到几百毫秒），
/// 因此只允许在后台线程使用；UI 线程永远不直接触碰这里。
/// </summary>
internal sealed class PhysicalMonitor : IDisposable
{
    internal const byte VcpBrightness = 0x10;
    internal const byte VcpContrast = 0x12;
    internal const byte VcpVolume = 0x62;
    internal const byte VcpPowerMode = 0xD6;

    private IntPtr _handle;

    internal PhysicalMonitor(IntPtr handle, string description)
    {
        _handle = handle;
        Description = description;
    }

    public string Description { get; }

    public bool IsValid => _handle != IntPtr.Zero;

    public bool TryGetBrightness(out uint minimum, out uint current, out uint maximum)
    {
        minimum = current = maximum = 0;
        return IsValid && Interop.Native.GetMonitorBrightness(_handle, out minimum, out current, out maximum);
    }

    public bool SetBrightness(uint value) => IsValid && Interop.Native.SetMonitorBrightness(_handle, value);

    public bool TryGetContrast(out uint minimum, out uint current, out uint maximum)
    {
        minimum = current = maximum = 0;
        return IsValid && Interop.Native.GetMonitorContrast(_handle, out minimum, out current, out maximum);
    }

    public bool SetContrast(uint value) => IsValid && Interop.Native.SetMonitorContrast(_handle, value);

    public bool TryGetVcp(byte code, out uint current, out uint maximum)
    {
        current = maximum = 0;
        return IsValid && Interop.Native.GetVCPFeatureAndVCPFeatureReply(_handle, code, out _, out current, out maximum);
    }

    public bool SetVcp(byte code, uint value) => IsValid && Interop.Native.SetVCPFeature(_handle, code, value);

    public void Dispose()
    {
        if (_handle != IntPtr.Zero)
        {
            Interop.Native.DestroyPhysicalMonitor(_handle);
            _handle = IntPtr.Zero;
        }
    }
}
