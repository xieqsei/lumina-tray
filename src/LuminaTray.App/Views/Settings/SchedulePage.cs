using LuminaTray.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Devices.Geolocation;
using CoreSettings = LuminaTray.Core.Services.Settings;

namespace LuminaTray.App.Views.Settings;

internal static class SchedulePage
{
    public static UIElement Build(SettingsContext context)
    {
        var palette = context.Palette;
        var settings = context.Settings;
        var page = SettingsUi.Page();
        var monitors = context.Monitors.GetAllSnapshots();

        page.Children.Add(SettingsUi.Body(Strings.T("t_desc"), palette));

        // ------------------------------------------------------------ 时间点

        var schedule = SettingsUi.Section(palette, Strings.T("t_title"), Glyphs.Clock);

        if (settings.AdjustmentTimes.Count == 0) schedule.Note(Strings.T("t_empty"));

        foreach (var time in settings.AdjustmentTimes.OrderBy(item => ResolvedMinutes(item, settings)).ToList())
        {
            schedule.Raw(TimePointRow(context, time, monitors));
        }

        schedule.Raw(RowHost(SettingsUi.LinkButton($"+ {Strings.T("t_add")}", () =>
        {
            context.Update(s => s.AdjustmentTimes.Add(new AdjustmentTime
            {
                Minutes = 12 * 60 + 30,
                Brightness = 50,
                SunEvent = "sunrise",
            }));
            context.Save();
            context.ScheduleChanged();
            context.RefreshPage();
        })));

        page.Children.Add(schedule.Root);

        // ------------------------------------------------------------ 全局行为

        var behavior = SettingsUi.Section(palette, Strings.T("sec_behavior"), Glyphs.Sliders);

        behavior.Row(Strings.T("t_individual_title"), Strings.T("t_individual_desc"),
            SettingsUi.Toggle(settings.AdjustmentIndividualDisplays, value =>
            {
                context.Update(s => s.AdjustmentIndividualDisplays = value);
                context.Save();
                context.ScheduleChanged();
                context.RefreshPage();
            }), glyph: Glyphs.Monitor);

        behavior.Row(Strings.T("t_animate_title"), Strings.T("t_animate_desc"),
            SettingsUi.Toggle(settings.AdjustmentAnimate, value =>
            {
                context.Update(s => s.AdjustmentAnimate = value);
                context.Save();
                context.ScheduleChanged();
            }), glyph: Glyphs.Anim);

        var speedLabels = new[]
        {
            "非常慢", "慢", "正常", "快", "非常快", "立刻",
        };
        var speedIds = new[] { "slowest", "slow", "normal", "faster", "fastest", "instant" };
        var speedIndex = Array.IndexOf(speedIds, settings.AdjustmentSpeed);
        if (speedIndex < 0) speedIndex = 2;
        behavior.Row(Strings.T("t_speed_title"), Strings.T("t_speed_desc"),
            SettingsUi.Combo(speedLabels, speedIndex, index =>
            {
                context.Update(s => s.AdjustmentSpeed = speedIds[index]);
                context.Save();
                context.ScheduleChanged();
            }), glyph: Glyphs.Sliders);

        behavior.Row(Strings.T("t_startup_title"), Strings.T("t_startup_desc"),
            SettingsUi.Toggle(settings.AdjustmentAtStartup, value =>
            {
                context.Update(s => s.AdjustmentAtStartup = value);
                context.Save();
            }), glyph: Glyphs.Refresh);

        page.Children.Add(behavior.Root);

        // ------------------------------------------------------------ 太阳位置

        var sun = SettingsUi.Section(palette, Strings.T("t_sun_title"), Glyphs.Clock);
        sun.Row(Strings.T("t_sun_desc"), null, expandable: SunDetail(context), glyph: Glyphs.Globe);
        page.Children.Add(sun.Root);

        // ------------------------------------------------------------ 闲置检测

        var idle = SettingsUi.Section(palette, Strings.T("sec_idle"), Glyphs.Clock);

        var minuteBox = SettingsUi.Slider(settings.IdleMinutes, 0, 600, value =>
        {
            context.Update(s => s.IdleMinutes = (int)Math.Round(value));
            context.Save();
            context.ScheduleChanged();
        }, 130);
        var secondBox = SettingsUi.Slider(settings.IdleSeconds, 0, 59, value =>
        {
            context.Update(s => s.IdleSeconds = (int)Math.Round(value));
            context.Save();
            context.ScheduleChanged();
        }, 130);

        var idleControls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        idleControls.Children.Add(minuteBox);
        idleControls.Children.Add(UiKit.Text(Strings.T("minutes"), 12, palette.TextSecondary));
        idleControls.Children.Add(secondBox);
        idleControls.Children.Add(UiKit.Text(Strings.T("seconds"), 12, palette.TextSecondary));

        var idleDetail = SettingsUi.SubList(
            SettingsUi.SubRow(palette, null, null, idleControls),
            SettingsUi.SubRow(palette, Strings.T("t_idle_brightness"), null,
                SettingsUi.Slider(settings.IdleBrightness, 0, 100, value =>
                {
                    context.Update(s => s.IdleBrightness = (int)Math.Round(value));
                    context.Save();
                    context.ScheduleChanged();
                }, 200)));

        idle.Row(Strings.T("t_idle_desc"), null,
            SettingsUi.Toggle(settings.IdleEnabled, value =>
            {
                context.Update(s => s.IdleEnabled = value);
                context.Save();
                context.ScheduleChanged();
            }), idleDetail, glyph: Glyphs.Clock);

        idle.Row(Strings.T("t_idle_fs_title"), Strings.T("t_idle_fs_desc"),
            SettingsUi.Pill(Strings.T("not_supported"), palette.NavSelected, palette.TextSecondary), glyph: Glyphs.Monitor);

        idle.Row(Strings.T("t_idle_media_title"), Strings.T("t_idle_media_desc"),
            SettingsUi.Pill(Strings.T("not_supported"), palette.NavSelected, palette.TextSecondary), glyph: Glyphs.Volume);

        page.Children.Add(idle.Root);

        return page;
    }

