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

        // ------------------------------------------------------------ 常规

        var general = SettingsUi.Section(palette, Strings.T("sec_general"), Glyphs.Settings);

        general.Row(Strings.T("g_startup"), null,
            SettingsUi.Toggle(StartupRegistrar.IsEnabled(), enabled =>
            {
                StartupRegistrar.SetEnabled(enabled);
                context.Update(s => s.StartWithWindows = enabled);
                context.Save();
            }), glyph: Glyphs.Power);

        general.Row(Strings.T("g_bright_title"), Strings.T("g_bright_desc"),
            SettingsUi.Toggle(settings.RestoreBrightnessOnStartup, value =>
            {
                context.Update(s => s.RestoreBrightnessOnStartup = value);
                context.Save();
            }), glyph: Glyphs.Brightness);

        general.Row(Strings.T("g_lock_title"), Strings.T("g_lock_desc"),
            SettingsUi.Toggle(settings.DisableOnLockScreen, value =>
            {
                context.Update(s => s.DisableOnLockScreen = value);
                context.Save();
            }), glyph: Glyphs.Lock);

        page.Children.Add(general.Root);

        // ------------------------------------------------------------ 个性化

        var appearance = SettingsUi.Section(palette, Strings.T("sec_appearance"), Glyphs.Color);

        var languageIndex = Array.FindIndex(Strings.Languages, item => item.Id == settings.Language);
        if (languageIndex < 0) languageIndex = 0;
        appearance.Row(Strings.T("g_language"), null,
            SettingsUi.Combo(Strings.Languages.Select(item => item.Name).ToArray(), languageIndex, index =>
            {
                var id = Strings.Languages[index].Id;
                context.Update(s => s.Language = id);
                context.Save();
                Strings.SetLanguage(id);
                context.AppearanceChanged();
            }), glyph: Glyphs.Globe);

        var themeItems = new[] { Strings.T("system_follow"), Strings.T("dark"), Strings.T("light") };
        var themeIndex = settings.Theme switch { "dark" => 1, "light" => 2, _ => 0 };
        appearance.Row(Strings.T("g_theme"), null,
            SettingsUi.Combo(themeItems, themeIndex, index =>
            {
                context.Update(s => s.Theme = index switch { 1 => "dark", 2 => "light", _ => "system" });
                context.Save();
                context.AppearanceChanged();
            }), glyph: Glyphs.Color);

        // 窗口背景材质：云母（Windows 11 的分层纯色）或亚克力（半透明模糊玻璃）。
        var backgroundItems = new[] { Strings.T("g_bg_acrylic"), Strings.T("g_bg_mica") };
        var backgroundIndex = settings.BackgroundMode == "acrylic" ? 0 : 1;
        appearance.Row(Strings.T("g_background"), Strings.T("g_background_desc"),
            SettingsUi.Combo(backgroundItems, backgroundIndex, index =>
            {
                context.Update(s => s.Background = index == 0 ? "acrylic" : "mica");
                context.Save();
                context.AppearanceChanged();
            }, 170), glyph: Glyphs.Window);

        // 自定义背景值：开着才提供两条背景参数（整块折叠，不是置灰），关着完全使用系统材质。
        var current = context.Settings;
        var parameters = new StackPanel();
        parameters.Children.Add(new TextBlock
        {
            Text = Strings.T("g_bg_params"),
            FontSize = 12,
            Foreground = UiKit.Brush(palette.TextSecondary),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(SettingsUi.CardPadding, 12, SettingsUi.CardPadding, 2),
        });
        parameters.Children.Add(SliderRow(palette, Strings.T("g_bg_opacity"), Strings.T("g_bg_opacity_desc"),
            current.BackgroundOpacity, value =>
            {
                context.Update(s => s.BackgroundOpacity = value);
                context.AppearanceChanged();
            }, Glyphs.View));
        parameters.Children.Add(SettingsUi.Divider(palette));
        parameters.Children.Add(SliderRow(palette, Strings.T("g_bg_luminosity"), Strings.T("g_bg_luminosity_desc"),
            current.BackgroundLuminosity, value =>
            {
                context.Update(s => s.BackgroundLuminosity = value);
                context.AppearanceChanged();
            }, Glyphs.Brightness));
        parameters.Visibility = current.BackgroundCustom ? Visibility.Visible : Visibility.Collapsed;

        var customToggle = SettingsUi.Toggle(current.BackgroundCustom, value =>
        {
            context.Update(s => s.BackgroundCustom = value);
            context.Save();
            parameters.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            context.AppearanceChanged();
        });

        var customBlock = new StackPanel();
        customBlock.Children.Add(RowUnder(palette, SettingsUi.Labels(palette, Strings.T("g_bg_custom"), Strings.T("g_bg_custom_desc")), customToggle, Glyphs.Sliders));
        customBlock.Children.Add(SettingsUi.Divider(palette));
        customBlock.Children.Add(parameters);
        appearance.Raw(customBlock);

        appearance.Row(Strings.T("g_tray_icon"), null, TrayIconPicker(context), glyph: Glyphs.IconSize);

        page.Children.Add(appearance.Root);

        // ------------------------------------------------------------ 使用情况（本分支不收集）

        var usage = SettingsUi.Section(palette, Strings.T("sec_usage"), Glyphs.Info);
        usage.Row(Strings.T("g_analytics"), Strings.T("g_telemetry_off"),
            SettingsUi.Pill(Strings.T("off"), palette.NavSelected, palette.TextSecondary), glyph: Glyphs.Diagnostic);
        page.Children.Add(usage.Root);

        // ------------------------------------------------------------ 疑难解答

        var troubleshooting = SettingsUi.Section(palette, Strings.T("g_troubleshooting"), Glyphs.Refresh);

        var detectRows = SettingsUi.SubList(
            SettingsUi.SubRow(palette, Strings.T("g_detect_ddc"), null,
                SettingsUi.Toggle(settings.EnableDdc, value =>
                {
                    context.Update(s => s.EnableDdc = value);
                    context.Monitors.EnableDdc = value;
                    context.Save();
                    context.RescanMonitors();
                })),
            SettingsUi.SubRow(palette, Strings.T("g_detect_wmi"), null,
                SettingsUi.Toggle(settings.EnableWmi, value =>
                {
                    context.Update(s => s.EnableWmi = value);
                    context.Monitors.EnableWmi = value;
                    context.Save();
                    context.RescanMonitors();
                })),
            SettingsUi.SubRow(palette, Strings.T("g_detect_extended"), null,
                SettingsUi.Toggle(settings.EnableExtendedFeatures, value =>
                {
                    context.Update(s => s.EnableExtendedFeatures = value);
                    context.Monitors.EnableExtended = value;
                    context.Save();
                    context.RescanMonitors();
                })));

        troubleshooting.Row(Strings.T("g_detect_title"), Strings.T("g_detect_desc"), expandable: detectRows, glyph: Glyphs.Diagnostic);

        troubleshooting.Row(Strings.T("g_autoapply_title"), Strings.T("g_autoapply_desc"),
            SettingsUi.Toggle(settings.AutoApplyOnDisplayChange, value =>
            {
                context.Update(s => s.AutoApplyOnDisplayChange = value);
                context.Save();
            }), glyph: Glyphs.Refresh);

        troubleshooting.Row(Strings.T("g_reset_title"), Strings.T("g_reset_desc"),
            SettingsUi.LinkButton(Strings.T("g_reset_button"), () =>
            {
                context.ResetSettings();
                context.RefreshPage();
            }), glyph: Glyphs.Delete);

        page.Children.Add(troubleshooting.Root);

        return page;
    }

    /// <summary>带两条参数的滑块行：图标 + 标题 / 说明 + 「数值 + 滑块」。</summary>
    private static Grid SliderRow(Palette palette, string title, string description, int value,
        Action<int> changed, string glyph)
    {
        var side = SettingsUi.Slider(value, 0, 100, next => changed((int)next),
            format: v => $"{Math.Round(v):0}%");
        return RowUnder(palette, SettingsUi.Labels(palette, title, description), side, glyph);
    }

    /// <summary>普通行骨架：可选图标 + 左右两列，内边距与 SettingsCard.Row 一致。</summary>
    private static Grid RowUnder(Palette palette, FrameworkElement left, FrameworkElement right, string? glyph = null)
    {
        var grid = new Grid
        {
            Padding = new Thickness(SettingsUi.CardPadding, 10, SettingsUi.CardPadding, 10),
            ColumnSpacing = 12,
        };

        var column = 0;
        if (!string.IsNullOrEmpty(glyph))
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = UiKit.Glyph(glyph!, 16, palette.TextSecondary);
            Grid.SetColumn(icon, column);
            grid.Children.Add(icon);
            column++;
        }

        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        left.VerticalAlignment = VerticalAlignment.Center;
        right.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(left, column);
        Grid.SetColumn(right, column + 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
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
        var tiles = new List<(string Id, Border Tile)>();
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
            tiles.Add((id, tile));
            tile.Tapped += (_, _) =>
            {
                context.Update(s => s.TrayIcon = id);
                context.Save();
                context.AppearanceChanged();

                // 只就地改选中样式。不能重建页面——那会让所有 ToggleSwitch 重新创建，
                // 初始赋值会各播一次「打开」动画，看起来像开关被重新打开了一遍。
                foreach (var (styleId, item) in tiles)
                {
                    var isActive = styleId == id;
                    item.Background = UiKit.Brush(isActive ? palette.NavSelected : palette.CardSolid);
                    item.BorderBrush = UiKit.Brush(isActive ? palette.Accent : palette.CardStroke);
                }
            };
            panel.Children.Add(tile);
        }

        return panel;
    }
}
