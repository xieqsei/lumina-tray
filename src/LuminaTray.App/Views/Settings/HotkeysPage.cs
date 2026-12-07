using LuminaTray.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LuminaTray.App.Views.Settings;

internal static class HotkeysPage
{
    public static UIElement Build(SettingsContext context)
    {
        var palette = context.Palette;
        var settings = context.Settings;
        var page = SettingsUi.Page();

        page.Children.Add(SettingsUi.Body(Strings.T("h_desc"), palette));

        // ------------------------------------------------------------ 快捷键列表

        var hotkeys = SettingsUi.Section(palette, Strings.T("h_title"), Glyphs.Keyboard);

        if (settings.Hotkeys.Count == 0) hotkeys.Note(Strings.T("h_empty"));

        foreach (var entry in settings.Hotkeys.ToList())
        {
            hotkeys.Raw(EntryRow(context, entry));
        }

        hotkeys.Raw(RowHost(SettingsUi.LinkButton($"+ {Strings.T("h_add")}", () =>
        {
            context.Update(s => s.Hotkeys.Add(new HotkeyEntry
            {
                Command = HotkeyCommands.BrightnessUp,
                Value = 5,
            }));
            context.Save();
            context.HotkeysChanged();
            context.RefreshPage();
        })));

        page.Children.Add(hotkeys.Root);

        // ------------------------------------------------------------ 亮度级别调整

        var adjust = SettingsUi.Section(palette, Strings.T("sec_adjust"), Glyphs.Keyboard);

        var stepEntry = settings.Hotkeys.FirstOrDefault(item =>
            item.Command == HotkeyCommands.BrightnessUp || item.Command == HotkeyCommands.BrightnessDown);
        var step = stepEntry?.Value ?? settings.BrightnessStep;

        adjust.Row(Strings.T("h_level_title"), Strings.T("h_level_desc"),
            SettingsUi.Slider(step, 1, 100, value =>
            {
                var rounded = (int)Math.Round(value);
                context.Update(s =>
                {
                    s.BrightnessStep = rounded;
                    foreach (var hotkey in s.Hotkeys)
                    {
                        if (hotkey.Command is HotkeyCommands.BrightnessUp or HotkeyCommands.BrightnessDown)
                            hotkey.Value = rounded;
                    }
                });
                context.Save();
            }, 200), glyph: Glyphs.Sliders);

        adjust.Row(Strings.T("h_break_title"), Strings.T("h_break_desc"),
            SettingsUi.Toggle(settings.BreakLinkedLevels, value =>
            {
                context.Update(s => s.BreakLinkedLevels = value);
                context.Save();
                context.HotkeysChanged();
            }), glyph: Glyphs.Behavior);

        page.Children.Add(adjust.Root);

        // ------------------------------------------------------------ 滚轮

        var scroll = SettingsUi.Section(palette, Strings.T("h_scroll_title"), Glyphs.Sliders);

        var scrollDetail = SettingsUi.SubList(
            SettingsUi.SubRow(palette, Strings.T("h_scroll_amount"), null,
                SettingsUi.Slider(settings.ScrollAmount, 1, 100, value =>
                {
                    context.Update(s => s.ScrollAmount = (int)Math.Round(value));
                    context.Save();
                }, 200)),
            SettingsUi.SubRow(palette, Strings.T("h_invert_title"), Strings.T("h_invert_desc"),
                SettingsUi.Toggle(settings.InvertScroll, value =>
                {
                    context.Update(s => s.InvertScroll = value);
                    context.Save();
                })));

        scroll.Row(Strings.T("h_scroll_desc"), null,
            SettingsUi.Toggle(settings.ScrollAdjust, value =>
            {
                context.Update(s => s.ScrollAdjust = value);
                context.Save();
            }), scrollDetail, glyph: Glyphs.Up);

        page.Children.Add(scroll.Root);

        // ------------------------------------------------------------ 关闭显示器行为

        var sleep = SettingsUi.Section(palette, Strings.T("h_tod_title"), Glyphs.Power);

        var sleepItems = new[]
        {
            Strings.T("h_tod_none"), Strings.T("h_tod_soft"), Strings.T("h_tod_hard"), Strings.T("h_tod_both"),
        };
        var sleepIndex = settings.SleepAction switch { "none" => 0, "ddcci" => 2, "ps_ddcci" => 3, _ => 1 };

        var sleepNote = UiKit.Text($"* {Strings.T("h_tod_note")}", 12, palette.TextSecondary);
        sleepNote.TextWrapping = TextWrapping.Wrap;

        sleep.Row(Strings.T("h_tod_desc"), null,
            SettingsUi.Combo(sleepItems, sleepIndex, index =>
            {
                context.Update(s => s.SleepAction = index switch { 0 => "none", 2 => "ddcci", 3 => "ps_ddcci", _ => "ps" });
                context.Save();
            }),
            expandable: sleepNote, glyph: Glyphs.Power);

        page.Children.Add(sleep.Root);

        return page;
    }

