using LuminaTray.App.Services;
using LuminaTray.Core.Services;
using Microsoft.UI.Xaml;

namespace LuminaTray.App;

public partial class App : Application
{
    private AppHost? _host;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            Log.Write($"未处理异常: {e.Exception}");
            Log.Flush();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Write($"AppDomain 异常: {e.ExceptionObject}");
            Log.Flush();
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Write($"未观察的任务异常: {e.Exception}");
            Log.Flush();
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Log.Write("=== Lumina Tray 启动 ===");
        _host = new AppHost();
        _host.Start(Environment.GetCommandLineArgs());
    }
}
