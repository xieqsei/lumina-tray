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
    bool ExtendedProbed,
    string? Error);

public readonly record struct FeatureRange(int Min, int Max);
