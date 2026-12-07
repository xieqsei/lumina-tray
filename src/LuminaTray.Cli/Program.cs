using System.Diagnostics;
using LuminaTray.Core.Models;
using LuminaTray.Core.Services;

namespace LuminaTray.Cli;

/// <summary>
/// 命令行诊断工具：不启动 UI，直接验证 DDC/CI 通路是否可用。
/// 用法：
///   luminatray list                     列出所有显示器与能力/当前值
///   luminatray set &lt;id|all&gt; &lt;brightness|contrast|volume&gt; &lt;0-100&gt;
///   luminatray bench                    测量枚举与读取耗时（用于对照后台开销）
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        var command = args.Length > 0 ? args[0].ToLowerInvariant() : "list";

        try
        {
            switch (command)
            {
                case "list":
                    List(extended: args.Contains("--extended", StringComparer.OrdinalIgnoreCase));
                    return 0;
                case "set":
                    return Set(args);
                case "bench":
                    Bench();
                    return 0;
                case "help":
                case "--help":
                case "-h":
                    Console.WriteLine("luminatray list [--extended] | set <id|all> <feature> <value> | bench");
                    return 0;
                default:
                    Console.Error.WriteLine($"未知命令: {command}");
                    return 2;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static MonitorService CreateService() => new(debounceMs: 0);

    private static void List(bool extended)
    {
        using var service = CreateService();
        var sw = Stopwatch.StartNew();
        service.Refresh(probeExtended: extended);
        sw.Stop();

        var monitors = service.GetSnapshots();
        Console.WriteLine($"发现 {monitors.Count} 台显示器（枚举+读取 {sw.ElapsedMilliseconds}ms）");
        Console.WriteLine();

        foreach (var m in monitors)
        {
            Console.WriteLine($"[{m.Number}] {m.FriendlyName}  ({m.Id})");
            Console.WriteLine($"    设备: {m.DeviceName}   {m.Width}x{m.Height} @ ({m.X},{m.Y}){(m.IsPrimary ? "  主显示器" : "")}{(m.IsInternal ? "  内置屏" : "")}");
            Console.WriteLine($"    亮度: {(m.SupportsBrightness ? $"{m.Brightness}  (范围 {m.BrightnessMin}-{m.BrightnessMax})" : "不支持")}{(m.UsesWmi ? "  [WMI]" : "")}");
            if (extended)
            {
                Console.WriteLine($"    对比度: {(m.SupportsContrast ? $"{m.Contrast}  (范围 {m.ContrastMin}-{m.ContrastMax})" : "不支持")}");
                Console.WriteLine($"    音量:   {(m.SupportsVolume ? $"{m.Volume}  (范围 {m.VolumeMin}-{m.VolumeMax})" : "不支持")}");
            }
            if (m.Error is not null) Console.WriteLine($"    备注: {m.Error}");
            Console.WriteLine();
        }
    }

    private static int Set(string[] args)
    {
        if (args.Length < 4)
        {
            Console.Error.WriteLine("用法: luminatray set <id|all> <brightness|contrast|volume> <value>");
            return 2;
        }

        var target = args[1];
        var kind = args[2].ToLowerInvariant() switch
        {
            "brightness" => FeatureKind.Brightness,
            "contrast" => FeatureKind.Contrast,
            "volume" => FeatureKind.Volume,
            var other => throw new ArgumentException($"未知功能: {other}"),
        };
        var value = int.Parse(args[3]);

        using var service = CreateService();
        service.Refresh(probeExtended: true);

        var ids = target.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? service.GetSnapshots().Select(m => m.Id).ToList()
            : new List<string> { target };

        foreach (var id in ids) service.SetFeature(id, kind, value);

        // 合并器有自己的节奏，这里等它把最后一帧落盘
        Thread.Sleep(400);
        service.RefreshValues(includeExtended: true);

        foreach (var m in service.GetSnapshots().Where(m => ids.Contains(m.Id)))
        {
            var actual = kind switch
            {
                FeatureKind.Brightness => m.Brightness,
                FeatureKind.Contrast => m.Contrast,
                _ => m.Volume,
            };
            Console.WriteLine($"{m.FriendlyName} ({m.Id}) {kind} = {actual}");
        }
        return 0;
    }

    private static void Bench()
    {
        using var service = CreateService();

        var sw = Stopwatch.StartNew();
        service.Refresh(probeExtended: false);
        var cold = sw.ElapsedMilliseconds;

        sw.Restart();
        service.RefreshValues(includeExtended: false);
        var warm = sw.ElapsedMilliseconds;

        sw.Restart();
        service.Refresh(probeExtended: false);
        var cached = sw.ElapsedMilliseconds;

        var process = Process.GetCurrentProcess();
        Console.WriteLine($"首次枚举(含能力探测): {cold}ms");
        Console.WriteLine($"仅重读亮度值:        {warm}ms");
        Console.WriteLine($"再次枚举(命中缓存):  {cached}ms");
        Console.WriteLine($"进程工作集:          {process.WorkingSet64 / 1024 / 1024}MB");
        Console.WriteLine($"私有内存:            {process.PrivateMemorySize64 / 1024 / 1024}MB");
    }
}
