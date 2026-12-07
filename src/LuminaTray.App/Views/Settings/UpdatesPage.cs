using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LuminaTray.App.Views.Settings;

internal static class UpdatesPage
{
    private const string Repository = "xieqsei/lumina-tray";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    public static UIElement Build(SettingsContext context)
    {
        var palette = context.Palette;
        var settings = context.Settings;
        var page = SettingsUi.Page();

        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

        page.Children.Add(SettingsUi.SectionTitle(Strings.T("u_title"), palette));
        page.Children.Add(SettingsUi.Body(Strings.T("u_version", version), palette));

        var status = UiKit.Text(string.Empty, 12, palette.TextSecondary);
        status.TextWrapping = TextWrapping.Wrap;

        var statusCard = SettingsUi.Card(status, palette);
        statusCard.Margin = new Thickness(0, 4, 0, 6);
        statusCard.Visibility = Visibility.Collapsed;

        var channelItems = new[] { Strings.T("u_stable"), Strings.T("u_beta") };
        var channelIndex = settings.UpdateChannel == "beta" ? 1 : 0;

        page.Children.Add(SettingsUi.Row(palette, Strings.T("u_auto_title"), Strings.T("u_auto_desc"),
            SettingsUi.Toggle(settings.CheckForUpdates, palette, value =>
            {
                context.Update(s => s.CheckForUpdates = value);
                context.Save();
            })));

        page.Children.Add(SettingsUi.Row(palette, Strings.T("u_channel"), null,
            SettingsUi.Combo(palette, channelItems, channelIndex, index =>
            {
                context.Update(s => s.UpdateChannel = index == 1 ? "beta" : "stable");
                context.Save();
            })));

        page.Children.Add(SettingsUi.Row(palette, Strings.T("u_check"), null,
            SettingsUi.LinkButton(Strings.T("u_check"), palette, async () =>
            {
                statusCard.Visibility = Visibility.Visible;
                status.Text = Strings.T("u_checking");
                try
                {
                    var latest = await CheckLatestAsync(version);
                    if (latest is null)
                    {
                        status.Text = Strings.T("u_latest");
                        return;
                    }
                    status.Text = Strings.T("u_available", latest);
                }
                catch (Exception ex)
                {
                    Core.Services.Log.Write($"检查更新失败: {ex.Message}");
                    status.Text = Strings.T("u_failed", ex.Message);
                }
            })));

        page.Children.Add(statusCard);

        page.Children.Add(SettingsUi.Row(palette, Strings.T("u_repo"), $"https://github.com/{Repository}",
            SettingsUi.LinkButton(Strings.T("u_open"), palette, () =>
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = $"https://github.com/{Repository}/releases",
                        UseShellExecute = true,
                    });
                }
                catch (Exception ex)
                {
                    Core.Services.Log.Write($"打开链接失败: {ex.Message}");
                }
            })));

        return page;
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
