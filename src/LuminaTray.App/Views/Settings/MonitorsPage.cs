using LuminaTray.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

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
        // 每台显示器一张卡，横向两列排布；卡片直接展示全部信息，不再折叠。

        if (monitors.Count == 0)
        {
            page.Children.Add(SettingsUi.Card(palette).Note(Strings.T("m_no_displays")).Root);
        }
        else
        {
            page.Children.Add(SettingsUi.SectionTitle(palette, Strings.T("m_all"), Glyphs.Monitor));
            page.Children.Add(MonitorGrid(monitors, palette));
        }

        // ------------------------------------------------------------ 显示行为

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

        var behavior = SettingsUi.Section(palette, Strings.T("sec_display_behavior"), Glyphs.Sliders);

        behavior.Row(Strings.T("m_rate_title"), Strings.T("m_rate_desc"),
            SettingsUi.Combo(rateLabels, rateIndex, index =>
            {
                context.Monitors.Writer.DebounceMs = rateValues[index];
                context.Update(s => s.WriteCoalesceMs = rateValues[index]);
                context.Save();
            }), glyph: Glyphs.Sliders);

        var hideRows = new List<UIElement>();
        foreach (var monitor in monitors)
        {
            var option = context.OptionsOf(monitor.Id);
            hideRows.Add(SettingsUi.SubRow(palette, DisplayName(monitor), null,
                SettingsUi.Toggle(option.Visible, value =>
                {
                    option.Visible = value;
                    context.Save();
                    context.RefreshPage();
                })));
        }
        behavior.Row(Strings.T("m_hide_title"), Strings.T("m_hide_desc"),
            expandable: SettingsUi.SubList(hideRows.ToArray()), glyph: Glyphs.View);

        behavior.Row(Strings.T("m_hide_internal_title"), Strings.T("m_hide_internal_desc"),
            SettingsUi.Toggle(settings.HideInactiveInternal, value =>
            {
                context.Update(s => s.HideInactiveInternal = value);
                context.Monitors.HideInactiveInternal = value;
                context.Save();
            }), glyph: Glyphs.Monitor);

        var renameRows = new List<UIElement>();
        foreach (var monitor in monitors)
        {
            var option = context.OptionsOf(monitor.Id);
            renameRows.Add(SettingsUi.SubRow(palette, DisplayName(monitor), null,
                SettingsUi.Input(option.Name ?? string.Empty, Strings.T("m_enter_name"), text =>
                {
                    var trimmed = text.Trim();
                    option.Name = string.IsNullOrEmpty(trimmed) ? null : trimmed;
                    context.Save();
                    context.RefreshPage();
                })));
        }
        behavior.Row(Strings.T("m_rename_title"), Strings.T("m_rename_desc"),
            expandable: SettingsUi.SubList(renameRows.ToArray()), glyph: Glyphs.Edit);

        var reorderRows = new List<UIElement>();
        for (var i = 0; i < monitors.Count; i++)
        {
            var monitor = monitors[i];
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            buttons.Children.Add(SettingsUi.IconAction(Glyphs.Up, "上移", palette,
                () => Move(context, monitor.Id, -1), 28));
            buttons.Children.Add(SettingsUi.IconAction(Glyphs.Down, "下移", palette,
                () => Move(context, monitor.Id, 1), 28));

            reorderRows.Add(SettingsUi.SubRow(palette, $"{i + 1}. {DisplayName(monitor)}", null, buttons));
        }
        behavior.Row(Strings.T("m_reorder_title"), Strings.T("m_reorder_desc"),
            expandable: SettingsUi.SubList(reorderRows.ToArray()), glyph: Glyphs.Up);

        page.Children.Add(behavior.Root);

        // ------------------------------------------------------------ 平衡亮度

        var normalize = SettingsUi.Section(palette, Strings.T("m_normalize_title"), Glyphs.Brightness,
            Strings.T("m_normalize_desc"));

        foreach (var monitor in monitors)
        {
            var option = context.OptionsOf(monitor.Id);
            var minSlider = SettingsUi.Slider(option.BrightnessMin ?? monitor.BrightnessMin,
                monitor.BrightnessMin, monitor.BrightnessMax, value =>
                {
                    option.BrightnessMin = (int)Math.Round(value);
                    context.Save();
                }, 150);
            var maxSlider = SettingsUi.Slider(option.BrightnessMax ?? monitor.BrightnessMax,
                monitor.BrightnessMin, monitor.BrightnessMax, value =>
                {
                    option.BrightnessMax = (int)Math.Round(value);
                    context.Save();
                }, 150);

            var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            controls.Children.Add(minSlider);
            controls.Children.Add(maxSlider);

            normalize.Row(DisplayName(monitor),
                $"{Strings.T("m_min")} / {Strings.T("m_max")}  {monitor.BrightnessMin}–{monitor.BrightnessMax}",
                controls, glyph: Glyphs.Brightness);
        }

        page.Children.Add(normalize.Root);

        // ------------------------------------------------------------ 尚未实现

        var unimplemented = SettingsUi.Section(palette, Strings.T("sec_unimplemented"), Glyphs.Info);

        unimplemented.Row(Strings.T("m_gamma_title"), Strings.T("m_gamma_desc"),
            expandable: SettingsUi.Body(Strings.T("m_gamma_unsupported"), palette), glyph: Glyphs.Info);

        unimplemented.Row(Strings.T("m_extend_title"), Strings.T("m_extend_desc"),
            expandable: SettingsUi.Body(Strings.T("m_gamma_unsupported"), palette), glyph: Glyphs.Info);

        unimplemented.Row(Strings.T("m_sdr_title"), Strings.T("m_sdr_desc"),
            expandable: SettingsUi.Body(Strings.T("m_hdr_unsupported"), palette), glyph: Glyphs.Info);

        page.Children.Add(unimplemented.Root);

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

    /// <summary>显示器卡片网格：一行最多 8 张（数量不足时按实际数量分列），超出自动换行。</summary>
    private static Grid MonitorGrid(IReadOnlyList<MonitorSnapshot> monitors, Palette palette)
    {
        const int maxPerRow = 8;
        var columns = Math.Min(monitors.Count, maxPerRow);

        // 下边距与其他卡片一致（卡片之间一律 12）
        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 12, Margin = new Thickness(0, 0, 0, 12) };
        for (var c = 0; c < columns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var rows = (monitors.Count + columns - 1) / columns;
        for (var r = 0; r < rows; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (var i = 0; i < monitors.Count; i++)
        {
            var card = MonitorCard(monitors[i], palette);
            Grid.SetRow(card, i / columns);
            Grid.SetColumn(card, i % columns);
            grid.Children.Add(card);
        }

        return grid;
    }

    /// <summary>单台显示器卡片：名称 / 分辨率摘要 + 分隔线 + 详情行。</summary>
    private static Border MonitorCard(MonitorSnapshot monitor, Palette palette)
    {
        var stack = new StackPanel { Spacing = 0 };

        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var icon = UiKit.Glyph(Glyphs.Monitor, 16, palette.TextSecondary);
        Grid.SetColumn(icon, 0);
        header.Children.Add(icon);

        var title = new TextBlock
        {
            Text = DisplayName(monitor),
            FontSize = 14,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = UiKit.Brush(palette.TextPrimary),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(title, 1);
        header.Children.Add(title);
        stack.Children.Add(header);

        var summary = $"{monitor.Width} × {monitor.Height}  ·  #{monitor.Number}";
        if (monitor.IsPrimary) summary += $"  ·  {Strings.T("m_primary")}";
        stack.Children.Add(new TextBlock
        {
            Text = summary,
            FontSize = 12,
            Foreground = UiKit.Brush(palette.TextSecondary),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
        });

        stack.Children.Add(new Border
        {
            Height = 1,
            Background = UiKit.Brush(palette.Divider),
            Margin = new Thickness(0, 10, 0, 10),
        });

        var details = new StackPanel { Spacing = 6 };
        details.Children.Add(DetailRow(palette, Strings.T("m_details_internal"), monitor.Id));
        details.Children.Add(DetailRow(palette, Strings.T("m_details_comm"), Communication(monitor),
            monitor.UsesWmi ? Strings.T("wmi_panel") : null));
        details.Children.Add(DetailRow(palette, Strings.T("m_details_brightness"),
            monitor.SupportsBrightness ? $"{monitor.Brightness}" : Strings.T("not_supported")));
        details.Children.Add(DetailRow(palette, Strings.T("m_details_max"), $"{monitor.BrightnessMax}"));

        if (!string.IsNullOrEmpty(monitor.Error))
        {
            details.Children.Add(new TextBlock
            {
                Text = monitor.Error,
                FontSize = 12,
                Foreground = UiKit.Brush(palette.TextSecondary),
                TextWrapping = TextWrapping.Wrap,
            });
        }

        stack.Children.Add(details);

        return new Border
        {
            Background = UiKit.Brush(palette.CardBackground),
            BorderBrush = UiKit.Brush(palette.CardStroke),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16),
            Child = stack,
        };
    }

    /// <summary>详情行：左侧标签（次要色）、右侧值（主色），可选附带标签。</summary>
    private static Grid DetailRow(Palette palette, string label, string value, string? tag = null)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new TextBlock
        {
            Text = label,
            FontSize = 12.5,
            Foreground = UiKit.Brush(palette.TextSecondary),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(text, 0);
        grid.Children.Add(text);

        var content = DetailValue(palette, value, tag);
        Grid.SetColumn(content, 1);
        grid.Children.Add(content);
        return grid;
    }

    private static string Communication(MonitorSnapshot monitor)
    {
        if (!monitor.SupportsBrightness) return Strings.T("not_supported");
        if (monitor.UsesGamma) return Strings.T("software_dimming");
        return monitor.UsesWmi ? "WMI" : "DDC/CI";
    }

    /// <summary>详情行的值：右对齐文本，可选附带标签。</summary>
    private static FrameworkElement DetailValue(Palette palette, string value, string? tag = null)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        panel.Children.Add(new TextBlock
        {
            Text = value,
            FontSize = 12.5,
            Foreground = UiKit.Brush(palette.TextPrimary),
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (tag is not null)
        {
            panel.Children.Add(SettingsUi.Pill(tag, palette.NavSelected, palette.TextSecondary));
        }
        return panel;
    }
}
