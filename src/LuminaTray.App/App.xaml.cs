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
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Log.Write("=== Lumina Tray 启动 ===");
        _host = new AppHost();
        _host.Start(Environment.GetCommandLineArgs());
    }
}
