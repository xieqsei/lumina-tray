using LuminaTray.Core.Models;
using Microsoft.UI.Xaml;

namespace LuminaTray.App.Views.Settings;

internal static class FeaturesPage
{
    public static UIElement Build(SettingsContext context)
    {
        var palette = context.Palette;
        var settings = context.Settings;
        var page = SettingsUi.Page();

        page.Children.Add(SettingsUi.Body(Strings.T("f_desc"), palette));

        var monitors = context.Monitors.GetAllSnapshots();
        if (monitors.Count == 0)
        {
            page.Children.Add(SettingsUi.Card(palette).Note(Strings.T("m_no_displays")).Root);
        }

        foreach (var monitor in monitors) page.Children.Add(MonitorSection(context, monitor).Root);

        // ------------------------------------------------------------ 行为

        var behavior = SettingsUi.Section(palette, Strings.T("sec_behavior"), Glyphs.Sliders);

        behavior.Row(Strings.T("f_check_title"), Strings.T("f_check_desc"),
            SettingsUi.Toggle(settings.CheckCurrentValues, value =>
            {
                context.Update(s => s.CheckCurrentValues = value);
                context.Save();
            }), glyph: Glyphs.Diagnostic);

        var powerItems = new[]
        {
            $"{Strings.T("f_power_standby")} (4)",
            $"{Strings.T("f_power_off")} (5)",
            $"{Strings.T("f_power_compat")} (4 & 5)",
        };
        var powerIndex = settings.PowerOffValue switch { 5 => 1, 6 => 2, _ => 0 };

        behavior.Row(Strings.T("f_power_title"), Strings.T("f_power_desc"),
            SettingsUi.Combo(powerItems, powerIndex, index =>
            {
                context.Update(s => s.PowerOffValue = index switch { 1 => 5, 2 => 6, _ => 4 });
                context.Save();
            }),
            expandable: SettingsUi.Body($"⚠️ {Strings.T("f_power_warning")}", palette), glyph: Glyphs.Power);

        behavior.Row(Strings.T("f_vcp_list_title"), Strings.T("f_vcp_list_desc"),
            expandable: SettingsUi.Body(Strings.T("f_vcp_list_desc"), palette), glyph: Glyphs.Info);

        page.Children.Add(behavior.Root);

        // 首次进入本页时补一次扩展能力探测，否则对比度/音量会一直显示「不支持」
        if (monitors.Any(monitor => !monitor.ExtendedProbed)) context.RescanMonitors();

        return page;
    }

    /// <summary>每台显示器一张分区卡片：亮度 / 对比度 / 音量 / 禁用 DDC/CI。</summary>
    private static SettingsCard MonitorSection(SettingsContext context, MonitorSnapshot monitor)
    {
        var palette = context.Palette;
        var option = context.OptionsOf(monitor.Id);
        var card = SettingsUi.Section(palette, DisplayName(monitor), Glyphs.Monitor);

        var supported = monitor.SupportsBrightness || monitor.SupportsContrast
                        || monitor.SupportsVolume || monitor.SupportsInput;
        if (!supported) card.Note(Strings.T("f_unsupported"));

        if (supported)
        {
            card.Row(Strings.T("brightness"), Strings.T("f_brightness_desc"),
                FeatureControl(SettingsUi.Toggle(option.Brightness, value =>
                {
                    option.Brightness = value;
                    context.Save();
                    context.RefreshPage();
                }), monitor.SupportsBrightness), glyph: Glyphs.Brightness);

            card.Row(Strings.T("contrast"), Describe(Strings.T("f_contrast_desc"), monitor.SupportsContrast),
                FeatureControl(SettingsUi.Toggle(option.Contrast && monitor.SupportsContrast, value =>
                {
                    option.Contrast = value;
                    context.Save();
                    context.RefreshPage();
                }), monitor.SupportsContrast), glyph: Glyphs.Contrast);

            card.Row(Strings.T("volume"), Describe(Strings.T("f_volume_desc"), monitor.SupportsVolume),
                FeatureControl(SettingsUi.Toggle(option.Volume && monitor.SupportsVolume, value =>
                {
                    option.Volume = value;
                    context.Save();
                    context.RefreshPage();
                }), monitor.SupportsVolume), glyph: Glyphs.Volume);

            // 输入源：显示器能读到 0x60 就允许切换
            if (monitor.SupportsInput)
            {
                var inputs = InputOptions(monitor);
                var current = Math.Max(0, inputs.FindIndex(item => item.Value == monitor.InputSource));
                card.Row(Strings.T("f_input_title"), Strings.T("f_input_desc"),
                    SettingsUi.Combo(inputs.Select(item => item.Label).ToArray(), current, index =>
                    {
                        context.Monitors.SetInputSource(monitor.Id, inputs[index].Value);
                    }), glyph: Glyphs.View);
            }
        }

        // 「禁用 DDC/CI」必须常驻显示：它恰恰是上面几项变成「不支持」的原因，
        // 一旦跟着整卡变成「不支持」而隐藏，用户就再也没有入口把它关回来。
        // （Twinkle Tray 也是这个做法：功能行按探测结果显示，启用状态单独存，两者不互相影响。）
        card.Row(Strings.T("f_block_title"), Strings.T("f_block_desc"),
            FeatureControl(SettingsUi.Toggle(option.DdcDisabled, value =>
            {
                option.DdcDisabled = value;
                context.Save();
                context.RescanMonitors();
            }), !monitor.UsesWmi), glyph: Glyphs.Info);

        // 显示器自己报告支持的 VCP 代码，可展开查看，便于排查某功能为什么不可用
        if (!string.IsNullOrWhiteSpace(monitor.VcpCodes))
        {
            card.Row(Strings.T("f_vcp_list_title"), Strings.T("f_vcp_list_desc"),
                expandable: SettingsUi.Body(FormatVcpCodes(monitor.VcpCodes!), palette), glyph: Glyphs.Info);
        }

        return card;
    }

