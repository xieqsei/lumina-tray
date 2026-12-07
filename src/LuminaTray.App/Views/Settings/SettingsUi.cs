using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace LuminaTray.App.Views.Settings;

/// <summary>
/// 设置页的控件工厂。目标是复刻 Twinkle Tray 的排布：
/// 每个选项是一张独立边框卡片，左侧标题/说明，右侧控件，可展开项在下方追加子行。
/// </summary>
internal static class SettingsUi
{
    internal const double RowPaddingLeft = 22;
    internal const double RowPaddingRight = 18;

    public static StackPanel Page()
    {
        // Windows 11 设置页卡片间距约 8px
        return new StackPanel { Spacing = 8, Padding = new Thickness(0, 0, 0, 32) };
    }

    public static TextBlock PageTitle(string text, Palette palette)
    {
        var title = new TextBlock
        {
            Text = text,
            FontFamily = UiKit.FontDisplay,
            FontSize = 28,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiKit.Brush(palette.TextPrimary),
            Margin = new Thickness(2, 0, 0, 18),
        };
        return title;
    }

    public static TextBlock SectionTitle(string text, Palette palette)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiKit.Brush(palette.TextPrimary),
            Margin = new Thickness(2, 20, 0, 10),
        };
    }

    public static TextBlock Body(string text, Palette palette)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = 12.5,
            Foreground = UiKit.Brush(palette.TextSecondary),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, 0, 0, 8),
            LineHeight = 19,
        };
    }

    public static Border Card(UIElement child, Palette palette, Thickness? padding = null)
    {
        return new Border
        {
            Child = child,
            Background = UiKit.Brush(palette.CardSolid),
            BorderBrush = UiKit.Brush(palette.CardStroke),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = padding ?? new Thickness(RowPaddingLeft, 14, RowPaddingRight, 14),
        };
    }

    /// <summary>一行选项：左侧标题（可选说明），右侧控件；expandable 挂在下方并默认折叠。</summary>
    public static Border Row(
        Palette palette,
        string title,
        string? description = null,
        FrameworkElement? control = null,
        FrameworkElement? expandable = null,
        double controlMinWidth = 0)
    {
        var header = new Grid { ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 14,
            Foreground = UiKit.Brush(palette.TextPrimary),
            TextWrapping = TextWrapping.Wrap,
        });
        if (!string.IsNullOrEmpty(description))
        {
            text.Children.Add(new TextBlock
            {
                Text = description,
                FontSize = 12,
                Foreground = UiKit.Brush(palette.TextSecondary),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 17,
                MaxWidth = 430,
                HorizontalAlignment = HorizontalAlignment.Left,
            });
        }
        Grid.SetColumn(text, 0);
        header.Children.Add(text);

        if (control is not null)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            if (controlMinWidth > 0) control.MinWidth = controlMinWidth;
            Grid.SetColumn(control, 1);
            header.Children.Add(control);
        }
        else if (expandable is not null)
        {
            // 没有右侧控件时给展开项一个箭头，和参考实现一致
            var chevron = Chevron(palette);
            Grid.SetColumn(chevron, 1);
            header.Children.Add(chevron);
        }

        if (expandable is null) return Card(header, palette);

        var stack = new StackPanel { Spacing = 0 };
        stack.Children.Add(header);

        var childHost = new Border
        {
            Child = expandable,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 12, 0, 0),
            Padding = new Thickness(0, 10, 0, 0),
            BorderThickness = new Thickness(0, 1, 0, 0),
            BorderBrush = UiKit.Brush(palette.CardStroke),
        };
        stack.Children.Add(childHost);

        var chevronButton = header.Children[^1] as TextBlock;
        void Toggle()
        {
            var show = childHost.Visibility == Visibility.Collapsed;
            childHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (chevronButton is not null) chevronButton.Text = show ? Glyphs.ChevronUp : Glyphs.ChevronDown;
        }

        if (chevronButton is not null)
        {
            chevronButton.Tapped += (_, e) => { e.Handled = true; Toggle(); };
        }
        text.Tapped += (_, e) => { e.Handled = true; Toggle(); };

        return Card(stack, palette);
    }

    /// <summary>可展开项内部的子行（无外框，左侧缩进）。</summary>
    public static Grid SubRow(Palette palette, string? title, string? description, FrameworkElement? control)
    {
        var grid = new Grid { ColumnSpacing = 12, Margin = new Thickness(0, 0, 0, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        if (!string.IsNullOrEmpty(title))
        {
            text.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 13,
                Foreground = UiKit.Brush(palette.TextPrimary),
                TextWrapping = TextWrapping.Wrap,
            });
        }
        if (!string.IsNullOrEmpty(description))
        {
            text.Children.Add(new TextBlock
            {
                Text = description,
                FontSize = 11.5,
                Foreground = UiKit.Brush(palette.TextSecondary),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 400,
                LineHeight = 16,
            });
        }
        if (text.Children.Count > 0)
        {
            Grid.SetColumn(text, 0);
            grid.Children.Add(text);
        }

        if (control is not null)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
        }

        return grid;
    }

    /// <summary>
    /// 自绘开关。WinUI 的 ToggleSwitch 把文字放在滑块之后，而参考实现是文字在前，
    /// 这里按参考样式重画一个（文字 + 胶囊轨道 + 圆点）。
    /// </summary>
    public static FrameworkElement Toggle(bool value, Palette palette, Action<bool> changed, bool showLabels = true)
    {
        var state = value;

        var label = new TextBlock
        {
            Text = value ? Strings.T("on") : Strings.T("off"),
            FontSize = 12.5,
            Foreground = UiKit.Brush(palette.TextPrimary),
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = showLabels ? 30 : 0,
            Visibility = showLabels ? Visibility.Visible : Visibility.Collapsed,
        };

        var knob = new Border
        {
            Width = 14,
            Height = 14,
            CornerRadius = new CornerRadius(7),
            Background = UiKit.Brush(Color.FromArgb(255, 255, 255, 255)),
        };

        var track = new Border
        {
            Width = 40,
            Height = 20,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = knob,
            Background = UiKit.Brush(TrackColor(value, palette)),
        };
        knob.HorizontalAlignment = value ? HorizontalAlignment.Right : HorizontalAlignment.Left;

        var host = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
        };
        host.Children.Add(label);
        host.Children.Add(track);
        AutomationProperties.SetName(host, value ? Strings.T("on") : Strings.T("off"));

        host.Tapped += (_, e) =>
        {
            e.Handled = true;
            state = !state;
            knob.HorizontalAlignment = state ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            track.Background = UiKit.Brush(TrackColor(state, palette));
            label.Text = state ? Strings.T("on") : Strings.T("off");
            changed(state);
        };

        return host;
    }

    private static Color TrackColor(bool on, Palette palette)
    {
        if (on) return palette.Accent;
        return palette.IsDark
            ? Color.FromArgb(255, 90, 90, 90)
            : Color.FromArgb(255, 138, 138, 138);
    }

    public static ComboBox Combo(Palette palette, IReadOnlyList<string> items, int selected, Action<int> changed, double minWidth = 150)
    {
        var combo = new ComboBox
        {
            MinWidth = minWidth,
            MaxWidth = 260,
            SelectedIndex = selected,
            VerticalAlignment = VerticalAlignment.Center,
        };
        foreach (var item in items) combo.Items.Add(item);
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex >= 0) changed(combo.SelectedIndex);
        };
        return combo;
    }

    public static NumberBox Number(Palette palette, double value, double min, double max,
        Action<double> changed, double width = 110, double smallChange = 1)
    {
        var box = new NumberBox
        {
            Value = value,
            Minimum = min,
            Maximum = max,
            SmallChange = smallChange,
            Width = width,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            VerticalAlignment = VerticalAlignment.Center,
        };
        box.ValueChanged += (_, e) =>
        {
            if (double.IsNaN(e.NewValue)) return;
            changed(e.NewValue);
        };
        return box;
    }

    public static TextBox Input(Palette palette, string value, string placeholder, Action<string> commit, double width = 180)
    {
        var box = new TextBox
        {
            Text = value,
            PlaceholderText = placeholder,
            Width = width,
            VerticalAlignment = VerticalAlignment.Center,
        };
        box.LostFocus += (_, _) => commit(box.Text);
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            commit(box.Text);
        };
        return box;
    }

    public static Button LinkButton(string text, Palette palette, Action click, double minWidth = 0)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = minWidth,
            Padding = new Thickness(14, 6, 14, 6),
            CornerRadius = new CornerRadius(4),
            VerticalAlignment = VerticalAlignment.Center,
        };
        button.Click += (_, _) => click();
        return button;
    }

    public static Button IconAction(string glyph, string tooltip, Palette palette, Action click, double size = 32)
    {
        var button = UiKit.IconButton(glyph, palette, tooltip, size);
        button.Click += (_, _) => click();
        AutomationProperties.SetName(button, tooltip);
        return button;
    }

    public static TextBlock Chevron(Palette palette)
    {
        var glyph = UiKit.Glyph(Glyphs.ChevronDown, 12, palette.TextSecondary);
        glyph.VerticalAlignment = VerticalAlignment.Center;
        glyph.Padding = new Thickness(6, 4, 6, 4);
        return glyph;
    }

    /// <summary>把若干子行包进一个可展开内容里。</summary>
    public static StackPanel SubList(params UIElement[] rows)
    {
        var stack = new StackPanel { Spacing = 0 };
        foreach (var row in rows) stack.Children.Add(row);
        return stack;
    }

    public static Border Pill(string text, Color background, Color foreground)
    {
        return new Border
        {
            Background = UiKit.Brush(background),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(7, 2, 7, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                FontSize = 11,
                Foreground = UiKit.Brush(foreground),
            },
        };
    }

    public static string FormatMinutes(int minutes)
    {
        var value = ((minutes % 1440) + 1440) % 1440;
        return $"{value / 60:00}:{value % 60:00}";
    }
}

internal static class Glyphs
{
    public const string ChevronDown = "\uE70D";
    public const string ChevronUp = "\uE70E";
    public const string Menu = "\uE700";
    public const string Settings = "\uE713";
    public const string Monitor = "\uE7F4";
    public const string Sliders = "\uE9E9";
    public const string Clock = "\uE823";
    public const string Keyboard = "\uF210";
    public const string Update = "\uE895";
    public const string Delete = "\uE74D";
    public const string Add = "\uE710";
    public const string Up = "\uE74A";
    public const string Down = "\uE74B";
    public const string Refresh = "\uE72C";
    public const string Brightness = "\uE706";
    public const string Contrast = "\uE793";
    public const string Volume = "\uE767";
    public const string Info = "\uE946";
    public const string Power = "\uE7E8";
}