    /// <summary>卡片内的自定义行：补齐左右内边距。</summary>
    private static Border RowHost(UIElement child) => new()
    {
        Padding = new Thickness(SettingsUi.CardPadding, 10, SettingsUi.CardPadding, 10),
        Child = child,
    };

    private static Border EntryRow(SettingsContext context, HotkeyEntry entry)
    {
        var palette = context.Palette;

        var actions = new[]
        {
            Strings.T("h_action_brightness_up"), Strings.T("h_action_brightness_down"),
            Strings.T("h_action_brightness_set"), Strings.T("h_action_brightness_cycle"),
            Strings.T("h_action_toggle_panel"), Strings.T("h_action_open_settings"),
            Strings.T("h_action_display_off"),
        };
        var actionIds = HotkeyCommands.All;
        var actionIndex = Array.IndexOf(actionIds, entry.Command);
        if (actionIndex < 0) actionIndex = 0;

        var actionCombo = SettingsUi.Combo(actions, actionIndex, index =>
        {
            entry.Command = actionIds[index];
            context.Save();
            context.HotkeysChanged();
            context.RefreshPage();
        }, 150);

        var valueBox = SettingsUi.Slider(entry.Value, 0, 100, value =>
        {
            entry.Value = (int)Math.Round(value);
            context.Save();
        }, 150);

        var valuesBox = SettingsUi.Input(entry.Values, "0,25,50,75,100", text =>
        {
            entry.Values = text;
            context.Save();
        }, 150);

        var keyButton = new Button
        {
            Content = entry.Binding.IsValid ? HotkeyText.Format(entry.Binding) : Strings.T("h_press"),
            MinWidth = 150,
            Padding = new Thickness(12, 6, 12, 6),
            CornerRadius = new CornerRadius(4),
        };
        keyButton.Click += (_, _) =>
        {
            keyButton.Content = Strings.T("hotkey_hint");
            context.CaptureHotkey(binding =>
            {
                if (binding is null)
                {
                    keyButton.Content = entry.Binding.IsValid ? HotkeyText.Format(entry.Binding) : Strings.T("h_press");
                    return;
                }

                entry.Modifiers = binding.Modifiers;
                entry.Key = binding.Key;
                context.Save();
                context.HotkeysChanged();
                keyButton.Content = HotkeyText.Format(entry.Binding);
            });
        };

        var remove = SettingsUi.IconAction(Glyphs.Delete, Strings.T("h_remove"), palette, () =>
        {
            context.Update(s => s.Hotkeys.RemoveAll(item => item.Id == entry.Id));
            context.Save();
            context.HotkeysChanged();
            context.RefreshPage();
        }, 30);

        var head = new Grid { ColumnSpacing = 8 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(actionCombo, 0);
        head.Children.Add(actionCombo);

        var extra = entry.Command is HotkeyCommands.BrightnessSet or HotkeyCommands.BrightnessCycle
            ? (entry.Command == HotkeyCommands.BrightnessSet ? (FrameworkElement)valueBox : valuesBox)
            : null;
        if (extra is not null)
        {
            Grid.SetColumn(extra, 1);
            head.Children.Add(extra);
        }

        keyButton.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(keyButton, 2);
        head.Children.Add(keyButton);

        Grid.SetColumn(remove, 3);
        head.Children.Add(remove);

        return RowHost(head);
    }
}