    /// <summary>把 "10 12 60 62 D6" 排成一行一个的代码表，并附上常见代码的名称。</summary>
    private static string FormatVcpCodes(string codes)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["10"] = Strings.T("brightness"),
            ["12"] = Strings.T("contrast"),
            ["60"] = Strings.IsChinese ? "输入源" : "Input source",
            ["62"] = Strings.T("volume"),
            ["D6"] = Strings.T("f_power_title"),
            ["6F"] = Strings.IsChinese ? "显示器电源模式" : "Display power mode",
        };

        var lines = new List<string>();
        foreach (var code in codes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            lines.Add(names.TryGetValue(code, out var name)
                ? $"0x{code.ToUpperInvariant()} · {name}"
                : $"0x{code.ToUpperInvariant()}");
        }
        return string.Join("\n", lines);
    }

    private static string DisplayName(MonitorSnapshot monitor) =>
        string.IsNullOrWhiteSpace(monitor.FriendlyName) ? monitor.DeviceName : monitor.FriendlyName;

    /// <summary>VCP 0x60 的标准输入源名称（值即 DDC 规定的输入编号）。</summary>
    private static readonly Dictionary<int, string> InputSourceNames = new()
    {
        [1] = "VGA-1", [2] = "VGA-2", [3] = "DVI-1", [4] = "DVI-2",
        [5] = "Composite-1", [6] = "Composite-2", [7] = "S-Video-1", [8] = "S-Video-2",
        [9] = "Tuner-1", [10] = "Tuner-2",
        [11] = "Component-1", [12] = "Component-2", [13] = "Component-3",
        [15] = "DisplayPort-1", [16] = "DisplayPort-2", [17] = "HDMI-1", [18] = "HDMI-2",
    };

    /// <summary>
    /// 下拉里列出哪些输入：优先用显示器自己报告的可选值，没报告就退回常见接口。
    /// 当前值必须进列表，否则下拉框选不中。
    /// </summary>
    private static List<(int Value, string Label)> InputOptions(MonitorSnapshot monitor)
    {
        var values = new List<int>();
        if (!string.IsNullOrWhiteSpace(monitor.InputSources))
        {
            foreach (var token in monitor.InputSources!.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(token, out var value) && value > 0) values.Add(value);
            }
        }

        if (values.Count == 0) values.AddRange(new[] { 3, 4, 15, 16, 17, 18 });
        if (monitor.InputSource > 0 && !values.Contains(monitor.InputSource)) values.Add(monitor.InputSource);

        return values
            .Select(value => (value, InputSourceNames.TryGetValue(value, out var name)
                ? name
                : $"{Strings.T("f_input_unknown")} {value}"))
            .ToList();
    }

    /// <summary>说明文字；不支持时在末尾追加提示。</summary>
    private static string Describe(string description, bool supported) =>
        supported ? description : $"{description} {Strings.T("not_supported")}";

    /// <summary>不支持的功能置灰且不可交互。</summary>
    private static FrameworkElement FeatureControl(FrameworkElement control, bool supported)
    {
        control.IsHitTestVisible = supported;
        control.Opacity = supported ? 1 : 0.45;
        return control;
    }
}