    /// <summary>卡片内的自定义行：补齐左右内边距。</summary>
    private static Border RowHost(UIElement child) => new()
    {
        Padding = new Thickness(SettingsUi.CardPadding, 10, SettingsUi.CardPadding, 10),
        Child = child,
    };

    private static FrameworkElement SunDetail(SettingsContext context)
    {
        var palette = context.Palette;
        var settings = context.Settings;

        var today = SunCalculator.GetTimes(DateTime.Today, settings.Latitude, settings.Longitude);
        var summary = today.Sunrise is null || today.Sunset is null
            ? Strings.T("t_sun_none")
            : Strings.T("t_sun_now", SettingsUi.FormatMinutes(today.Sunrise.Value), SettingsUi.FormatMinutes(today.Sunset.Value));

        var coordinateRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var latitude = SettingsUi.Slider(settings.Latitude, -90, 90, value =>
        {
            context.Update(s => s.Latitude = Math.Round(value, 3));
            context.Save();
            context.ScheduleChanged();
        }, 150, 0.5, v => $"{v:0.0}");
        var longitude = SettingsUi.Slider(settings.Longitude, -180, 180, value =>
        {
            context.Update(s => s.Longitude = Math.Round(value, 3));
            context.Save();
            context.ScheduleChanged();
        }, 150, 0.5, v => $"{v:0.0}");

        coordinateRow.Children.Add(UiKit.Text(Strings.T("t_lat"), 12, palette.TextSecondary));
        coordinateRow.Children.Add(latitude);
        coordinateRow.Children.Add(UiKit.Text(Strings.T("t_long"), 12, palette.TextSecondary));
        coordinateRow.Children.Add(longitude);

        var status = UiKit.Text(summary, 11.5, palette.TextSecondary);
        status.VerticalAlignment = VerticalAlignment.Center;
        var locateButton = SettingsUi.LinkButton(Strings.T("t_sun_get"), async () =>
        {
            try
            {
                status.Text = "…";
                var access = await Geolocator.RequestAccessAsync();
                if (access != GeolocationAccessStatus.Allowed)
                {
                    status.Text = Strings.T("t_sun_fail");
                    return;
                }

                var position = await new Geolocator().GetGeopositionAsync();
                var coordinate = position.Coordinate.Point.Position;
                context.Update(s =>
                {
                    s.Latitude = Math.Round(coordinate.Latitude, 3);
                    s.Longitude = Math.Round(coordinate.Longitude, 3);
                });
                context.Save();
                context.ScheduleChanged();
                // 滑块没有可写回的 Value：值已落到设置里，重建本页让控件跟上
                context.RefreshPage();
                status.Text = Strings.T("t_sun_now",
                    SettingsUi.FormatMinutes(SunCalculator.GetTimes(DateTime.Today, coordinate.Latitude, coordinate.Longitude).Sunrise ?? 0),
                    SettingsUi.FormatMinutes(SunCalculator.GetTimes(DateTime.Today, coordinate.Latitude, coordinate.Longitude).Sunset ?? 0));
            }
            catch (Exception ex)
            {
                Core.Services.Log.Write($"获取坐标失败: {ex.Message}");
                status.Text = Strings.T("t_sun_fail");
            }
        });

        var locateRow = new Grid { ColumnSpacing = 8 };
        locateRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        locateRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(status, 0);
        Grid.SetColumn(locateButton, 1);
        locateRow.Children.Add(status);
        locateRow.Children.Add(locateButton);

        return SettingsUi.SubList(
            SettingsUi.SubRow(palette, Strings.T("t_use_sun"), null,
                SettingsUi.Toggle(settings.UseSunPosition, value =>
                {
                    context.Update(s => s.UseSunPosition = value);
                    context.Save();
                    context.ScheduleChanged();
                })),
            SettingsUi.SubRow(palette, null, null, coordinateRow),
            SettingsUi.SubRow(palette, null, null, locateRow));
    }

