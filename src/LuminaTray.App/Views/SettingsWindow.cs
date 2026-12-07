using System.Reflection;
using LuminaTray.App.Services;
using LuminaTray.Core.Services;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;

namespace LuminaTray.App.Views;

/// <summary>设置窗口：常规、外观、全局快捷键、关于。</summary>
internal sealed class SettingsWindow : Window
{
    private readonly SettingsStore _settings;
    private readonly Palette _palette;
    private readonly Action _onAppearanceChanged;
    private readonly Func<int, HotkeyBinding, bool> _tryBind;
    private readonly Border _root;
    private readonly TextBlock _hintText;
    private Button? _upButton;
    private Button? _downButton;
    private int _recording;

    public SettingsWindow(
        SettingsStore settings,
        Func<int, HotkeyBinding, bool> tryBind,
        Action onAppearanceChanged)
    {
        _settings = settings;
        _tryBind = tryBind;
        _onAppearanceChanged = onAppearanceChanged;
        _palette = Palette.For(WindowFx.IsDarkTheme(settings.Current.Theme));

        Title = $"{Strings.T("app_name")} · {Strings.T("settings")}";
        AppWindow.Resize(new Windows.Graphics.SizeInt32(660, 800));
        CenterOnPrimary(660, 800);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));

        _hintText = UiKit.Text(Strings.T("hotkey_hint"), 11, _palette.TextSecondary);

        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(SectionHeader(Strings.T("general")));
        content.Children.Add(ToggleRow(Strings.T("start_with_windows"), null, StartupRegistrar.IsEnabled(),
            value =>
            {
                _settings.Update(s => s.StartWithWindows = value);
                StartupRegistrar.SetEnabled(value);
                _settings.SaveNow();
            }));
        content.Children.Add(ToggleRow(Strings.T("restore_on_startup"), null, _settings.Current.RestoreBrightnessOnStartup,
            value => _settings.Update(s => s.RestoreBrightnessOnStartup = value)));
        content.Children.Add(ToggleRow(Strings.T("sync_brightness"), null, _settings.Current.SyncBrightness,
            value => _settings.Update(s => s.SyncBrightness = value)));
        content.Children.Add(ToggleRow(Strings.T("show_extended"), null, _settings.Current.ShowContrastAndVolume,
            value => _settings.Update(s => s.ShowContrastAndVolume = value)));
        content.Children.Add(StepRow());

        content.Children.Add(SectionHeader(Strings.T("appearance")));
        content.Children.Add(ThemeRow());
        content.Children.Add(LanguageRow());

        content.Children.Add(SectionHeader(Strings.T("hotkeys")));
        content.Children.Add(HotkeyRows());
        content.Children.Add(_hintText);

        content.Children.Add(SectionHeader(Strings.T("about")));
        content.Children.Add(AboutBlock());

        var scroll = new ScrollViewer
        {
            Content = new Border { Padding = new Thickness(22, 8, 22, 24), Child = content },
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            // 关掉水平滚动，否则 ScrollViewer 会用无限宽度测量内容，行会被撑出窗口外
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        _root = new Border
        {
            Child = scroll,
            Background = UiKit.Brush(_palette.PanelBackground),
        };
        WindowFx.ApplyTheme(_root, settings.Current.Theme);
        _root.PreviewKeyDown += OnPreviewKeyDown;
        Content = _root;

        RefreshHotkeyButtons();
    }

    private void CenterOnPrimary(int widthPx, int heightPx)
    {
        var area = Microsoft.UI.Windowing.DisplayArea.Primary.WorkArea;
        AppWindow.Move(new Windows.Graphics.PointInt32(
            area.X + (area.Width - widthPx) / 2,
            area.Y + Math.Max(0, (area.Height - heightPx) / 2)));
    }

    private TextBlock SectionHeader(string text)
    {
        var header = UiKit.Text(text, 13, _palette.TextSecondary, semiBold: true);
        header.Margin = new Thickness(2, 8, 0, 0);
        return header;
    }

    private Border ToggleRow(string title, string? subtitle, bool value, Action<bool> onChanged)
    {
        var toggle = new ToggleSwitch { IsOn = value, OnContent = "", OffContent = "" };
        toggle.Toggled += (_, _) => onChanged(toggle.IsOn);
        return Row(title, subtitle, toggle);
    }

    private Border Row(string title, string? subtitle, FrameworkElement control)
    {
        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(UiKit.Text(title, 13, _palette.TextPrimary));
        if (subtitle is not null) text.Children.Add(UiKit.Text(subtitle, 11, _palette.TextSecondary));
        Grid.SetColumn(text, 0);
        grid.Children.Add(text);

        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);

        return UiKit.Card(grid, _palette, new Thickness(14, 10, 14, 10));
    }

    private Border StepRow()
    {
        var box = new NumberBox
        {
            Value = _settings.Current.BrightnessStep,
            Minimum = 1,
            Maximum = 25,
            SmallChange = 1,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            Width = 120,
        };
        box.ValueChanged += (_, e) =>
        {
            if (double.IsNaN(e.NewValue)) return;
            _settings.Update(s => s.BrightnessStep = (int)Math.Round(e.NewValue));
        };
        return Row(Strings.T("step"), null, box);
    }

    private Border ThemeRow()
    {
        var combo = new ComboBox { Width = 170 };
        combo.Items.Add(Strings.T("theme_system"));
        combo.Items.Add(Strings.T("theme_light"));
        combo.Items.Add(Strings.T("theme_dark"));
        combo.SelectedIndex = _settings.Current.Theme switch { "light" => 1, "dark" => 2, _ => 0 };
        combo.SelectionChanged += (_, _) =>
        {
            var theme = combo.SelectedIndex switch { 1 => "light", 2 => "dark", _ => "system" };
            _settings.Update(s => s.Theme = theme);
            _settings.SaveNow();
            _onAppearanceChanged();
        };
        return Row(Strings.T("theme"), null, combo);
    }

    private Border LanguageRow()
    {
        var combo = new ComboBox { Width = 170 };
        combo.Items.Add("简体中文");
        combo.Items.Add("English");
        combo.SelectedIndex = Strings.IsChinese ? 0 : 1;
        combo.SelectionChanged += (_, _) =>
        {
            var language = combo.SelectedIndex == 1 ? "en-US" : "zh-CN";
            _settings.Update(s => s.Language = language);
            _settings.SaveNow();
            Strings.SetLanguage(language);
            _onAppearanceChanged();
        };
        return Row(Strings.T("language"), null, combo);
    }

    private UIElement HotkeyRows()
    {
        _upButton = HotkeyButton(() => StartRecording(1));
        _downButton = HotkeyButton(() => StartRecording(2));

        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(Row(Strings.T("hotkey_up"), null, _upButton));
        stack.Children.Add(Row(Strings.T("hotkey_down"), null, _downButton));
        return stack;
    }

    private Button HotkeyButton(Action startRecording)
    {
        var button = new Button
        {
            Width = 190,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Content = "—",
        };
        button.Click += (_, _) => startRecording();
        return button;
    }

    private Border AboutBlock()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(UiKit.Text($"{Strings.T("version")} {version}", 12, _palette.TextPrimary));
        stack.Children.Add(UiKit.Text(Strings.T("license"), 11, _palette.TextSecondary));
        stack.Children.Add(UiKit.Text(Strings.T("credits"), 11, _palette.TextSecondary));
        stack.Children.Add(UiKit.Text(Strings.T("source_note"), 11, _palette.TextSecondary));
        return UiKit.Card(stack, _palette, new Thickness(14, 12, 14, 12));
    }

    private void StartRecording(int slot)
    {
        _recording = slot;
        var button = slot == 1 ? _upButton : _downButton;
        if (button is not null)
        {
            button.Content = Strings.T("recording");
            button.Focus(FocusState.Programmatic);
        }
    }

    private void CancelRecording()
    {
        _recording = 0;
        RefreshHotkeyButtons();
        _hintText.Text = Strings.T("hotkey_hint");
    }

    private void RefreshHotkeyButtons()
    {
        if (_upButton is not null) _upButton.Content = HotkeyText.Format(_settings.Current.BrightnessUp);
        if (_downButton is not null) _downButton.Content = HotkeyText.Format(_settings.Current.BrightnessDown);
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_recording == 0) return;
        e.Handled = true;

        var key = (uint)e.Key;
        if (key == 0x1B || HotkeyBinding.IsModifierOnly(key)) return;

        var modifiers = CurrentModifiers();
        if (modifiers == 0 && key is 0x0D or 0x20) return;

        var binding = new HotkeyBinding { Modifiers = modifiers, Key = key };
        if (!_tryBind(_recording, binding))
        {
            _hintText.Text = Strings.T("hotkey_conflict");
            return;
        }

        _recording = 0;
        _hintText.Text = Strings.T("hotkey_hint");
        RefreshHotkeyButtons();
    }

    private static uint CurrentModifiers()
    {
        uint modifiers = 0;
        if (IsDown(VirtualKey.Control)) modifiers |= Services.NativeShell.ModControl;
        if (IsDown(VirtualKey.Menu)) modifiers |= Services.NativeShell.ModAlt;
        if (IsDown(VirtualKey.Shift)) modifiers |= Services.NativeShell.ModShift;
        if (IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows)) modifiers |= Services.NativeShell.ModWin;
        return modifiers;
    }

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
}
