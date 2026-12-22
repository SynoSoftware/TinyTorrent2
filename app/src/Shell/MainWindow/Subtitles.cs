using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Subtitles;

namespace Syno.TinyTorrent.Shell;

public sealed partial class MainWindow
{
    private async Task DownloadSubtitles(IReadOnlySet<long> entries)
    {
        if (Model.Subtitles is not { } subtitles)
            return;
        await Interact(async interaction =>
        {
            interaction.Restore = () => DownloadSubtitles(entries);
            var content = new Batch(
                Model.Text,
                (error, key) => Model.Notifications.Report(error, key, null, null),
                entries
            )
            {
                MinWidth = 480,
            };
            content.Attach(subtitles);
            content.SetVisible(true);
            var dialog = new Dialog { Content = content };
            DialogLabels Labels() =>
                new(
                    Model.Text.Get("subtitles", "download_title"),
                    Segoe.Captions,
                    new DialogButton(content.ActionText, content.ActionGlyph, content.ActionHint)
                )
                {
                    Close = DialogButton.Close(Model.Text),
                };
            content.PropertyChanged += (_, _) =>
            {
                dialog.IsPrimaryButtonEnabled = content.CanAct;
                ShowLabels(dialog, Labels());
            };
            dialog.PrimaryButtonClick += async (_, args) =>
            {
                args.Cancel = true;
                await content.Act();
            };
            try
            {
                await ShowDialog(interaction, dialog, Labels, content.Refresh);
                if (interaction.State == DialogState.Open)
                    interaction.Resolve();
            }
            finally
            {
                content.SetVisible(false);
            }
            return true;
        });
    }

    // Opens the account of supplierId, or of the saved supplier. Saving makes
    // it the saved supplier, so a supplier and its account take effect together.
    private async Task ShowSupplier(SubtitleSupplier? supplierId = null)
    {
        if (
            Model.Subtitles is not { } subtitles
            || subtitles.GetSupplier(supplierId ?? subtitles.SupplierId) is not { } supplier
        )
            return;
        var name = supplier.SupplierId.ToString();
        var saved = subtitles.Edit(supplier.SupplierId);
        await ShowAccount(
            new AccountDialog(
                Model.Text,
                name,
                supplier.Access,
                supplier.HasBuiltInKey,
                saved.Input,
                async input =>
                {
                    await subtitles.Save(saved with { Input = input });
                    try
                    {
                        await Model.Features.RetrySubtitles();
                    }
                    catch (Exception error)
                    {
                        Model.Notifications.Report(error);
                    }
                },
                supplier.Available
                    ? async (input, cancellation) =>
                    {
                        try
                        {
                            await subtitles.Check(saved with { Input = input }, cancellation);
                            if (!cancellation.IsCancellationRequested)
                                Model.Notifications.ShowOutcome("subtitles", "connected", name);
                        }
                        catch (OperationCanceledException)
                        {
                            System.Diagnostics.Debug.WriteLine(
                                $"Subtitle account check cancelled ({supplier.SupplierId})."
                            );
                        }
                        catch (Exception error) when (!cancellation.IsCancellationRequested)
                        {
                            Model.Notifications.Report(
                                error,
                                "failed_subtitle_check",
                                () => name,
                                null
                            );
                        }
                    }
                    : null
            )
        );
    }

    private async Task ChooseSubtitle(long entryId, ChoiceDialog? content = null)
    {
        if (Model.Subtitles is not { } subtitles)
            return;
        content ??= new ChoiceDialog(new ChoiceDraft(Model.Text, subtitles, entryId));
        var draft = content.Draft;
        await Interact(async interaction =>
        {
            interaction.Restore = () => ChooseSubtitle(entryId, content);
            var dialog = new Dialog { Content = content };
            dialog.SecondaryButtonClick += async (_, args) =>
            {
                args.Cancel = true;
                await draft.Find(true);
            };
            dialog.Opened += async (_, _) =>
            {
                if (!draft.HasDraft)
                    await draft.Find();
            };
            await ShowEditor(interaction, dialog, draft, content.RefreshText);
            return true;
        });
    }
}
