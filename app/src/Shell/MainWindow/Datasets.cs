using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Syno.TinyTorrent.Shared;

namespace Syno.TinyTorrent.Shell;

// The dialogs that every downloaded dataset shares, worded by the dataset's
// text section.
public sealed partial class MainWindow
{
    // Settings opens this dialog when the person chooses a provider whose
    // data is not downloaded, and when the person updates installed data,
    // which states the data's age. The download that start begins continues
    // after the dialog closes, and Settings shows its progress.
    private async Task ConfirmDownload(DataDownload download, Func<Task> start)
    {
        var installed = download.Installed;
        var current = download.IsCurrent;
        var section = download.Section;
        var dialog = new Dialog { IsPrimaryButtonEnabled = download.CanStart };
        void Follow(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName is nameof(DataDownload.CanStart) or "")
            {
                dialog.IsPrimaryButtonEnabled = download.CanStart;
            }
        }
        download.PropertyChanged += Follow;
        dialog.PrimaryButtonClick += (sender, args) =>
        {
            args.Cancel = !download.CanStart;
            if (!args.Cancel)
            {
                _ = start();
            }
        };
        try
        {
            await Confirm(
                dialog,
                () =>
                    installed is null
                        ? new DialogLabels(
                            Model.Text.Get(section, "download_title"),
                            Segoe.Database,
                            new DialogButton(
                                Model.Text.Get(section, "download"),
                                Segoe.Download,
                                Model.Text.Get(section, "download_tip")
                            )
                        )
                        : new DialogLabels(
                            Model.Text.Get(section, "update_title"),
                            Segoe.Database,
                            new DialogButton(
                                Model.Text.Get(section, "update"),
                                Segoe.Download,
                                Model.Text.Get(section, "update_tip")
                            )
                        ),
                () =>
                {
                    if (installed is null)
                    {
                        return Lines(
                            (string[])[Model.Text.Get(section, "download_body")],
                            (string[])[
                                Model.Text.Get(section, "download_local"),
                                Model.Text.Get(section, "preparation_time"),
                            ]
                        );
                    }
                    // Current data says so, as the dataset's IsCurrent explains;
                    // data less than a week old notes that little has changed.
                    var days = DatasetRow.Age(installed);
                    var body =
                        current ? Model.Text.Get(section, "update_current")
                        : days < 7 ? Model.Text.FormatCount(section, "update_recent", days)
                        : Model.Text.Format(section, "update_age", days);
                    return Lines(
                        (string[])[body],
                        (string[])[
                            Model.Text.Get(section, "update_frequency"),
                            Model.Text.Get(section, "preparation_time"),
                        ]
                    );
                }
            );
        }
        finally
        {
            download.PropertyChanged -= Follow;
        }
    }

    private Task<bool> ConfirmDataDeletion(string section, long size, Func<Task>? delete = null) =>
        Confirm(
            new Dialog(),
            () =>
                new DialogLabels(
                    Model.Text.Get(section, "delete_title"),
                    Segoe.Database,
                    DialogButton.Delete(Model.Text, Model.Text.Get(section, "delete_tip"))
                ),
            () =>
                Lines(
                    (string[])[Model.Text.Format(section, "delete_body", Model.Text.Bytes(size))],
                    (string[])[
                        Model.Text.Get(section, "delete_kept"),
                        Model.Text.Get(section, "restore_time"),
                        Model.Text.Get(section, "preparation_time"),
                    ]
                ),
            delete
        );
}
