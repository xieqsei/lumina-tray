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

        page.Children.Add(SettingsUi.SectionTitle(Strings.T("t_title"), palette));
        page.Children.Add(SettingsUi.Body(Strings.T("t_desc"), palette));

        var monitors = context.Monitors.GetAllSnapshots();

        if (settings.AdjustmentTimes.Count == 0)
        {
            page.Children.Add(SettingsUi.Card(
                SettingsUi.Body(Strings.T("t_empty"), palette), palette));
        }

        foreach (var time in settings.AdjustmentTimes.OrderBy(item => ResolvedMinutes(item, settings)).ToList())
        {
            page.Children.Add(TimePointCard(context, time, monitors));
        }

        page.Children.Add(SettingsUi.Card(
            SettingsUi.LinkButton($"+ {Strings.T("t_add")}", palette, () =>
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
            }), palette));

        // ------------------------------------------------------------ 全局行为

        page.Children.Add(SettingsUi.Row(palette, Strings.T("t_individual_title"), Strings.T("t_individual_desc"),
            SettingsUi.Toggle(settings.AdjustmentIndividualDisplays, palette, value =>
            {
                context.Update(s => s.AdjustmentIndividualDisplays = value);
                context.Save();
                context.ScheduleChanged();
                context.RefreshPage();
            })));

        page.Children.Add(SettingsUi.Row(palette, Strings.T("t_animate_title"), Strings.T("t_animate_desc"),
            SettingsUi.Toggle(settings.AdjustmentAnimate, palette, value =>
            {
                context.Update(s => s.AdjustmentAnimate = value);
                context.Save();
                context.ScheduleChanged();
            })));

        var speedLabels = new[]
        {
            "非常慢", "慢", "正常", "快", "非常快", "立刻",
        };
        var speedIds = new[] { "slowest", "slow", "normal", "faster", "fastest", "instant" };
        var speedIndex = Array.IndexOf(speedIds, settings.AdjustmentSpeed);
        if (speedIndex < 0) speedIndex = 2;
        page.Children.Add(SettingsUi.Row(palette, Strings.T("t_speed_title"), Strings.T("t_speed_desc"),
            SettingsUi.Combo(palette, speedLabels, speedIndex, index =>
            {
                context.Update(s => s.AdjustmentSpeed = speedIds[index]);
                context.Save();
                context.ScheduleChanged();
            })));

        page.Children.Add(SettingsUi.Row(palette, Strings.T("t_startup_title"), Strings.T("t_startup_desc"),
            SettingsUi.Toggle(settings.AdjustmentAtStartup, palette, value =>
            {
                context.Update(s => s.AdjustmentAtStartup = value);
                context.Save();
            })));

        // ------------------------------------------------------------ 太阳位置

        page.Children.Add(SunSection(context));

        // ------------------------------------------------------------ 闲置检测

        var idleDetail = new StackPanel { Spacing = 0 };
        var minuteBox = SettingsUi.Number(palette, settings.IdleMinutes, 0, 600, value =>
        {
            context.Update(s => s.IdleMinutes = (int)Math.Round(value));
            context.Save();
            context.ScheduleChanged();
        }, 80);
        var secondBox = SettingsUi.Number(palette, settings.IdleSeconds, 0, 59, value =>
        {
            context.Update(s => s.IdleSeconds = (int)Math.Round(value));
            context.Save();
            context.ScheduleChanged();
        }, 80);
        var idleRowControls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        idleRowControls.Children.Add(minuteBox);
        idleRowControls.Children.Add(UiKit.Text(Strings.T("minutes"), 12, palette.TextSecondary));
        idleRowControls.Children.Add(secondBox);
        idleRowControls.Children.Add(UiKit.Text(Strings.T("seconds"), 12, palette.TextSecondary));

        idleDetail.Children.Add(SettingsUi.SubRow(palette, Strings.T("t_idle_desc"), null, idleRowControls));
        idleDetail.Children.Add(SettingsUi.SubRow(palette, Strings.T("t_idle_brightness"), null,
            SettingsUi.Number(palette, settings.IdleBrightness, 0, 100, value =>
            {
                context.Update(s => s.IdleBrightness = (int)Math.Round(value));
                context.Save();
                context.ScheduleChanged();
            }, 80)));

        page.Children.Add(SettingsUi.Row(palette, Strings.T("t_idle_title"), null,
            SettingsUi.Toggle(settings.IdleEnabled, palette, value =>
            {
                context.Update(s => s.IdleEnabled = value);
                context.Save();
                context.ScheduleChanged();
            }), idleDetail));

        page.Children.Add(SettingsUi.Row(palette, Strings.T("t_idle_fs_title"), Strings.T("t_idle_fs_desc"),
            SettingsUi.Pill(Strings.T("not_supported"), palette.NavSelected, palette.TextSecondary)));

        page.Children.Add(SettingsUi.Row(palette, Strings.T("t_idle_media_title"), Strings.T("t_idle_media_desc"),
            SettingsUi.Pill(Strings.T("not_supported"), palette.NavSelected, palette.TextSecondary)));

        return page;
    }

    private static Border SunSection(SettingsContext context)
    {
        var palette = context.Palette;
        var settings = context.Settings;

        var today = SunCalculator.GetTimes(DateTime.Today, settings.Latitude, settings.Longitude);
        var summary = today.Sunrise is null || today.Sunset is null
            ? Strings.T("t_sun_none")
            : Strings.T("t_sun_now", SettingsUi.FormatMinutes(today.Sunrise.Value), SettingsUi.FormatMinutes(today.Sunset.Value));

        var coordinateRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var latitude = SettingsUi.Number(palette, settings.Latitude, -90, 90, value =>
        {
            context.Update(s => s.Latitude = Math.Round(value, 3));
            context.Save();
            context.ScheduleChanged();
        }, 100, 0.5);
        var longitude = SettingsUi.Number(palette, settings.Longitude, -180, 180, value =>
        {
            context.Update(s => s.Longitude = Math.Round(value, 3));
            context.Save();
            context.ScheduleChanged();
        }, 100, 0.5);

        coordinateRow.Children.Add(UiKit.Text(Strings.T("t_lat"), 12, palette.TextSecondary));
        coordinateRow.Children.Add(latitude);
        coordinateRow.Children.Add(UiKit.Text(Strings.T("t_long"), 12, palette.TextSecondary));
        coordinateRow.Children.Add(longitude);

        var detail = new StackPanel { Spacing = 0 };
        detail.Children.Add(SettingsUi.SubRow(palette, Strings.T("t_use_sun"), null,
            SettingsUi.Toggle(settings.UseSunPosition, palette, value =>
            {
                context.Update(s => s.UseSunPosition = value);
                context.Save();
                context.ScheduleChanged();
            })));

        detail.Children.Add(SettingsUi.SubRow(palette, Strings.T("t_sun_desc"), null, coordinateRow));

        var status = UiKit.Text(summary, 11.5, palette.TextSecondary);
        var locateButton = SettingsUi.LinkButton(Strings.T("t_sun_get"), palette, async () =>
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
                latitude.Value = Math.Round(coordinate.Latitude, 3);
                longitude.Value = Math.Round(coordinate.Longitude, 3);
                context.Update(s =>
                {
                    s.Latitude = Math.Round(coordinate.Latitude, 3);
                    s.Longitude = Math.Round(coordinate.Longitude, 3);
                });
                context.Save();
                context.ScheduleChanged();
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
        detail.Children.Add(SettingsUi.SubRow(palette, null, null, locateRow));

        return SettingsUi.Row(palette, Strings.T("t_sun_title"), null, control: null, expandable: detail);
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

    private static Border TimePointCard(SettingsContext context, AdjustmentTime time, IReadOnlyList<Core.Models.MonitorSnapshot> monitors)
    {
        var palette = context.Palette;
        var settings = context.Settings;
        var stack = new StackPanel { Spacing = 8 };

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

        var brightness = SettingsUi.Number(palette, time.Brightness, 0, 100, value =>
        {
            time.Brightness = (int)Math.Round(value);
            context.Save();
            context.ScheduleChanged();
        }, 90);

        var delete = SettingsUi.IconAction(Glyphs.Delete, Strings.T("t_remove"), palette, () =>
        {
            context.Update(s => s.AdjustmentTimes.RemoveAll(item => item.Id == time.Id));
            context.Save();
            context.ScheduleChanged();
            context.RefreshPage();
        }, 30);

        // ---------------------------------------------------------- 时间控件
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
            var eventCombo = SettingsUi.Combo(palette, labels.ToArray(), index, selected =>
            {
                time.SunEvent = SunCalculator.ToKey(events[selected]);
                context.Save();
                context.ScheduleChanged();
                context.RefreshPage();
            }, 210);

            var offset = SettingsUi.Number(palette, time.Offset, -1440, 1440, value =>
            {
                time.Offset = (int)Math.Round(value);
                context.Save();
                context.ScheduleChanged();
            }, 100);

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

        stack.Children.Add(head);

        // 只有在填了经纬度时，参考实现才显示「使用太阳位置」开关。
        var canUseSun = Math.Abs(settings.Latitude) > 0.0001 && Math.Abs(settings.Longitude) > 0.0001;
        if (canUseSun || time.UseSunCalc)
        {
            var sunToggle = SettingsUi.Toggle(time.UseSunCalc, palette, value =>
            {
                time.UseSunCalc = value;
                context.Save();
                context.ScheduleChanged();
                context.RefreshPage();
            });
            stack.Children.Add(SettingsUi.SubRow(palette, Strings.T("t_use_sun"), null, sunToggle));
        }

        if (context.Settings.AdjustmentIndividualDisplays)
        {
            foreach (var monitor in monitors)
            {
                var current = time.PerMonitor.TryGetValue(monitor.Id, out var value) ? value : time.Brightness;
                stack.Children.Add(SettingsUi.SubRow(palette,
                    string.IsNullOrWhiteSpace(monitor.FriendlyName) ? monitor.DeviceName : monitor.FriendlyName,
                    null,
                    SettingsUi.Number(palette, current, 0, 100, updated =>
                    {
                        time.PerMonitor[monitor.Id] = (int)Math.Round(updated);
                        context.Save();
                        context.ScheduleChanged();
                    }, 90)));
            }
        }

        return SettingsUi.Card(stack, palette, new Thickness(18, 12, 14, 12));
    }
}
