using LuminaTray.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LuminaTray.App.Views.Settings;

internal static class MonitorsPage
{
    public static UIElement Build(SettingsContext context)
    {
        var palette = context.Palette;
        var settings = context.Settings;
        var page = SettingsUi.Page();
        var monitors = context.Monitors.GetAllSnapshots();

        // ------------------------------------------------------------ 所有显示器

        page.Children.Add(SettingsUi.SectionTitle(Strings.T("m_all"), palette));

        if (monitors.Count == 0)
        {
            page.Children.Add(SettingsUi.Card(SettingsUi.Body(Strings.T("m_no_displays"), palette), palette));
        }
        else
        {
            foreach (var monitor in monitors) page.Children.Add(MonitorCard(monitor, palette));
        }

        // ------------------------------------------------------------ 亮度更新速度

        var rateValues = new[] { 100, 250, 500, 1000, 2000 };
        var rateLabels = new[]
        {
            Strings.T("m_rate_0"), Strings.T("m_rate_1"), Strings.T("m_rate_2"),
            Strings.T("m_rate_3"), Strings.T("m_rate_4"),
        };
        var current = context.Monitors.Writer.DebounceMs;
        var rateIndex = 0;
        for (var i = 0; i < rateValues.Length; i++)
        {
            if (Math.Abs(rateValues[i] - current) < rateValues[i] * 0.35) { rateIndex = i; break; }
        }

        page.Children.Add(SettingsUi.Row(palette, Strings.T("m_rate_title"), Strings.T("m_rate_desc"),
            SettingsUi.Combo(palette, rateLabels, rateIndex, index =>
            {
                context.Monitors.Writer.DebounceMs = rateValues[index];
                context.Update(s => s.WriteCoalesceMs = rateValues[index]);
                context.Save();
            })));

        // ------------------------------------------------------------ 隐藏显示器

        var hideRows = new StackPanel { Spacing = 0 };
        foreach (var monitor in monitors)
        {
            var option = context.OptionsOf(monitor.Id);
            hideRows.Children.Add(SettingsUi.SubRow(palette, DisplayName(monitor), null,
                SettingsUi.Toggle(option.Visible, palette, value =>
                {
                    option.Visible = value;
                    context.Save();
                    context.RefreshPage();
                })));
        }
        page.Children.Add(SettingsUi.Row(palette, Strings.T("m_hide_title"), Strings.T("m_hide_desc"),
            control: null, expandable: hideRows));

        page.Children.Add(SettingsUi.Row(palette, Strings.T("m_hide_internal_title"), Strings.T("m_hide_internal_desc"),
            SettingsUi.Toggle(settings.HideInactiveInternal, palette, value =>
            {
                context.Update(s => s.HideInactiveInternal = value);
                context.Monitors.HideInactiveInternal = value;
                context.Save();
            })));

        // ------------------------------------------------------------ 重命名

        var renameRows = new StackPanel { Spacing = 0 };
        foreach (var monitor in monitors)
        {
            var option = context.OptionsOf(monitor.Id);
            renameRows.Children.Add(SettingsUi.SubRow(palette, DisplayName(monitor), null,
                SettingsUi.Input(palette, option.Name ?? string.Empty, Strings.T("m_enter_name"), text =>
                {
                    var trimmed = text.Trim();
                    option.Name = string.IsNullOrEmpty(trimmed) ? null : trimmed;
                    context.Save();
                    context.RefreshPage();
                })));
        }
        page.Children.Add(SettingsUi.Row(palette, Strings.T("m_rename_title"), Strings.T("m_rename_desc"),
            control: null, expandable: renameRows));

        // ------------------------------------------------------------ 重新排序

        var reorderRows = new StackPanel { Spacing = 0 };
        for (var i = 0; i < monitors.Count; i++)
        {
            var monitor = monitors[i];
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            buttons.Children.Add(SettingsUi.IconAction(Glyphs.Up, "上移", palette,
                () => Move(context, monitor.Id, -1), 28));
            buttons.Children.Add(SettingsUi.IconAction(Glyphs.Down, "下移", palette,
                () => Move(context, monitor.Id, 1), 28));

            reorderRows.Children.Add(SettingsUi.SubRow(palette, $"{i + 1}. {DisplayName(monitor)}", null, buttons));
        }
        page.Children.Add(SettingsUi.Row(palette, Strings.T("m_reorder_title"), Strings.T("m_reorder_desc"),
            control: null, expandable: reorderRows));

        // ------------------------------------------------------------ 伽马 / SDR（未实现）

        page.Children.Add(SettingsUi.Row(palette, Strings.T("m_gamma_title"), Strings.T("m_gamma_desc"),
            control: null,
            expandable: SettingsUi.Body(Strings.T("m_gamma_unsupported"), palette)));

        page.Children.Add(SettingsUi.Row(palette, Strings.T("m_extend_title"), Strings.T("m_extend_desc"),
            control: null,
            expandable: SettingsUi.Body(Strings.T("m_gamma_unsupported"), palette)));

        page.Children.Add(SettingsUi.Row(palette, Strings.T("m_sdr_title"), Strings.T("m_sdr_desc"),
            control: null,
            expandable: SettingsUi.Body(Strings.T("m_hdr_unsupported"), palette)));

        // ------------------------------------------------------------ 平衡亮度

        page.Children.Add(SettingsUi.SectionTitle(Strings.T("m_normalize_title"), palette));
        page.Children.Add(SettingsUi.Body(Strings.T("m_normalize_desc"), palette));

        foreach (var monitor in monitors)
        {
            var option = context.OptionsOf(monitor.Id);
            var minBox = SettingsUi.Number(palette, option.BrightnessMin ?? monitor.BrightnessMin,
                monitor.BrightnessMin, monitor.BrightnessMax, value =>
                {
                    option.BrightnessMin = (int)Math.Round(value);
                    context.Save();
                }, 90);
            var maxBox = SettingsUi.Number(palette, option.BrightnessMax ?? monitor.BrightnessMax,
                monitor.BrightnessMin, monitor.BrightnessMax, value =>
                {
                    option.BrightnessMax = (int)Math.Round(value);
                    context.Save();
                }, 90);

            var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            controls.Children.Add(minBox);
            controls.Children.Add(maxBox);

            page.Children.Add(SettingsUi.Row(palette, DisplayName(monitor),
                $"{Strings.T("m_min")} / {Strings.T("m_max")}  {monitor.BrightnessMin}–{monitor.BrightnessMax}",
                controls));
        }

        return page;
    }

