using LuminaTray.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LuminaTray.App.Views.Settings;

internal static class FeaturesPage
{
    public static UIElement Build(SettingsContext context)
    {
        var palette = context.Palette;
        var settings = context.Settings;
        var page = SettingsUi.Page();

        page.Children.Add(SettingsUi.SectionTitle(Strings.T("f_title"), palette));
        page.Children.Add(SettingsUi.Body(Strings.T("f_desc"), palette));

        var monitors = context.Monitors.GetAllSnapshots();
        if (monitors.Count == 0)
        {
            page.Children.Add(SettingsUi.Card(SettingsUi.Body(Strings.T("m_no_displays"), palette), palette));
        }

        foreach (var monitor in monitors) page.Children.Add(MonitorFeaturesCard(context, monitor));

        // ------------------------------------------------------------ 检查当前值

        page.Children.Add(SettingsUi.Row(palette, Strings.T("f_check_title"), Strings.T("f_check_desc"),
            SettingsUi.Toggle(settings.CheckCurrentValues, palette, value =>
            {
                context.Update(s => s.CheckCurrentValues = value);
                context.Save();
            })));

        // ------------------------------------------------------------ 电源状态信号

        var powerItems = new[]
        {
            $"{Strings.T("f_power_standby")} (4)",
            $"{Strings.T("f_power_off")} (5)",
            $"{Strings.T("f_power_compat")} (4 & 5)",
        };
        var powerIndex = settings.PowerOffValue switch { 5 => 1, 6 => 2, _ => 0 };
        var powerNote = SettingsUi.Body($"⚠️ {Strings.T("f_power_warning")}", palette);

        page.Children.Add(SettingsUi.Row(palette, Strings.T("f_power_title"), Strings.T("f_power_desc"),
            SettingsUi.Combo(palette, powerItems, powerIndex, index =>
            {
                context.Update(s => s.PowerOffValue = index switch { 1 => 5, 2 => 6, _ => 4 });
                context.Save();
            }),
            expandable: powerNote));

        // ------------------------------------------------------------ VCP 列表（未实现）

        page.Children.Add(SettingsUi.Row(palette, Strings.T("f_vcp_list_title"), Strings.T("f_vcp_list_desc"),
            control: null,
            expandable: SettingsUi.Body(Strings.T("f_vcp_list_desc"), palette)));

        // 首次进入本页时补一次扩展能力探测，否则对比度/音量会一直显示「不支持」
        if (monitors.Any(monitor => !monitor.ExtendedProbed)) context.RescanMonitors();

        return page;
    }

    private static Border MonitorFeaturesCard(SettingsContext context, MonitorSnapshot monitor)
    {
        var palette = context.Palette;
        var option = context.OptionsOf(monitor.Id);

        var stack = new StackPanel { Spacing = 8 };

        var header = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(monitor.FriendlyName) ? monitor.DeviceName : monitor.FriendlyName,
            FontSize = 14,
            Foreground = UiKit.Brush(palette.TextPrimary),
        };
        stack.Children.Add(header);

        if (!monitor.SupportsBrightness && !monitor.SupportsContrast && !monitor.SupportsVolume)
        {
            stack.Children.Add(new TextBlock
            {
                Text = Strings.T("f_unsupported"),
                FontSize = 12,
                Foreground = UiKit.Brush(palette.TextSecondary),
                TextWrapping = TextWrapping.Wrap,
            });
            return SettingsUi.Card(stack, palette);
        }

        stack.Children.Add(FeatureRow(palette, Strings.T("brightness"), monitor.SupportsBrightness, option.Brightness, null,
            SettingsUi.Toggle(option.Brightness, palette, value =>
            {
                option.Brightness = value;
                context.Save();
                context.RefreshPage();
            }, showLabels: false)));

        stack.Children.Add(FeatureRow(palette, Strings.T("contrast"), monitor.SupportsContrast, option.Contrast,
            monitor.SupportsContrast ? null : Strings.T("not_supported"),
            SettingsUi.Toggle(option.Contrast && monitor.SupportsContrast, palette, value =>
            {
                option.Contrast = value;
                context.Save();
                context.RefreshPage();
            }, showLabels: false)));

        stack.Children.Add(FeatureRow(palette, Strings.T("volume"), monitor.SupportsVolume, option.Volume,
            monitor.SupportsVolume ? null : Strings.T("not_supported"),
            SettingsUi.Toggle(option.Volume && monitor.SupportsVolume, palette, value =>
            {
                option.Volume = value;
                context.Save();
                context.RefreshPage();
            }, showLabels: false)));

        stack.Children.Add(FeatureRow(palette, Strings.T("f_block_title"), true, !option.DdcDisabled, null,
            SettingsUi.Toggle(option.DdcDisabled, palette, value =>
            {
                option.DdcDisabled = value;
                context.Save();
                context.RescanMonitors();
            }, showLabels: false)));

        return SettingsUi.Card(stack, palette);
    }

    private static Grid FeatureRow(Palette palette, string title, bool supported, bool enabled,
        string? tag, FrameworkElement control)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        text.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13,
            Foreground = UiKit.Brush(supported ? palette.TextPrimary : palette.TextSecondary),
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (tag is not null) text.Children.Add(SettingsUi.Pill(tag, palette.NavSelected, palette.TextSecondary));

        Grid.SetColumn(text, 0);
        grid.Children.Add(text);

        control.IsHitTestVisible = supported;
        control.Opacity = supported ? 1 : 0.45;
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);

        return grid;
    }
}
