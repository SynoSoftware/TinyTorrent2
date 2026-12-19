using Microsoft.UI.Xaml;

namespace Syno.TinyTorrent.Controls;

public static class Progress
{
    public static Style SelectStyle(bool muted) =>
        (Style)
            Application.Current.Resources[
                muted ? "TinyTorrentMutedProgressStyle" : "TinyTorrentProgressStyle"
            ];

    // The fill of the light bar that torrent rows draw instead of a ProgressBar.
    // An error wins over muting, as the ProgressBar's error state does.
    public static Style SelectFill(bool muted, bool error) =>
        (Style)
            Application.Current.Resources[
                error ? "TinyTorrentErrorProgressFillStyle"
                : muted ? "TinyTorrentMutedProgressFillStyle"
                : "TinyTorrentProgressFillStyle"
            ];

    // The light bar's two columns: the filled share of the bar and the rest.
    public static GridLength Filled(double progress) =>
        new(Math.Clamp(progress, 0, 1), GridUnitType.Star);

    public static GridLength Remaining(double progress) =>
        new(1 - Math.Clamp(progress, 0, 1), GridUnitType.Star);
}
