using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace LuminaTray.App.Views.Settings;

/// <summary>
/// 设置页的控件工厂。视觉对齐 AutoHotPie：每个分区一张圆角 8 的半透明卡片，
/// 分区标题（图标 + 15px 半粗）内嵌在卡片里，行间用内缩 16px 的分隔线。
/// </summary>
internal static class SettingsUi
{
    public const double CardPadding = 16;

    public static StackPanel Page() => new() { Spacing = 0, Padding = new Thickness(0, 0, 0, 24) };

    public static TextBlock PageTitle(string text, Palette palette)
    {
        return new TextBlock
        {
            Text = text,
            FontFamily = UiKit.FontDisplay,
            FontSize = 28,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiKit.Brush(palette.TextPrimary),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 16),
        };
    }

    /// <summary>页面顶部的说明段（标题下方，卡片之外）。</summary>
    public static TextBlock Body(string text, Palette palette)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = 12.5,
            Foreground = UiKit.Brush(palette.TextSecondary),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
            LineHeight = 19,
        };
    }

    /// <summary>带标题的分区卡片。</summary>
    public static SettingsCard Section(Palette palette, string title, string glyph, string? description = null)
        => new(palette, title, glyph, description);

    /// <summary>无标题的卡片（把若干行归成一组）。</summary>
    public static SettingsCard Card(Palette palette) => new(palette, null, null, null);

    /// <summary>
    /// 分组小标题：放在卡片外面，用于「卡片外置标题 + 一组卡片」的版式。
    /// 给 <paramref name="glyph"/> 时在文字左侧画一个同色图标。
    /// </summary>
    public static FrameworkElement SectionTitle(Palette palette, string text, string? glyph = null)
    {
        var label = new TextBlock
        {
            Text = text,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiKit.Brush(palette.TextPrimary),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };

        if (string.IsNullOrEmpty(glyph))
        {
            label.Margin = new Thickness(0, 16, 0, 8);
            return label;
        }

        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 16, 0, 8),
        };
        panel.Children.Add(UiKit.Glyph(glyph!, 16, palette.TextSecondary));
        panel.Children.Add(label);
        return panel;
    }

    /// <summary>行左侧的文字组：标题（14）+ 可选说明（12）。</summary>
    public static StackPanel Labels(Palette palette, string title, string? description)
    {
        var text = new StackPanel { Spacing = 2 };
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
                MaxWidth = 420,
                HorizontalAlignment = HorizontalAlignment.Left,
            });
        }
        return text;
    }

    /// <summary>独立卡片：内容自带排版（显示器信息、快捷键条目、时间点等）。</summary>
    public static Border Tile(Palette palette, UIElement child, Thickness? padding = null)
    {
        return new Border
        {
            Child = child,
            Background = UiKit.Brush(palette.CardBackground),
            BorderBrush = UiKit.Brush(palette.CardStroke),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = padding ?? new Thickness(CardPadding, 12, CardPadding, 12),
            Margin = new Thickness(0, 0, 0, 12),
        };
    }

    public static Border Divider(Palette palette) => new()
    {
        Height = 1,
        Background = UiKit.Brush(palette.Divider),
        Margin = new Thickness(CardPadding, 0, CardPadding, 0),
    };

    /// <summary>可展开行内部的子行（无外框，已自带内边距）。</summary>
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
                FontSize = 12,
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

    public static StackPanel SubList(params UIElement[] rows)
    {
        var stack = new StackPanel { Spacing = 0 };
        foreach (var row in rows) stack.Children.Add(row);
        return stack;
    }

    /// <summary>原生开关（AutoHotPie 用系统 ToggleSwitch，不带文字）。</summary>
    public static ToggleSwitch Toggle(bool value, Action<bool> changed)
    {
        var toggle = new ToggleSwitch
        {
            IsOn = value,
            OnContent = string.Empty,
            OffContent = string.Empty,
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center,
        };
        toggle.Toggled += (_, _) => changed(toggle.IsOn);
        return toggle;
    }

    public static ComboBox Combo(IReadOnlyList<string> items, int selected, Action<int> changed, double minWidth = 150)
    {
        var combo = new ComboBox
        {
            MinWidth = minWidth,
            MaxWidth = 260,
            VerticalAlignment = VerticalAlignment.Center,
        };
        foreach (var item in items) combo.Items.Add(item);
        // SelectedIndex 必须在 Items 之后设，否则会被控件在填充时清成 -1
        combo.SelectedIndex = selected;
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex >= 0) changed(combo.SelectedIndex);
        };
        return combo;
    }

    /// <summary>
    /// 行右侧的数值滑块（照 PiezzaKey：数值在上、滑块在下，整块固定宽度）。
    /// <paramref name="format"/> 决定数值文案，默认取整；拖动时数值与回调同步更新。
    /// </summary>
    public static FrameworkElement Slider(double value, double min, double max, Action<double> changed,
        double width = 220, double step = 1, Func<double, string>? format = null)
    {
        var label = new TextBlock
        {
            Text = format?.Invoke(value) ?? $"{Math.Round(value):0}",
            FontSize = 12,
            Opacity = 0.7,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, 0, 2),
        };

        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            StepFrequency = step,
            Value = Math.Clamp(value, min, max),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        slider.ValueChanged += (_, e) =>
        {
            label.Text = format?.Invoke(e.NewValue) ?? $"{Math.Round(e.NewValue):0}";
            changed(step >= 1 ? Math.Round(e.NewValue) : e.NewValue);
        };

        var panel = new StackPanel
        {
            Width = width,
            VerticalAlignment = VerticalAlignment.Center,
        };
        panel.Children.Add(label);
        panel.Children.Add(slider);
        return panel;
    }

    public static TextBox Input(string value, string placeholder, Action<string> commit, double width = 180)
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

    /// <summary>默认样式的按钮（PiezzaKey 不自定义圆角与内边距，交给 Fluent 默认样式）。</summary>
    public static Button LinkButton(string text, Action click, double minWidth = 0)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = minWidth,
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

    public static Border Pill(string text, Color background, Color foreground)    {
        return new Border
        {
            Background = UiKit.Brush(background),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 2, 8, 2),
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

/// <summary>
/// 分区卡片构建器：标题行 + 若干行（行间自动插内缩分隔线），可选展开内容。
/// 用法：<c>SettingsUi.Section(p, title, glyph).Row(...).Row(...).Root</c>
/// </summary>
internal sealed class SettingsCard
{
    private readonly Palette _palette;
    private readonly StackPanel _stack;
    private bool _hasRow;

    public SettingsCard(Palette palette, string? title, string? glyph, string? description)
    {
        _palette = palette;
        _stack = new StackPanel();

        if (!string.IsNullOrEmpty(title))
        {
            var header = new Grid
            {
                Padding = new Thickness(SettingsUi.CardPadding, 12, SettingsUi.CardPadding, 4),
                ColumnSpacing = 8,
            };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var label = new TextBlock
            {
                Text = title,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiKit.Brush(palette.TextPrimary),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
            };

            if (!string.IsNullOrEmpty(glyph))
            {
                var icon = UiKit.Glyph(glyph, 15, palette.TextSecondary);
                icon.HorizontalAlignment = HorizontalAlignment.Left;
                Grid.SetColumn(icon, 0);
                header.Children.Add(icon);
                Grid.SetColumn(label, 1);
            }
            else
            {
                Grid.SetColumn(label, 0);
                Grid.SetColumnSpan(label, 2);
            }
            header.Children.Add(label);
            _stack.Children.Add(header);

            if (!string.IsNullOrEmpty(description))
            {
                var note = new TextBlock
                {
                    Text = description,
                    FontSize = 12,
                    Foreground = UiKit.Brush(palette.TextSecondary),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(SettingsUi.CardPadding + 23, 0, SettingsUi.CardPadding, 8),
                };
                _stack.Children.Add(note);
            }
        }

        Root = new Border
        {
            Background = UiKit.Brush(palette.CardBackground),
            BorderBrush = UiKit.Brush(palette.CardStroke),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 0, 12),
            Child = _stack,
        };
    }

    public Border Root { get; }

    /// <summary>普通行：图标 + 标题 / 说明 + 控件；给 expandable 时整行可展开。</summary>
    public SettingsCard Row(string title, string? description = null, FrameworkElement? control = null,
        FrameworkElement? expandable = null, double controlMinWidth = 0, string? glyph = null)
    {
        var hasGlyph = !string.IsNullOrEmpty(glyph);

        var header = new Grid
        {
            Padding = new Thickness(SettingsUi.CardPadding, 10, SettingsUi.CardPadding, 10),
            ColumnSpacing = 12,
        };

        var column = 0;
        if (hasGlyph)
        {
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = UiKit.Glyph(glyph!, 16, _palette.TextSecondary);
            Grid.SetColumn(icon, column);
            header.Children.Add(icon);
            column++;
        }

        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var textColumn = column;
        column++;

        if (control is not null)
        {
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }
        if (expandable is not null)
        {
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 14,
            Foreground = UiKit.Brush(_palette.TextPrimary),
            TextWrapping = TextWrapping.Wrap,
        });
        if (!string.IsNullOrEmpty(description))
        {
            text.Children.Add(new TextBlock
            {
                Text = description,
                FontSize = 12,
                Foreground = UiKit.Brush(_palette.TextSecondary),
                // 说明保持单行：不换行也不设最大宽度，交给外层按需横向排布
                TextWrapping = TextWrapping.NoWrap,
                HorizontalAlignment = HorizontalAlignment.Left,
            });
        }
        Grid.SetColumn(text, textColumn);
        header.Children.Add(text);

        if (control is not null)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            if (controlMinWidth > 0) control.MinWidth = controlMinWidth;
            Grid.SetColumn(control, column);
            header.Children.Add(control);
            column++;
        }
        if (expandable is not null)
        {
            var chevron = UiKit.Glyph(Glyphs.ChevronDown, 12, _palette.TextSecondary);
            chevron.Padding = new Thickness(6, 4, 6, 4);
            Grid.SetColumn(chevron, column);
            header.Children.Add(chevron);
        }

        AddRow(header);

        if (expandable is null) return this;

        var detail = new StackPanel { Visibility = Visibility.Collapsed };
        detail.Children.Add(SettingsUi.Divider(_palette));
        detail.Children.Add(new Border
        {
            Child = expandable,
            Padding = new Thickness(SettingsUi.CardPadding, 10, SettingsUi.CardPadding, 12),
        });
        _stack.Children.Add(detail);

        var chevronGlyph = header.Children[^1] as TextBlock;
        void Toggle()
        {
            var show = detail.Visibility == Visibility.Collapsed;
            detail.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (chevronGlyph is not null) chevronGlyph.Text = show ? Glyphs.ChevronUp : Glyphs.ChevronDown;
        }

        if (chevronGlyph is not null)
        {
            chevronGlyph.Tapped += (_, e) => { e.Handled = true; Toggle(); };
        }
        text.Tapped += (_, e) => { e.Handled = true; Toggle(); };

        return this;
    }

    /// <summary>自定义行：调用方自己排版，内外边距已由卡片处理。</summary>
    public SettingsCard Raw(UIElement row)
    {
        AddRow(row);
        return this;
    }

    /// <summary>卡片内的说明文字（无控件行）。</summary>
    public SettingsCard Note(string text)
    {
        AddRow(new Border
        {
            Padding = new Thickness(SettingsUi.CardPadding, 10, SettingsUi.CardPadding, 12),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 12,
                Foreground = UiKit.Brush(_palette.TextSecondary),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 17,
            },
        });
        return this;
    }

    private void AddRow(UIElement row)
    {
        if (_hasRow) _stack.Children.Add(SettingsUi.Divider(_palette));
        _stack.Children.Add(row);
        _hasRow = true;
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
    public const string Color = "\uE790";
    public const string Brightness = "\uE706";
    public const string Contrast = "\uE793";
    public const string Volume = "\uE767";
    public const string Info = "\uE946";
    public const string Power = "\uE7E8";
    // 以下取自 PiezzaKey 设置页实际使用的码点，语义已在其界面上验证
    public const string Window = "\uE81E";
    public const string View = "\uE7B3";
    public const string Globe = "\uE774";
    public const string Edit = "\uE70F";
    public const string Behavior = "\uE7C1";
    public const string Diagnostic = "\uE9D9";
    public const string Anim = "\uE768";
    public const string Lock = "\uE72E";
    public const string Save = "\uE74E";
    public const string IconSize = "\uE8B9";
    public const string Sync = "\uE71B";
}
