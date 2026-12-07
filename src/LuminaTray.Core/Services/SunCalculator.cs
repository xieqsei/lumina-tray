namespace LuminaTray.Core.Services;

/// <summary>太阳事件类型（与参考实现里 SunCalc 的取值保持一致）。</summary>
public enum SunEvent
{
    /// <summary>黎明：太阳位于地平线下 6°。</summary>
    Dawn,
    /// <summary>日出：太阳中心在地平线下 0.833°（含大气折射）。</summary>
    Sunrise,
    /// <summary>太阳正午：太阳到达当天最高点。</summary>
    SolarNoon,
    /// <summary>黄金时刻开始（傍晚）：太阳高度 +6°。</summary>
    GoldenHour,
    /// <summary>日落开始：太阳高度 -0.3°。</summary>
    SunsetStart,
    /// <summary>日落：太阳高度 -0.833°。</summary>
    Sunset,
    /// <summary>黄昏：太阳位于地平线下 6°。</summary>
    Dusk,
    /// <summary>夜晚：太阳位于地平线下 18°。</summary>
    Night,
}

/// <summary>
/// 太阳事件时刻计算（NOAA / Almanac 简化公式）。
/// 只用于「按太阳位置调整亮度」，误差在分钟级，足够日常使用。
/// </summary>
public static class SunCalculator
{
    private static readonly SunEvent[] AllEvents =
    {
        SunEvent.Dawn, SunEvent.Sunrise, SunEvent.SolarNoon, SunEvent.GoldenHour,
        SunEvent.SunsetStart, SunEvent.Sunset, SunEvent.Dusk, SunEvent.Night,
    };

    public static IReadOnlyList<SunEvent> Events => AllEvents;

    /// <summary>返回当地时间（0..1439 分钟）的日出/日落；null 表示当天极昼/极夜。</summary>
    public static (int? Sunrise, int? Sunset) GetTimes(DateTime date, double latitude, double longitude)
        => (GetEvent(date, latitude, longitude, SunEvent.Sunrise),
            GetEvent(date, latitude, longitude, SunEvent.Sunset));

    /// <summary>计算某个太阳事件的当地时间分钟数；null 表示当天该事件不会发生。</summary>
    public static int? GetEvent(DateTime date, double latitude, double longitude, SunEvent ev, int offsetMinutes = 0)
    {
        if (double.IsNaN(latitude) || double.IsNaN(longitude)) return null;
        if (Math.Abs(latitude) > 89) return null;

        // 不同事件对应不同的「天顶角」：天顶角越小，越靠近正午。
        // rising 决定取上升支还是下降支；SolarNoon 是当天太阳最高点，不分升降。
        var (zenith, rising) = ev switch
        {
            SunEvent.Dawn => (96.0, true),
            SunEvent.Sunrise => (90.833, true),
            SunEvent.SolarNoon => (0.0, false),
            SunEvent.GoldenHour => (84.0, false),
            SunEvent.SunsetStart => (90.3, false),
            SunEvent.Sunset => (90.833, false),
            SunEvent.Dusk => (96.0, false),
            SunEvent.Night => (108.0, false),
            _ => (90.833, true),
        };

        var minutes = Compute(date, latitude, longitude, zenith, rising, transit: ev == SunEvent.SolarNoon);
        if (minutes is null) return null;

        if (offsetMinutes == 0) return minutes;
        var shifted = ((minutes.Value + offsetMinutes) % 1440 + 1440) % 1440;
        return shifted;
    }

    /// <summary>某个事件对应的中文/英文名称。</summary>
    public static string Name(SunEvent ev, bool chinese) => ev switch
    {
        SunEvent.Dawn => chinese ? "黎明" : "Dawn",
        SunEvent.Sunrise => chinese ? "日出" : "Sunrise",
        SunEvent.SolarNoon => chinese ? "太阳正午" : "Solar noon",
        SunEvent.GoldenHour => chinese ? "黄金时刻" : "Golden hour",
        SunEvent.SunsetStart => chinese ? "日落开始" : "Sunset start",
        SunEvent.Sunset => chinese ? "日落" : "Sunset",
        SunEvent.Dusk => chinese ? "黄昏" : "Dusk",
        SunEvent.Night => chinese ? "夜晚" : "Night",
        _ => chinese ? "日出" : "Sunrise",
    };

    /// <summary>设置里保存的字符串 → 事件枚举（未知值按日落处理）。</summary>
    public static SunEvent Parse(string? value) => value switch
    {
        "dawn" => SunEvent.Dawn,
        "sunrise" => SunEvent.Sunrise,
        "solarNoon" => SunEvent.SolarNoon,
        "goldenHour" => SunEvent.GoldenHour,
        "sunsetStart" => SunEvent.SunsetStart,
        "dusk" => SunEvent.Dusk,
        "night" => SunEvent.Night,
        _ => SunEvent.Sunset,
    };

    /// <summary>事件枚举 → 设置里保存的字符串。</summary>
    public static string ToKey(SunEvent ev) => ev switch
    {
        SunEvent.Dawn => "dawn",
        SunEvent.Sunrise => "sunrise",
        SunEvent.SolarNoon => "solarNoon",
        SunEvent.GoldenHour => "goldenHour",
        SunEvent.SunsetStart => "sunsetStart",
        SunEvent.Dusk => "dusk",
        SunEvent.Night => "night",
        _ => "sunset",
    };

    private static int? Compute(DateTime date, double latitude, double longitude, double zenith, bool rising, bool transit)
    {
        var n = date.DayOfYear;
        var lngHour = longitude / 15.0;

        var t = n + ((rising ? 6.0 : 18.0) - lngHour) / 24.0;
        var m = 0.9856 * t - 3.289;

        var l = m + 1.916 * Math.Sin(Rad(m)) + 0.020 * Math.Sin(Rad(2 * m)) + 282.634;
        l = Normalize(l, 360);

        var ra = Math.Atan(0.91764 * Math.Tan(Rad(l))) * 180 / Math.PI;
        ra = Normalize(ra, 360);

        // 赤经需要落在与黄经相同的象限
        var lQuadrant = Math.Floor(l / 90) * 90;
        var raQuadrant = Math.Floor(ra / 90) * 90;
        ra += lQuadrant - raQuadrant;
        ra /= 15;

        double h;
        if (transit)
        {
            h = 0;
        }
        else
        {
            var sinDec = 0.39782 * Math.Sin(Rad(l));
            var cosDec = Math.Cos(Math.Asin(sinDec));

            var cosH = (Math.Cos(Rad(zenith)) - sinDec * Math.Sin(Rad(latitude))) / (cosDec * Math.Cos(Rad(latitude)));
            if (cosH > 1 || cosH < -1) return null; // 当天该事件不会发生（极昼/极夜）

            h = rising ? 360 - Math.Acos(cosH) * 180 / Math.PI : Math.Acos(cosH) * 180 / Math.PI;
            h /= 15;
        }

        var localMean = h + ra - 0.06571 * t - 6.622;
        var ut = Normalize(localMean - lngHour, 24);

        var offset = TimeZoneInfo.Local.GetUtcOffset(date).TotalHours;
        var local = Normalize(ut + offset, 24);

        return (int)Math.Round(local * 60) % 1440;
    }

    private static double Rad(double degrees) => degrees * Math.PI / 180;

    private static double Normalize(double value, double span)
    {
        var result = value % span;
        return result < 0 ? result + span : result;
    }
}
