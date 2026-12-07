using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace LuminaTray.App.Views.Settings;

/// <summary>
/// 「关于」页，版式照 PiezzaKey 的关于页：品牌区居中在顶，信息卡用「标签 + 值」两列，
/// 操作区是两列等宽卡片（按钮 + 下方说明），分区标题放在卡片外面。
/// </summary>
internal static class UpdatesPage
{
    private const string Repository = "xieqsei/lumina-tray";
    private const string Homepage = "https://github.com/xieqsei/lumina-tray";
    private const string Releases = "https://github.com/xieqsei/lumina-tray/releases";
    private const string TwinkleTray = "https://github.com/xanderfrangos/twinkle-tray";
    private const string Mail = "xieqsei@qq.com";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    public static UIElement Build(SettingsContext context)
    {
        var palette = context.Palette;
        var settings = context.Settings;

        // 内容居中、限宽 760（同 PiezzaKey 的关于页）
        var root = new StackPanel
        {
            MaxWidth = 760,
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

        // ------------------------------------------------------------ 品牌区

        // 品牌图标用应用主图标（徽章），按主题取深/浅两个版本
        var icon = new Image
        {
            Width = 64,
            Height = 64,
            HorizontalAlignment = HorizontalAlignment.Center,
            Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets",
                palette.IsDark ? "logo-light.png" : "logo-dark.png"))),
        };

        var brand = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Spacing = 6,
            Margin = new Thickness(0, 12, 0, 20),
        };
        brand.Children.Add(icon);
        brand.Children.Add(new TextBlock
        {
            Text = "Lumina Tray",
            FontFamily = UiKit.FontDisplay,
            FontSize = 28,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiKit.Brush(palette.TextPrimary),
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        brand.Children.Add(Caption(palette, Strings.T("about_version", version)));
        root.Children.Add(brand);

        // ------------------------------------------------------------ 作者

        var info = new StackPanel { Spacing = 8 };
        info.Children.Add(InfoRow(palette, Strings.T("about_author"), Value(palette, "大青蟹")));
        info.Children.Add(InfoRow(palette, Strings.T("about_email"), Link($"mailto:{Mail}", Mail)));
        info.Children.Add(InfoRow(palette, Strings.T("about_project"), Link(Homepage, "github.com/xieqsei/lumina-tray")));
        root.Children.Add(Card(palette, info));

        // ------------------------------------------------------------ 操作：检查更新 / 打开发布页面

        var checkButton = new Button
        {
            Content = Strings.T("u_check"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var releasesButton = new Button
        {
            Content = Strings.T("u_open"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        releasesButton.Click += (_, _) => OpenUrl(Releases);

        var actions = new Grid { ColumnSpacing = 8 };
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var checkCard = Card(palette, new StackPanel
        {
            Spacing = 4,
            Children =
            {
                checkButton,
                Caption(palette, Strings.T("about_check_desc")),
            },
        });
        Grid.SetColumn(checkCard, 0);
        actions.Children.Add(checkCard);

        var releasesCard = Card(palette, new StackPanel
        {
            Spacing = 4,
            Children =
            {
                releasesButton,
                Caption(palette, Strings.T("about_releases_desc")),
            },
        });
        Grid.SetColumn(releasesCard, 1);
        actions.Children.Add(releasesCard);
        root.Children.Add(actions);

        // 检查结果：平时不占位，点「检查更新」后才出现（同 PiezzaKey 的 InfoBar 用法）
        var status = new InfoBar { IsOpen = false, IsClosable = true, Margin = new Thickness(0, 0, 0, 8) };
        root.Children.Add(status);

        checkButton.Click += async (_, _) =>
        {
            checkButton.IsEnabled = false;
            status.IsOpen = true;
            status.Severity = InfoBarSeverity.Informational;
            status.Message = Strings.T("u_checking");
            try
            {
                var latest = await CheckLatestAsync(version);
                if (latest is null)
                {
                    status.Severity = InfoBarSeverity.Success;
                    status.Message = Strings.T("u_latest");
                }
                else
                {
                    status.Severity = InfoBarSeverity.Informational;
                    status.Message = Strings.T("u_available", latest);
                }
            }
            catch (Exception ex)
            {
                Core.Services.Log.Write($"检查更新失败: {ex.Message}");
                status.Severity = InfoBarSeverity.Error;
                status.Message = Strings.T("u_failed", ex.Message);
            }
            finally
            {
                checkButton.IsEnabled = true;
            }
        };

        // ------------------------------------------------------------ 功能简介

        root.Children.Add(SettingsUi.SectionTitle(palette, Strings.T("about_features")));
        root.Children.Add(Card(palette, new TextBlock
        {
            Text = Strings.T("about_features_body"),
            FontSize = 14,
            Foreground = UiKit.Brush(palette.TextPrimary),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 22,
        }));

        // ------------------------------------------------------------ 更新设置

        root.Children.Add(SettingsUi.SectionTitle(palette, Strings.T("u_title")));

        var updates = SettingsUi.Card(palette);
        updates.Row(Strings.T("u_auto_title"), Strings.T("u_auto_desc"),
            SettingsUi.Toggle(settings.CheckForUpdates, value =>
            {
                context.Update(s => s.CheckForUpdates = value);
                context.Save();
            }), glyph: Glyphs.Update);

        var channelItems = new[] { Strings.T("u_stable"), Strings.T("u_beta") };
        var channelIndex = settings.UpdateChannel == "beta" ? 1 : 0;
        updates.Row(Strings.T("u_channel"), null,
            SettingsUi.Combo(channelItems, channelIndex, index =>
            {
                context.Update(s => s.UpdateChannel = index == 1 ? "beta" : "stable");
                context.Save();
            }), glyph: Glyphs.Update);
        root.Children.Add(updates.Root);

        // ------------------------------------------------------------ 相关项目

        root.Children.Add(SettingsUi.SectionTitle(palette, Strings.T("about_related")));
        root.Children.Add(Card(palette, new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new TextBlock
                {
                    Text = Strings.T("about_related_desc"),
                    FontSize = 14,
                    Foreground = UiKit.Brush(palette.TextPrimary),
                    TextWrapping = TextWrapping.Wrap,
                },
                Link(TwinkleTray, "github.com/xanderfrangos/twinkle-tray"),
            },
        }));

        return root;
    }

    // ---------------------------------------------------------------- 版式部件

    /// <summary>关于页卡片：圆角 8、1px 边框、内边距 16、下边距 8（同 PiezzaKey 的 AboutCard）。</summary>
    private static Border Card(Palette palette, UIElement child) => new()
    {
        Background = UiKit.Brush(palette.CardBackground),
        BorderBrush = UiKit.Brush(palette.CardStroke),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(16),
        Margin = new Thickness(0, 0, 0, 8),
        Child = child,
    };

    /// <summary>说明文字：12px、主文本色降到 70%（同 PiezzaKey 的 AboutCaption）。</summary>
    private static TextBlock Caption(Palette palette, string text) => new()
    {
        Text = text,
        FontSize = 12,
        Foreground = UiKit.Brush(palette.TextPrimary),
        Opacity = 0.7,
        TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>「标签 + 值」两列（同 PiezzaKey 的关于页信息行）。</summary>
    private static Grid InfoRow(Palette palette, string label, FrameworkElement value)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var text = new TextBlock
        {
            Text = label,
            FontSize = 14,
            Foreground = UiKit.Brush(palette.TextPrimary),
            Opacity = 0.7,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(text, 0);
        grid.Children.Add(text);

        value.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(value, 1);
        grid.Children.Add(value);
        return grid;
    }

    private static TextBlock Value(Palette palette, string text) => new()
    {
        Text = text,
        FontSize = 14,
        Foreground = UiKit.Brush(palette.TextPrimary),
        TextWrapping = TextWrapping.Wrap,
    };

    private static HyperlinkButton Link(string uri, string content) => new()
    {
        Content = content,
        NavigateUri = new Uri(uri),
        Padding = new Thickness(0),
        FontSize = 14,
    };

    private static void OpenUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Core.Services.Log.Write($"打开链接失败: {ex.Message}");
        }
    }

    /// <summary>返回比当前版本更新的版本号；已是最新则返回 null。</summary>
    private static async Task<string?> CheckLatestAsync(string current)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.Add("User-Agent", "LuminaTray");

        using var response = await Http.SendAsync(request);
        if (!response.IsSuccessStatusCode) return null;

        var json = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("tag_name", out var tag)) return null;

        var tagName = tag.GetString()?.TrimStart('v', 'V') ?? string.Empty;
        if (!Version.TryParse(tagName, out var remote)) return null;
        return Version.TryParse(current, out var local) && remote <= local ? null : tagName;
    }
}
