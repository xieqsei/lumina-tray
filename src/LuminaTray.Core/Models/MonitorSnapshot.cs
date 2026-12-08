namespace LuminaTray.Core.Models;

public enum FeatureKind
{
    Brightness,
    Contrast,
    Volume,
}

/// <summary>UI 与后台线程之间传递的不可变显示器快照。</summary>
public sealed record MonitorSnapshot(
    string Id,
    string DeviceName,
    string FriendlyName,
    int Number,
    bool IsPrimary,
    bool IsInternal,
    int X,
    int Y,
    int Width,
    int Height,
    int Brightness,
    int BrightnessMin,
    int BrightnessMax,
    bool SupportsBrightness,
    int Contrast,
    int ContrastMin,
    int ContrastMax,
    bool SupportsContrast,
    int Volume,
    int VolumeMin,
    int VolumeMax,
    bool SupportsVolume,
    bool UsesWmi,
    /// <summary>亮度由软件调光（gamma ramp）接管：显示器不支持 DDC/CI，也没有 WMI 通道。</summary>
    bool UsesGamma,
    bool ExtendedProbed,
    /// <summary>当前输入源（VCP 0x60 的值）。</summary>
    int InputSource,
    bool SupportsInput,
    /// <summary>显示器报告的可选输入源（空格分隔的十进制值，如 "15 17"）。未报告时为 null。</summary>
    string? InputSources,
    /// <summary>该显示器报告支持的 VCP 代码（空格分隔的十六进制，如 "10 12 60 62 D6"）。未探测到时为 null。</summary>
    string? VcpCodes,
    string? Error);

public readonly record struct FeatureRange(int Min, int Max);
