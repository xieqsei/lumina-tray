namespace LuminaTray.Core.Services;

/// <summary>
/// 定时调整：按时间点把亮度过渡到目标值。
///
/// 占用控制：
///  - 只有一个 20 秒的低频定时器（不是轮询显示器，只是读一次本地时间）；
///  - 目标值没变就完全不碰硬件；
///  - 平滑过渡按「步数」而不是按毫秒密集写入，最多 20 次写入。
/// </summary>
public sealed class ScheduleService : IDisposable
{
    private readonly MonitorService _monitors;
    private readonly SettingsStore _settings;
    private readonly Timer _timer;

    private int _appliedPercent = -1;
    private bool _idleApplied;
    private CancellationTokenSource? _fade;
    private bool _paused;
    private bool _running;

    public ScheduleService(MonitorService monitors, SettingsStore settings)
    {
        _monitors = monitors;
        _settings = settings;
        _timer = new Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>定时调整是否处于暂停（例如屏幕已锁定）。</summary>
    public bool IsPaused
    {
        get => _paused;
        set
        {
            _paused = value;
            if (!value) _appliedPercent = -1; // 恢复后强制重新应用
        }
    }

    public int AppliedPercent => _appliedPercent;

    public void Start() => UpdateTimer();

    public void Stop()
    {
        _running = false;
        _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>应用启动时立刻按当前时间点调整一次。</summary>
    public void ApplyAtStartup()
    {
        if (_settings.Current.AdjustmentAtStartup) Tick(force: true);
    }

    /// <summary>设置变化后立刻重新计算（例如用户改了时间点）。</summary>
    public void Reapply()
    {
        UpdateTimer();
        Tick(force: true);
    }

    /// <summary>
    /// 只在真的配了时间点时才让定时器跑。没有时间点时 Tick 第一件事就是返回，
    /// 每 20 秒唤醒一次线程池纯属浪费。
    /// </summary>
    private void UpdateTimer()
    {
        var needed = _settings.Current.AdjustmentTimes.Count > 0;
        if (needed == _running) return;
        _running = needed;
        _timer.Change(
            needed ? TimeSpan.FromSeconds(2) : Timeout.InfiniteTimeSpan,
            needed ? TimeSpan.FromSeconds(20) : Timeout.InfiniteTimeSpan);
        Log.Write(needed ? "定时调整服务已启动" : "未配置定时调整，定时器保持停止");
    }

    private void Tick(bool force = false)
    {
        try
        {
            if (_paused) return;

            var settings = _settings.Current;
            var times = settings.AdjustmentTimes;
            if (times.Count == 0)
            {
                _appliedPercent = -1;
                return;
            }

            var now = DateTime.Now;

            // 闲置检测：超过阈值就压到闲置亮度，恢复输入后再回到时间点亮度
            if (settings.IdleEnabled)
            {
                var threshold = (uint)Math.Max(5, settings.IdleMinutes * 60 + settings.IdleSeconds) * 1000u;
                var idle = DisplayPower.IdleMilliseconds() >= threshold;
                if (idle && !_idleApplied)
                {
                    _idleApplied = true;
                    _appliedPercent = settings.IdleBrightness;
                    FadeTo(settings.IdleBrightness, null, instant: true);
                    Log.Write($"进入闲置状态，亮度 {settings.IdleBrightness}%");
                    return;
                }
                if (!idle && _idleApplied)
                {
                    _idleApplied = false;
                    force = true;
                }
                if (idle) return;
            }

            var (minutes, point) = ResolveCurrent(times, settings, now);
            if (point is null) return;

            var targets = BuildTargets(point, settings, minutes);
            if (targets.Count == 0) return;

            var average = (int)Math.Round(targets.Average(t => t.Percent));
            if (!force && Math.Abs(average - _appliedPercent) < 1 && targets.Count == 1) return;

            foreach (var (monitorId, percent) in targets)
            {
                FadeTo(percent, monitorId, instant: !settings.AdjustmentAnimate);
            }

            _appliedPercent = average;
            Log.Write($"定时调整 → {minutes / 60:00}:{minutes % 60:00} 时间点，目标 {average}%");
        }
        catch (Exception ex)
        {
            Log.Write($"定时调整失败: {ex.Message}");
        }
    }

    /// <summary>找到当前生效的时间点（跨零点时回绕到前一天最后一个点）。</summary>
    private static (int Minutes, AdjustmentTime? Point) ResolveCurrent(
        List<AdjustmentTime> times, Settings settings, DateTime now)
    {
        var resolved = times
            .Select(t => (Point: t, Minutes: ResolveMinutes(t, settings, now)))
            .Where(t => t.Minutes >= 0)
            .OrderBy(t => t.Minutes)
            .ToList();

        if (resolved.Count == 0) return (-1, null);

        var current = now.Hour * 60 + now.Minute;
        var active = resolved.LastOrDefault(t => t.Minutes <= current);
        if (active.Point is null) active = resolved[^1]; // 还没到今天第一个点，沿用昨天最后一个
        return (active.Minutes, active.Point);
    }

    private static int ResolveMinutes(AdjustmentTime time, Settings settings, DateTime now)
    {
        if (!time.UseSunCalc) return Math.Clamp(time.Minutes, 0, 1439);
        if (!settings.UseSunPosition) return -1;

        var value = SunCalculator.GetEvent(now.Date, settings.Latitude, settings.Longitude,
            SunCalculator.Parse(time.SunEvent), time.Offset);
        return value ?? -1;
    }

    private static List<(string? MonitorId, int Percent)> BuildTargets(
        AdjustmentTime point, Settings settings, int minutes)
    {
        if (!settings.AdjustmentIndividualDisplays) return new List<(string?, int)> { (null, point.Brightness) };

        var list = new List<(string?, int)>();
        foreach (var pair in point.PerMonitor)
        {
            list.Add((pair.Key, Math.Clamp(pair.Value, 0, 100)));
        }
        return list.Count > 0 ? list : new List<(string?, int)> { (null, point.Brightness) };
    }

    private void FadeTo(int percent, string? monitorId, bool instant)
    {
        _fade?.Cancel();
        _fade?.Dispose();
        _fade = null;

        if (instant)
        {
            _monitors.SetBrightnessPercent(monitorId, percent);
            return;
        }

        var duration = _settings.Current.AdjustmentSpeed switch
        {
            "instant" => 0,
            "fastest" => 2000,
            "faster" => 5000,
            "normal" => 10000,
            "slow" => 30000,
            _ => 60000,
        };
        if (duration <= 0)
        {
            _monitors.SetBrightnessPercent(monitorId, percent);
            return;
        }

        var cts = new CancellationTokenSource();
        _fade = cts;
        var token = cts.Token;

        _ = Task.Run(async () =>
        {
            const int steps = 20;
            var delay = duration / steps;
            try
            {
                for (var step = 1; step <= steps; step++)
                {
                    token.ThrowIfCancellationRequested();
                    var value = (int)Math.Round(percent * (double)step / steps);
                    _monitors.SetBrightnessPercent(monitorId, value);
                    await Task.Delay(delay, token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // 被新的目标取代
            }
            catch (Exception ex)
            {
                Log.Write($"平滑过渡失败: {ex.Message}");
            }
        }, token);
    }

    public void Dispose()
    {
        _fade?.Cancel();
        _fade?.Dispose();
        _timer.Dispose();
    }
}
