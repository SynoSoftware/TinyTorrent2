using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Syno.TinyTorrent.Shell;
using SubtitleSettings = Syno.TinyTorrent.Subtitles.Settings;

namespace Syno.TinyTorrent.Settings;

public sealed partial class SettingsPage
{
    private async void OnDatabaseExpanding(Expander sender, ExpanderExpandingEventArgs args) =>
        await Model.RefreshStatistics();

    private void RefreshSubtitleCoverage()
    {
        if (SubtitlesContent?.Content is SubtitleSettings subtitles)
            subtitles.Coverage = Model.SubtitleCoverage;
    }

    private void RefreshSubtitles()
    {
        RefreshSubtitleCoverage();
        var visible = IsLoaded && Main.Navigation.Current == WindowPage.Settings;
        // Windows and other programs change these while Settings is hidden, and
        // hiding the page does not unload it.
        if (visible && !_visible)
        {
            _ = Model.RefreshAdapters();
            _ = Model.Registration.Observe();
        }
        _visible = visible;
        if (visible && _category == PluginsCategory)
            Model.ShowPlugins(database: _showAdvanced);
        else
            Model.HidePlugins();
        _automatic?.Attach(Main.Subtitles);
        _automatic?.SetVisible(visible && _category is null);
        if (SubtitlesContent?.Content is SubtitleSettings content)
        {
            content.SetVisible(visible && _category == PluginsCategory);
            content.Attach(Main.Subtitles);
        }
    }
}
