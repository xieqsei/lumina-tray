using LuminaTray.Core.Models;
using LuminaTray.Core.Services;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace LuminaTray.App.Views;

/// <summary>
/// 单台显示器的一行控制（亮度，以及可选的对比度/音量）。
/// 用代码构建而不是 DataTemplate：滑块事件需要拿到具体显示器，代码路径更直接，
/// 也避免无包（unpackaged）模式下 XAML 绑定的额外开销。
/// </summary>
internal sealed class MonitorRowView : StackPanel
{
    private readonly string _monitorId;
    private readonly Palette _palette;
    private readonly Action<string, FeatureKind, int> _onChanged;
    private readonly Slider? _brightness;
    private readonly TextBlock _brightnessLabel;
    private Slider? _contrast;
    private TextBlock? _contrastLabel;
    private Slider? _volume;
    private TextBlock? _volumeLabel;
    private bool _suppress;
    private long _lastUserChange;
    private bool _built;

    public MonitorRowView(MonitorSnapshot snapshot, Palette palette, bool showExtended, Action<string, FeatureKind, int> onChanged)
    {
        _monitorId = snapshot.Id;
        _palette = palette;
        _onChanged = onChanged;
        Spacing = 2;
        Margin = new Thickness(0, 0, 0, 4);

        // 标题行：编号徽章 + 名称 + 状态标签 + 亮度百分比
        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var badge = UiKit.NumBadge(snapshot.Number, palette);
        Grid.SetColumn(badge, 0);
        header.Children.Add(badge);

        var titleStack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(UiKit.Text(snapshot.FriendlyName, 13, palette.TextPrimary, semiBold: true));
        if (snapshot.UsesWmi) titleStack.Children.Add(StatusTag(Strings.T("wmi_panel"), palette));
        if (snapshot.UsesGamma) titleStack.Children.Add(StatusTag(Strings.T("software_dimming"), palette));
        Grid.SetColumn(titleStack, 1);
        header.Children.Add(titleStack);

        _brightnessLabel = UiKit.Text("0%", 12, palette.TextSecondary, semiBold: true);
        _brightnessLabel.MinWidth = 36;
        _brightnessLabel.TextAlignment = TextAlignment.Right;
        Grid.SetColumn(_brightnessLabel, 2);
        header.Children.Add(_brightnessLabel);
        Children.Add(header);

        if (!snapshot.SupportsBrightness)
        {
            Children.Add(new TextBlock
            {
                Text = $"{Strings.T("ddc_unavailable")}{(snapshot.Error is null ? "" : $"  ·  {snapshot.Error}")}",
                FontSize = 11,
                Foreground = UiKit.Brush(palette.TextSecondary),
                Margin = new Thickness(26, 2, 0, 4),
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        _brightness = CreateSlider(snapshot.BrightnessMin, snapshot.BrightnessMax, snapshot.Brightness);
        _brightness.ValueChanged += (_, e) => OnSliderChanged(FeatureKind.Brightness, e.NewValue);
        Children.Add(WithIcon(UiKit.GlyphBrightness, _brightness));

        if (showExtended && snapshot.SupportsContrast)
        {
            _contrast = CreateSlider(snapshot.ContrastMin, snapshot.ContrastMax, snapshot.Contrast);
            _contrast.ValueChanged += (_, e) => OnSliderChanged(FeatureKind.Contrast, e.NewValue);
            _contrastLabel = UiKit.Text($"{snapshot.Contrast}%", 11, palette.TextSecondary);
            _contrastLabel.MinWidth = 30;
            Children.Add(WithIcon(UiKit.GlyphContrast, _contrast, _contrastLabel));
        }

        if (showExtended && snapshot.SupportsVolume)
        {
            _volume = CreateSlider(snapshot.VolumeMin, snapshot.VolumeMax, snapshot.Volume);
            _volume.ValueChanged += (_, e) => OnSliderChanged(FeatureKind.Volume, e.NewValue);
            _volumeLabel = UiKit.Text($"{snapshot.Volume}%", 11, palette.TextSecondary);
            _volumeLabel.MinWidth = 30;
            Children.Add(WithIcon(UiKit.GlyphVolume, _volume, _volumeLabel));
        }

        _built = true;
        Apply(snapshot);
    }

    private static Border StatusTag(string text, Palette palette) => new()
    {
        Background = UiKit.Brush(palette.CardBackground),
        BorderBrush = UiKit.Brush(palette.CardStroke),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(5, 1, 5, 1),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 9, Foreground = UiKit.Brush(palette.TextSecondary) },
    };

    private Slider CreateSlider(int min, int max, int value) => new()
    {
        Minimum = min,
        Maximum = Math.Max(min + 1, max),
        Value = value,
        StepFrequency = 1,
        IsThumbToolTipEnabled = false,
        MinWidth = 0,
        Margin = new Thickness(0, 0, 0, 0),
        Padding = new Thickness(0),
    };

    private Grid WithIcon(string glyph, Slider slider, TextBlock? valueLabel = null)
    {
        var grid = new Grid { ColumnSpacing = 4 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = UiKit.Glyph(glyph, 13, _palette.TextSecondary);
        icon.Width = 18;
        Grid.SetColumn(icon, 0);
        grid.Children.Add(icon);

        Grid.SetColumn(slider, 1);
        grid.Children.Add(slider);

        if (valueLabel is not null)
        {
            valueLabel.Margin = new Thickness(4, 0, 0, 0);
            Grid.SetColumn(valueLabel, 2);
            grid.Children.Add(valueLabel);
        }
        return grid;
    }

    private void OnSliderChanged(FeatureKind kind, double value)
    {
        if (_suppress) return;
        _lastUserChange = Environment.TickCount64;
        var rounded = (int)Math.Round(value);
        _onChanged(_monitorId, kind, rounded);
        UpdateLabel(kind, rounded);
    }

    public void Apply(MonitorSnapshot snapshot)
    {
        if (!_built || _brightness is null) return;
        // 用户正在拖动时不要回写覆盖，否则滑块会跳
        if (Environment.TickCount64 - _lastUserChange > 600)
        {
            SetSilently(_brightness, snapshot.Brightness);
        }
        _brightnessLabel.Text = Percent(snapshot.Brightness, snapshot.BrightnessMin, snapshot.BrightnessMax);

        if (_contrast is not null)
        {
            if (Environment.TickCount64 - _lastUserChange > 600) SetSilently(_contrast, snapshot.Contrast);
            _contrastLabel!.Text = Percent(snapshot.Contrast, snapshot.ContrastMin, snapshot.ContrastMax);
        }

        if (_volume is not null)
        {
            if (Environment.TickCount64 - _lastUserChange > 600) SetSilently(_volume, snapshot.Volume);
            _volumeLabel!.Text = Percent(snapshot.Volume, snapshot.VolumeMin, snapshot.VolumeMax);
        }
    }

    private void UpdateLabel(FeatureKind kind, int value)
    {
        switch (kind)
        {
            case FeatureKind.Brightness:
                _brightnessLabel.Text = Percent(value, (int)_brightness!.Minimum, (int)_brightness.Maximum);
                break;
            case FeatureKind.Contrast when _contrast is not null:
                _contrastLabel!.Text = Percent(value, (int)_contrast.Minimum, (int)_contrast.Maximum);
                break;
            case FeatureKind.Volume when _volume is not null:
                _volumeLabel!.Text = Percent(value, (int)_volume.Minimum, (int)_volume.Maximum);
                break;
        }
    }

    private void SetSilently(Slider slider, int value)
    {
        if (Math.Abs(slider.Value - value) < 0.5) return;
        _suppress = true;
        slider.Value = value;
        _suppress = false;
    }

    private static string Percent(int value, int min, int max)
    {
        var span = Math.Max(1, max - min);
        return $"{(int)Math.Round((value - min) * 100.0 / span)}%";
    }
}