    private static void Move(SettingsContext context, string monitorId, int delta)
    {
        var ordered = context.Monitors.GetAllSnapshots().Select(item => item.Id).ToList();
        var index = ordered.FindIndex(id => string.Equals(id, monitorId, StringComparison.OrdinalIgnoreCase));
        var target = index + delta;
        if (index < 0 || target < 0 || target >= ordered.Count) return;

        (ordered[index], ordered[target]) = (ordered[target], ordered[index]);
        for (var i = 0; i < ordered.Count; i++)
        {
            context.OptionsOf(ordered[i]).Order = i;
        }
        context.Update(s => s.MonitorOrder = new List<string>(ordered));
        context.Save();
        context.RefreshPage();
    }

    private static string DisplayName(MonitorSnapshot monitor) =>
        string.IsNullOrWhiteSpace(monitor.FriendlyName) ? monitor.DeviceName : monitor.FriendlyName;

    private static Border MonitorCard(MonitorSnapshot monitor, Palette palette)
    {
        var stack = new StackPanel { Spacing = 6 };

        var header = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 0, 4) };
        header.Children.Add(new TextBlock
        {
            Text = DisplayName(monitor),
            FontSize = 14,
            Foreground = UiKit.Brush(palette.TextPrimary),
        });
        header.Children.Add(new TextBlock
        {
            Text = $"{monitor.Width} × {monitor.Height}  ·  #{monitor.Number}" +
                   (monitor.IsPrimary ? "  ·  主显示器" : string.Empty),
            FontSize = 11.5,
            Foreground = UiKit.Brush(palette.TextSecondary),
        });
        stack.Children.Add(header);

        stack.Children.Add(DetailRow(palette, Strings.T("m_details_internal"), monitor.Id, null));
        stack.Children.Add(DetailRow(palette, Strings.T("m_details_comm"), Communication(monitor),
            monitor.UsesWmi ? Strings.T("wmi_panel") : null));
        stack.Children.Add(DetailRow(palette, Strings.T("m_details_brightness"),
            monitor.SupportsBrightness ? $"{monitor.Brightness}" : Strings.T("not_supported"), null));
        stack.Children.Add(DetailRow(palette, Strings.T("m_details_max"),
            $"{monitor.BrightnessMax}", null));

        if (!string.IsNullOrEmpty(monitor.Error))
        {
            stack.Children.Add(new TextBlock
            {
                Text = monitor.Error,
                FontSize = 11,
                Foreground = UiKit.Brush(palette.TextSecondary),
                TextWrapping = TextWrapping.Wrap,
            });
        }

        return SettingsUi.Card(stack, palette);
    }

    private static string Communication(MonitorSnapshot monitor)
    {
        if (!monitor.SupportsBrightness) return Strings.T("not_supported");
        if (monitor.UsesWmi) return "WMI";
        return monitor.ExtendedProbed ? "DDC/CI" : "DDC/CI";
    }

    private static Grid DetailRow(Palette palette, string label, string value, string? tag)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var caption = new TextBlock
        {
            Text = label,
            FontSize = 12,
            Foreground = UiKit.Brush(palette.TextSecondary),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(caption, 0);
        grid.Children.Add(caption);

        var content = new TextBlock
        {
            Text = value,
            FontSize = 12.5,
            Foreground = UiKit.Brush(palette.TextPrimary),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(content, 1);
        grid.Children.Add(content);

        if (tag is not null)
        {
            var pill = SettingsUi.Pill(tag, palette.NavSelected, palette.TextSecondary);
            Grid.SetColumn(pill, 2);
            grid.Children.Add(pill);
        }

        return grid;
    }
}
