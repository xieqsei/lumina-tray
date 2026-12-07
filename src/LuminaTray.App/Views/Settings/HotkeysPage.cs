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

        page.Children.Add(SettingsUi.SectionTitle(Strings.T("h_title"), palette));
        page.Children.Add(SettingsUi.Body(Strings.T("h_desc"), palette));

        if (settings.Hotkeys.Count == 0)
        {
            page.Children.Add(SettingsUi.Card(SettingsUi.Body(Strings.T("h_empty"), palette), palette));
        }

        foreach (var entry in settings.Hotkeys.ToList())
        {
            page.Children.Add(EntryCard(context, entry));
        }

        page.Children.Add(SettingsUi.Card(
            SettingsUi.LinkButton($"+ {Strings.T("h_add")}", palette, () =>
            {
                context.Update(s => s.Hotkeys.Add(new HotkeyEntry
                {
                    Command = HotkeyCommands.BrightnessUp,
                    Value = 5,
                }));
                context.Save();
                context.HotkeysChanged();
                context.RefreshPage();
            }), palette));

        // ------------------------------------------------------------ 亮度级别调整

        var stepEntry = settings.Hotkeys.FirstOrDefault(item =>
            item.Command == HotkeyCommands.BrightnessUp || item.Command == HotkeyCommands.BrightnessDown);
        var step = stepEntry?.Value ?? settings.BrightnessStep;

        page.Children.Add(SettingsUi.Row(palette, Strings.T("h_level_title"), Strings.T("h_level_desc"),
            SettingsUi.Number(palette, step, 1, 100, value =>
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
            }, 90)));

        page.Children.Add(SettingsUi.Row(palette, Strings.T("h_break_title"), Strings.T("h_break_desc"),
            SettingsUi.Toggle(settings.BreakLinkedLevels, palette, value =>
            {
                context.Update(s => s.BreakLinkedLevels = value);
                context.Save();
                context.HotkeysChanged();
            })));

        // ------------------------------------------------------------ 滚轮

        page.Children.Add(SettingsUi.SectionTitle(Strings.T("h_scroll_title"), palette));

        var scrollDetail = new StackPanel { Spacing = 0 };
        scrollDetail.Children.Add(SettingsUi.SubRow(palette, Strings.T("h_scroll_amount"), null,
            SettingsUi.Number(palette, settings.ScrollAmount, 1, 100, value =>
            {
                context.Update(s => s.ScrollAmount = (int)Math.Round(value));
                context.Save();
            }, 90)));
        scrollDetail.Children.Add(SettingsUi.SubRow(palette, Strings.T("h_invert_title"), Strings.T("h_invert_desc"),
            SettingsUi.Toggle(settings.InvertScroll, palette, value =>
            {
                context.Update(s => s.InvertScroll = value);
                context.Save();
            })));

        page.Children.Add(SettingsUi.Row(palette, Strings.T("h_scroll_title"), Strings.T("h_scroll_desc"),
            SettingsUi.Toggle(settings.ScrollAdjust, palette, value =>
            {
                context.Update(s => s.ScrollAdjust = value);
                context.Save();
            }), scrollDetail));

        // ------------------------------------------------------------ 关闭显示器行为

        page.Children.Add(SettingsUi.SectionTitle(Strings.T("h_tod_title"), palette));

        var sleepItems = new[]
        {
            Strings.T("h_tod_none"), Strings.T("h_tod_soft"), Strings.T("h_tod_hard"), Strings.T("h_tod_both"),
        };
        var sleepIndex = settings.SleepAction switch { "none" => 0, "ddcci" => 2, "ps_ddcci" => 3, _ => 1 };
        page.Children.Add(SettingsUi.Row(palette, Strings.T("h_tod_title"), Strings.T("h_tod_desc"),
            SettingsUi.Combo(palette, sleepItems, sleepIndex, index =>
            {
                context.Update(s => s.SleepAction = index switch { 0 => "none", 2 => "ddcci", 3 => "ps_ddcci", _ => "ps" });
                context.Save();
            }),
            expandable: SettingsUi.Body($"* {Strings.T("h_tod_note")}", palette)));

        return page;
    }

    private static Border EntryCard(SettingsContext context, HotkeyEntry entry)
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

        var actionCombo = SettingsUi.Combo(palette, actions, actionIndex, index =>
        {
            entry.Command = actionIds[index];
            context.Save();
            context.HotkeysChanged();
            context.RefreshPage();
        }, 150);

        var valueBox = SettingsUi.Number(palette, entry.Value, 0, 100, value =>
        {
            entry.Value = (int)Math.Round(value);
            context.Save();
        }, 80);

        var valuesBox = SettingsUi.Input(palette, entry.Values, "0,25,50,75,100", text =>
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

        return SettingsUi.Card(head, palette, new Thickness(18, 10, 14, 10));
    }
}