    /// <summary>时间点实际生效的分钟数（太阳位置未启用或不适用时退回到固定时间）。</summary>
    private static int ResolvedMinutes(AdjustmentTime time, CoreSettings settings)
    {
        if (!time.UseSunCalc) return time.Minutes;
        if (!settings.UseSunPosition) return time.Minutes;
        var value = SunCalculator.GetEvent(DateTime.Today, settings.Latitude, settings.Longitude,
            SunCalculator.Parse(time.SunEvent), time.Offset);
        return value ?? time.Minutes;
    }

    private static Border TimePointRow(SettingsContext context, AdjustmentTime time, IReadOnlyList<Core.Models.MonitorSnapshot> monitors)
    {
        var palette = context.Palette;
        var settings = context.Settings;

        var picker = new TimePicker
        {
            ClockIdentifier = "24HourClock",
            SelectedTime = TimeSpan.FromMinutes(((time.Minutes % 1440) + 1440) % 1440),
            // 不设宽度：TimePicker 默认需要约 240px 才能完整显示「时:分」，
            // 压窄会把分钟列裁掉，看起来像空框。
            MinWidth = 200,
        };
        picker.SelectedTimeChanged += (_, args) =>
        {
            if (args.NewTime is null) return;
            time.Minutes = (int)args.NewTime.Value.TotalMinutes;
            context.Save();
            context.ScheduleChanged();
        };

        var brightness = SettingsUi.Slider(time.Brightness, 0, 100, value =>
        {
            time.Brightness = (int)Math.Round(value);
            context.Save();
            context.ScheduleChanged();
        }, 150);

        var delete = SettingsUi.IconAction(Glyphs.Delete, Strings.T("t_remove"), palette, () =>
        {
            context.Update(s => s.AdjustmentTimes.RemoveAll(item => item.Id == time.Id));
            context.Save();
            context.ScheduleChanged();
            context.RefreshPage();
        }, 30);

        // 固定时间 → 时间选择器；太阳位置 → 事件下拉（带当日解析时刻）+ 偏移分钟。
        FrameworkElement timeControl;
        if (!time.UseSunCalc)
        {
            timeControl = picker;
        }
        else
        {
            var chinese = Strings.IsChinese;
            var events = SunCalculator.Events;
            var labels = new List<string>(events.Count);
            foreach (var ev in events)
            {
                var resolved = SunCalculator.GetEvent(DateTime.Today, settings.Latitude, settings.Longitude, ev, time.Offset);
                var suffix = resolved is null ? "—" : SettingsUi.FormatMinutes(resolved.Value);
                labels.Add($"{SunCalculator.Name(ev, chinese)} ({suffix})");
            }

            var index = Math.Max(0, events.ToList().IndexOf(SunCalculator.Parse(time.SunEvent)));
            var eventCombo = SettingsUi.Combo(labels.ToArray(), index, selected =>
            {
                time.SunEvent = SunCalculator.ToKey(events[selected]);
                context.Save();
                context.ScheduleChanged();
                context.RefreshPage();
            }, 210);

            var offset = SettingsUi.Slider(time.Offset, -1440, 1440, value =>
            {
                time.Offset = (int)Math.Round(value);
                context.Save();
                context.ScheduleChanged();
            }, 150);

            var sunRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
            };
            sunRow.Children.Add(eventCombo);
            sunRow.Children.Add(UiKit.Text(Strings.T("t_offset"), 12, palette.TextSecondary));
            sunRow.Children.Add(offset);
            timeControl = sunRow;
        }

