using LuminaTray.App.Services;
using LuminaTray.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace LuminaTray.App.Views.Settings;

internal static class GeneralPage
{
    public static UIElement Build(SettingsContext context)
    {
        var settings = context.Settings;
        var palette = context.Palette;
        var page = SettingsUi.Page();

        page.Children.Add(SettingsUi.Row(palette, Strings.T("g_startup"), null,
            SettingsUi.Toggle(StartupRegistrar.IsEnabled(), palette, enabled =>
            {
                StartupRegistrar.SetEnabled(enabled);
                context.Update(s => s.StartWithWindows = enabled);
                context.Save();
            })));

        page.Children.Add(SettingsUi.Row(palette, Strings.T("g_bright_title"), Strings.T("g_bright_desc"),
            SettingsUi.Toggle(settings.RestoreBrightnessOnStartup, palette, value =>
            {
                context.Update(s => s.RestoreBrightnessOnStartup = value);
                context.Save();
            })));

        page.Children.Add(SettingsUi.Row(palette, Strings.T("g_lock_title"), Strings.T("g_lock_desc"),
            SettingsUi.Toggle(settings.DisableOnLockScreen, palette, value =>
            {
                context.Update(s => s.DisableOnLockScreen = value);
                context.Save();
            })));

        // ------------------------------------------------------------ 语言

        var languageIndex = Array.FindIndex(Strings.Languages, item => item.Id == settings.Language);
        if (languageIndex < 0) languageIndex = 0;
        page.Children.Add(SettingsUi.Row(palette, Strings.T("g_language"), null,
            SettingsUi.Combo(palette, Strings.Languages.Select(item => item.Name).ToArray(), languageIndex, index =>
            {
                var id = Strings.Languages[index].Id;
                context.Update(s => s.Language = id);
                context.Save();
                Strings.SetLanguage(id);
                context.AppearanceChanged();
            })));

        // ------------------------------------------------------------ 主题

        var themeItems = new[] { Strings.T("system_follow"), Strings.T("dark"), Strings.T("light") };
        var themeIndex = settings.Theme switch { "dark" => 1, "light" => 2, _ => 0 };
        page.Children.Add(SettingsUi.Row(palette, Strings.T("g_theme"), null,
            SettingsUi.Combo(palette, themeItems, themeIndex, index =>
            {
                context.Update(s => s.Theme = index switch { 1 => "dark", 2 => "light", _ => "system" });
                context.Save();
                context.AppearanceChanged();
            })));

        // ------------------------------------------------------------ 背景

        // 窗口背景材质：默认云母（Windows 11 的分层纯色），可切换为亚克力（半透明模糊玻璃）。
        var backgroundItems = new[] { Strings.T("g_bg_acrylic"), Strings.T("g_bg_mica") };
        var backgroundIndex = settings.BackgroundMode == "acrylic" ? 0 : 1;
        page.Children.Add(SettingsUi.Row(palette,
            title: Strings.T("g_background"),
            description: Strings.T("g_background_desc"),
            control: SettingsUi.Combo(palette, backgroundItems, backgroundIndex, index =>
            {
                context.Update(s => s.Background = index == 0 ? "acrylic" : "mica");
                context.Save();
                context.AppearanceChanged();
            }, 170)));

        // ------------------------------------------------------------ 托盘图标

        page.Children.Add(SettingsUi.Row(palette, Strings.T("g_tray_icon"), null, TrayIconPicker(context)));

        // ------------------------------------------------------------ 分析（本分支不收集）

        page.Children.Add(SettingsUi.Row(palette, Strings.T("g_analytics"), Strings.T("g_telemetry_off"),
            SettingsUi.Pill(Strings.T("off"), palette.NavSelected, palette.TextSecondary)));

        // ------------------------------------------------------------ 疑难解答

        page.Children.Add(SettingsUi.SectionTitle(Strings.T("g_troubleshooting"), palette));

        var detectRows = SettingsUi.SubList(
            SettingsUi.SubRow(palette, Strings.T("g_detect_ddc"), null,
                SettingsUi.Toggle(settings.EnableDdc, palette, value =>
                {
                    context.Update(s => s.EnableDdc = value);
                    context.Monitors.EnableDdc = value;
                    context.Save();
                    context.RescanMonitors();
                })),
            SettingsUi.SubRow(palette, Strings.T("g_detect_wmi"), null,
                SettingsUi.Toggle(settings.EnableWmi, palette, value =>
                {
                    context.Update(s => s.EnableWmi = value);
                    context.Monitors.EnableWmi = value;
                    context.Save();
                    context.RescanMonitors();
                })),
            SettingsUi.SubRow(palette, Strings.T("g_detect_extended"), null,
                SettingsUi.Toggle(settings.EnableExtendedFeatures, palette, value =>
                {
                    context.Update(s => s.EnableExtendedFeatures = value);
                    context.Monitors.EnableExtended = value;
                    context.Save();
                    context.RescanMonitors();
                })));

        page.Children.Add(SettingsUi.Row(palette, Strings.T("g_detect_title"), Strings.T("g_detect_desc"),
            control: null, expandable: detectRows));

        page.Children.Add(SettingsUi.Row(palette, Strings.T("g_autoapply_title"), Strings.T("g_autoapply_desc"),
            SettingsUi.Toggle(settings.AutoApplyOnDisplayChange, palette, value =>
            {
                context.Update(s => s.AutoApplyOnDisplayChange = value);
                context.Save();
            })));

        page.Children.Add(SettingsUi.Row(palette, Strings.T("g_reset_title"), Strings.T("g_reset_desc"),
            SettingsUi.LinkButton(Strings.T("g_reset_button"), palette, () =>
            {
                context.ResetSettings();
                context.RefreshPage();
            })));

        return page;
    }

    private static FrameworkElement TrayIconPicker(SettingsContext context)
    {
        var palette = context.Palette;
        var settings = context.Settings;
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var styles = new[]
        {
            ("sun", "太阳", "sun"),
            ("outline", "线框", "outline"),
            ("badge", "徽章", "badge"),
        };

        var dark = WindowFx.IsDarkTheme(settings.Theme);
        foreach (var (id, label, asset) in styles)
        {
            var active = string.Equals(settings.TrayIcon, id, StringComparison.OrdinalIgnoreCase);

            var image = new Image { Width = 20, Height = 20 };
            try
            {
                var file = Path.Combine(AppContext.BaseDirectory, "Assets", $"tray-{asset}-{(dark ? "light" : "dark")}.png");
                if (!File.Exists(file)) file = Path.Combine(AppContext.BaseDirectory, "Assets", $"tray-{asset}.png");
                if (File.Exists(file))
                {
                    image.Source = new BitmapImage(new Uri(file));
                }
                else
                {
                    image.Source = null;
                }
            }
            catch (Exception ex)
            {
                Log.Write($"图标预览失败: {ex.Message}");
            }

            var tile = new Border
            {
                Width = 56,
                Height = 44,
                CornerRadius = new CornerRadius(5),
                Background = UiKit.Brush(active ? palette.NavSelected : palette.CardSolid),
                BorderBrush = UiKit.Brush(active ? palette.Accent : palette.CardStroke),
                BorderThickness = new Thickness(1),
                Child = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children = { image },
                },
            };
            ToolTipService.SetToolTip(tile, label);
            tile.Tapped += (_, _) =>
            {
                context.Update(s => s.TrayIcon = id);
                context.Save();
                context.AppearanceChanged();
            };
            panel.Children.Add(tile);
        }

        return panel;
    }
}
