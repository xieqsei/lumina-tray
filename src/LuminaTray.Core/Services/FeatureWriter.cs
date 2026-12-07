using System.Collections.Concurrent;
using System.Threading.Channels;
using LuminaTray.Core.Models;

namespace LuminaTray.Core.Services;

public readonly record struct FeatureRequest(string MonitorId, FeatureKind Kind, int Value);

/// <summary>
/// 亮度写入合并器。
///
/// 拖动滑块会在几百毫秒内产生几十次值变化。如果每次都直写 DDC/CI，显示器会出现
/// 拖影、闪烁，并且每次写入都是一次阻塞的 I²C 往返。这里用「最新值优先 + 延迟合并」：
/// 请求只覆盖一个待写槽位，由单独一个后台线程在静默 40ms 后写入最后一帧，
/// 因此一次拖拽通常只产生 1~3 次真实 DDC 写操作。
///
/// 后台线程阻塞在 Channel 上，CPU 占用为 0，也没有任何轮询定时器。
/// </summary>
public sealed class FeatureWriter : IDisposable
{
    private readonly Action<FeatureRequest> _apply;
    private int _debounceMs;
    private readonly ConcurrentDictionary<(string MonitorId, FeatureKind Kind), int> _pending = new();
    private readonly Channel<byte> _signal;
    private readonly Thread _thread;
    private readonly CancellationTokenSource _cts = new();
    private long _received;
    private long _applied;

    public FeatureWriter(Action<FeatureRequest> apply, int debounceMs = 40)
    {
        _apply = apply;
        _debounceMs = debounceMs;
        _signal = Channel.CreateBounded<byte>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
        });
        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "LuminaTray.DdcWriter",
            Priority = ThreadPriority.BelowNormal,
        };
        _thread.Start();
    }

    /// <summary>写入合并等待时间（毫秒）。越大越稳，越小越跟手。</summary>
    public int DebounceMs
    {
        get => Volatile.Read(ref _debounceMs);
        set => Volatile.Write(ref _debounceMs, Math.Clamp(value, 10, 2000));
    }

    public long RequestsReceived => Interlocked.Read(ref _received);

    public long WritesApplied => Interlocked.Read(ref _applied);

    /// <summary>合并后省掉的写入次数，用于诊断/展示后台优化效果。</summary>
    public long WritesCoalesced => Math.Max(0, RequestsReceived - WritesApplied);

    public bool HasPending => !_pending.IsEmpty;

    public void Enqueue(string monitorId, FeatureKind kind, int value)
    {
        _pending[(monitorId, kind)] = value;
        Interlocked.Increment(ref _received);
        _signal.Writer.TryWrite(0);
    }

    private void Loop()
    {
        var token = _cts.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                // 阻塞等待，零 CPU 占用
                if (!_signal.Reader.WaitToReadAsync(token).AsTask().GetAwaiter().GetResult()) break;
                while (_signal.Reader.TryRead(out _)) { }

                // 给同一批拖拽事件留出合并窗口
                Thread.Sleep(_debounceMs);
                while (_signal.Reader.TryRead(out _)) { }

                foreach (var key in _pending.Keys)
                {
                    if (!_pending.TryRemove(key, out var value)) continue;
                    try
                    {
                        _apply(new FeatureRequest(key.MonitorId, key.Kind, value));
                        Interlocked.Increment(ref _applied);
                    }
                    catch (Exception ex)
                    {
                        Log.Write($"写入失败 {key.MonitorId}/{key.Kind}: {ex.Message}");
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 正常退出
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _signal.Writer.TryComplete();
        // 把未落盘的最后一帧写完，避免退出时丢失用户最后一次调节
        foreach (var key in _pending.Keys)
        {
            if (!_pending.TryRemove(key, out var value)) continue;
            try { _apply(new FeatureRequest(key.MonitorId, key.Kind, value)); }
            catch { /* 退出路径忽略 */ }
        }
        _thread.Join(500);
        _cts.Dispose();
    }
}