        var head = new Grid { ColumnSpacing = 8 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(timeControl, 0);
        head.Children.Add(timeControl);

        var brightnessPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
        };
        brightnessPanel.Children.Add(UiKit.Text(Strings.T("brightness"), 12, palette.TextSecondary));
        brightnessPanel.Children.Add(brightness);
        Grid.SetColumn(brightnessPanel, 1);
        head.Children.Add(brightnessPanel);

        Grid.SetColumn(delete, 2);
        head.Children.Add(delete);

        var stack = new StackPanel { Spacing = 0 };
        stack.Children.Add(head);

        // 只有在填了经纬度时，参考实现才显示「使用太阳位置」开关。
        var canUseSun = Math.Abs(settings.Latitude) > 0.0001 && Math.Abs(settings.Longitude) > 0.0001;
        var hasExtra = false;
        if (canUseSun || time.UseSunCalc)
        {
            stack.Children.Add(SettingsUi.SubRow(palette, Strings.T("t_use_sun"), null,
                SettingsUi.Toggle(time.UseSunCalc, value =>
                {
                    time.UseSunCalc = value;
                    context.Save();
                    context.ScheduleChanged();
                    context.RefreshPage();
                })));
            hasExtra = true;
        }

        if (context.Settings.AdjustmentIndividualDisplays)
        {
            foreach (var monitor in monitors)
            {
                var current = time.PerMonitor.TryGetValue(monitor.Id, out var value) ? value : time.Brightness;
                stack.Children.Add(SettingsUi.SubRow(palette,
                    string.IsNullOrWhiteSpace(monitor.FriendlyName) ? monitor.DeviceName : monitor.FriendlyName,
                    null,
                    SettingsUi.Slider(current, 0, 100, updated =>
                    {
                        time.PerMonitor[monitor.Id] = (int)Math.Round(updated);
                        context.Save();
                        context.ScheduleChanged();
                    }, 150)));
                hasExtra = true;
            }
        }

        if (hasExtra) head.Margin = new Thickness(0, 0, 0, 6);

        return RowHost(stack);
    }
}
