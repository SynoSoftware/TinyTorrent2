using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Syno.TinyTorrent.Controls;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shell;

namespace Syno.TinyTorrent.Settings;

public sealed partial class SettingsPage
{
    // Page is the category whose page shows the link; null for Home.
    private readonly List<(
        SettingsLink Button,
        string Key,
        Func<string> Value,
        NavigationViewItem? Page
    )> _links = [];
    private readonly TurnCallback _home;

    private void InitializeHome()
    {
        HomeGrid.PrimaryWidth = new GridLength(1, GridUnitType.Star);
        HomeGrid.SecondaryWidth = new GridLength(1, GridUnitType.Star);
        var integration = new WindowsIntegration(Model);
        integration.Section.Style = (Style)Resources["SettingsHomeGroupStyle"];
        HomeIntegrationContent.Content = integration;
        HomeThemeContent.Content = new ThemePicker(Model);
        AddLink(
            HomeDownloads,
            "files",
            () =>
                Main.ShowsFreeSpace
                    ? Model.Destination.ConfirmedText + " · " + Main.FreeSpaceStatus
                    : Model.Destination.ConfirmedText ?? Strings.NoValue,
            new(SettingsCategory.Transfers, "download_locations"),
            Syno.Segoe.Folder
        );
        AddLink(
            HomeDownloads,
            "limits",
            () => Main.LimitsSummary,
            new(SettingsCategory.Limits, "limit_mode"),
            Syno.Segoe.SlidersHorizontal
        );
        AddLink(
            HomeDownloads,
            "seeding",
            () => Model.SeedingSummary,
            new(SettingsCategory.Transfers, "seeding"),
            Syno.Segoe.Upload
        );
        AddLink(
            HomeAppearance,
            "home_language",
            () => Model.Text.LanguageName(Model.Text.Language),
            new(SettingsCategory.Appearance, "language"),
            Syno.Segoe.Languages
        );
        AddLink(
            HomeLibrary,
            "video_information",
            () => Model.VideoProvider,
            new(SettingsCategory.Plugins, "video_provider"),
            Syno.Segoe.Film
        );
        _automatic = new Syno.TinyTorrent.Subtitles.Automatic(
            Model.Text,
            ReportSubtitles,
            home: true
        )
        {
            Margin = new Thickness(16, 0, 16, 0),
        };
        HomeLibrary.Children.Add(_automatic);
        AddLink(
            HomeLibrary,
            "subtitles",
            () =>
                Main.Subtitles is { } acquisition
                    ? acquisition.SupplierId
                        + " · "
                        + string.Join(
                            ", ",
                            acquisition.EffectiveLanguages.Select(Model.Text.LanguageName)
                        )
                    : Strings.NoValue,
            new(SettingsCategory.Plugins, "subtitle_supplier"),
            Syno.Segoe.Captions
        );
        AddLink(
            HomeNetwork,
            "network_interface",
            () => Model.SelectedAdapter?.Text ?? Strings.NoValue,
            new(SettingsCategory.Network, "network_interface"),
            Syno.Segoe.Network
        );
        AddLink(
            HomeNetwork,
            "proxy_server",
            () => Model.Proxy.Summary,
            new(SettingsCategory.Network, "proxy"),
            Syno.Segoe.Globe
        );
        AddLink(
            HomeNetwork,
            "encryption",
            () => Model.EncryptionSummary,
            new(SettingsCategory.Network, "connection_encryption"),
            Syno.Segoe.Shield
        );
        AddLink(
            HomeSchedule,
            "weekly_schedule",
            () => Main.ScheduleSummary,
            new(SettingsCategory.Schedule, "weekly_schedule"),
            Syno.Segoe.CalendarClock
        );
        var corners = (CornerRadius)Application.Current.Resources["ControlCornerRadius"];
        foreach (
            var panel in new[]
            {
                HomeDownloads,
                HomeAppearance,
                HomeLibrary,
                HomeNetwork,
                HomeSchedule,
            }
        )
        {
            var last = (Button)panel.Children[^1];
            last.BorderThickness = new Thickness(0);
            last.CornerRadius = new CornerRadius(0, 0, corners.BottomRight, corners.BottomLeft);
        }
    }

    private void AddLink(
        StackPanel panel,
        string key,
        Func<string> value,
        SettingTarget target,
        string glyph
    )
    {
        var button = new SettingsLink
        {
            Style =
                panel == RelatedLinks
                    ? (Style)Application.Current.Resources["TinyTorrentSettingsLinkStyle"]
                : panel == QueueRows ? (Style)Resources["SettingsRowLinkStyle"]
                : (Style)Resources["SettingsHomeLinkStyle"],
            Glyph = glyph,
        };
        button.Click += async (_, _) => await Open(target);
        panel.Children.Add(button);
        // Links are added while their page loads.
        _links.Add((button, key, value, _category));
    }

    private void QueueHome()
    {
        if (!IsLoaded || Main.Navigation.Current != WindowPage.Settings)
        {
            return;
        }
        _home.Request();
    }

    private void RefreshHome()
    {
        if (!IsLoaded || Main.Navigation.Current != WindowPage.Settings)
            return;
        foreach (var (button, key, value, page) in _links)
        {
            if (page != _category)
                continue;
            button.Header = Model.Text.Get("settings", key);
            button.Summary = value();
        }
    }
}
