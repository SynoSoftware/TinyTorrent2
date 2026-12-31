using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Syno.TinyTorrent.Controls;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Torrents;

namespace Syno.TinyTorrent.Shell;

public sealed partial class MainWindow
{
    private DialogInteraction? _interaction;
    private bool HasDialog => _interaction is not null;

    private sealed class DialogInteraction
    {
        public Dialog? Dialog { get; set; }
        public Action? RefreshText { get; set; }
        public Func<Task>? Restore { get; set; }
        public Func<Task<bool>>? ResolveDraft { get; set; }
        public bool IsDraftDecision { get; init; }
        public DialogState State { get; private set; }
        public TaskCompletionSource<bool> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        // A dialog that is already resolved stays so, and does not reopen.
        public void Suspend()
        {
            if (State == DialogState.Open)
                State = DialogState.Suspended;
        }

        public void Resolve() => State = DialogState.Resolved;
    }

    private async Task<bool> Interact(
        Func<DialogInteraction, Task<bool>> action,
        bool isDraftDecision = false
    )
    {
        // While the window closes, only the question about an unfinished
        // draft may open.
        if (HasDialog || Model.IsClosing && !isDraftDecision)
            return false;
        var interaction = new DialogInteraction { IsDraftDecision = isDraftDecision };
        _interaction = interaction;
        Model.Library.CancelInformation();
        var completed = false;
        try
        {
            completed = await action(interaction);
        }
        catch (Exception error)
        {
            Model.Notifications.Report(error);
            return false;
        }
        finally
        {
            _interaction = null;
            interaction.Completion.TrySetResult(completed);
        }
        ShowDeferredUnfinished();
        ShowDeferredAdd();
        return completed;
    }

    // Completes at once while no dialog is open.
    private async Task DialogsClosed()
    {
        while (_interaction is { } interaction)
        {
            await interaction.Completion.Task;
        }
    }

    // The engine holds the unfinished work until it is answered, so this dialog
    // opens as soon as the window can show it, before the Add draft.
    private void ShowDeferredUnfinished()
    {
        if (Model.Unfinished is not null && !_cloaked && !Model.IsPicking)
            _ = AskUnfinished();
    }

    // While an arrival is still being added, its sources are not waiting, and
    // its end asks for the dialog when a source needs it.
    private void ShowDeferredAdd()
    {
        if (
            !HasDialog
            && !Model.IsClosing
            && (
                Model.AddDraft.EditingMagnet
                || Model.AddDraft.Sources.Count > 0 && !Model.AddDraft.IsBusy
            )
        )
            _ = ShowAdd();
    }

    private async Task Submit(
        DialogInteraction interaction,
        ContentDialogButtonClickEventArgs args,
        Func<Task<bool>> submit
    )
    {
        args.Cancel = true;
        var deferral = args.GetDeferral();
        var focused = FocusManager.GetFocusedElement(Root.XamlRoot) as Control;
        try
        {
            args.Cancel = !await submit();
            if (!args.Cancel)
            {
                interaction.Resolve();
                return;
            }
            // A running submit disables the control that had the focus, and
            // WinUI then moves the focus to Cancel, where the next Enter would
            // drop the person's input.
            if (FocusManager.GetFocusedElement(Root.XamlRoot) is Button { Name: "CloseButton" })
            {
                focused?.Focus(FocusState.Programmatic);
            }
        }
        finally
        {
            deferral.Complete();
        }
    }

    // Shows the dialog with its labels. refreshContent updates the text inside
    // it; both run again when the language changes.
    private async Task<ContentDialogResult> ShowDialog(
        DialogInteraction interaction,
        Dialog dialog,
        Func<DialogLabels> labels,
        Action refreshContent
    )
    {
        // The window's close can suspend an interaction that is still
        // preparing its dialog. The close waits for the interaction, so a
        // dialog opened now would hold the window open.
        if (interaction.State == DialogState.Suspended)
            return ContentDialogResult.None;
        void ShowText()
        {
            dialog.OptOutText = Model.Text.Get("dialog", "never_show");
            ShowLabels(dialog, labels());
            refreshContent();
        }
        dialog.XamlRoot = Root.XamlRoot;
        dialog.Opened += (_, _) => RaiseToasts();
        interaction.Dialog = dialog;
        interaction.RefreshText = ShowText;
        try
        {
            RefreshPopups();
            ShowText();
            return await dialog.ShowAsync();
        }
        finally
        {
            interaction.Dialog = null;
            interaction.RefreshText = null;
        }
    }

    // A dialog whose primary button submits `draft` follows the draft's
    // labels, and enables the button while the draft can submit, and never
    // while the window closes.
    private async Task<ContentDialogResult> ShowDraft(
        DialogInteraction interaction,
        Dialog dialog,
        IDraft draft,
        Action refreshContent
    )
    {
        void EnableSubmit(object? sender = null, PropertyChangedEventArgs? args = null) =>
            dialog.IsPrimaryButtonEnabled = draft.CanSubmit && !Model.IsClosing;
        void FollowDraft(object? sender, PropertyChangedEventArgs args)
        {
            ShowLabels(dialog, draft.Labels);
            EnableSubmit();
        }
        EnableSubmit();
        draft.PropertyChanged += FollowDraft;
        Model.PropertyChanged += EnableSubmit;
        try
        {
            return await ShowDialog(interaction, dialog, () => draft.Labels, refreshContent);
        }
        finally
        {
            draft.PropertyChanged -= FollowDraft;
            Model.PropertyChanged -= EnableSubmit;
        }
    }

    private void ShowLabels(Dialog dialog, DialogLabels labels)
    {
        var close = labels.Close ?? Act.Cancel.Button(Model.Text);
        dialog.Title = labels.Title;
        dialog.Subject = labels.Subject;
        dialog.SubjectDetail = labels.SubjectDetail;
        dialog.Glyph = labels.Glyph;
        dialog.IsFailure = labels.IsFailure;
        dialog.PrimaryButtonText = labels.Submit?.Text ?? string.Empty;
        dialog.PrimaryGlyph = labels.Submit?.Glyph ?? string.Empty;
        dialog.PrimaryToolTip = labels.Submit?.ToolTip;
        dialog.SecondaryButtonText = labels.Secondary?.Text ?? string.Empty;
        dialog.SecondaryGlyph = labels.Secondary?.Glyph ?? string.Empty;
        dialog.SecondaryToolTip = labels.Secondary?.ToolTip;
        dialog.CloseButtonText = close.Text;
        dialog.CloseGlyph = close.Glyph;
        dialog.CloseToolTip = close.ToolTip;
        dialog.IsCloseButtonEnabled = labels.IsCloseEnabled;
        // The default button is the act the person chose, as the interface
        // contract's button rulings require. A lone Close commits nothing, so
        // it has no accent.
        dialog.DefaultButton =
            labels.Default is { } choice ? choice
            : labels.Submit is not null ? ContentDialogButton.Primary
            : labels.Secondary is not null ? ContentDialogButton.Secondary
            : ContentDialogButton.None;
        if (labels.Detail is { } detail)
            dialog.Footer = new DialogFooter.Detail(detail);
    }

    // A confirmation asks about an act the person chose. The act runs only
    // after the person confirms it, inside the interaction, so no other
    // dialog opens before it ends. True when the person confirmed and the act
    // ran.
    private Task<bool> Confirm(
        Dialog dialog,
        Func<DialogLabels> labels,
        Func<object> body,
        Func<Task>? act = null
    ) =>
        Interact(async interaction =>
        {
            if (await Ask(interaction, dialog, labels, body) != ContentDialogResult.Primary)
            {
                return false;
            }
            if (act is not null)
            {
                await act();
            }
            return true;
        });

    // Shows a question, whose body is text or a list of facts.
    private Task<ContentDialogResult> Ask(
        DialogInteraction interaction,
        Dialog dialog,
        Func<DialogLabels> labels,
        Func<object> body
    )
    {
        dialog.IsMessage = true;
        return ShowDialog(interaction, dialog, labels, () => dialog.Content = body());
    }

    // An editor's primary button submits its draft, and nothing submits while
    // the window closes. The dialog stays open while the draft or a picker is
    // pending, and after a refused submit. A dialog passes `submit` only to add
    // a step to the draft's own. The person closing the dialog drops the
    // draft, also while the window waits to close; a dialog that the window's
    // close hides leaves the draft to its ClosePolicy.
    private async Task ShowEditor(
        DialogInteraction interaction,
        Dialog dialog,
        IDraft draft,
        Action refreshText,
        Func<Task<bool>>? submit = null
    )
    {
        dialog.PrimaryButtonClick += async (_, args) =>
            await Submit(interaction, args, submit ?? draft.Submit);
        dialog.Closing += (_, args) =>
        {
            if ((draft.IsPending || Model.IsPicking) && interaction.State == DialogState.Open)
                args.Cancel = true;
        };
        try
        {
            await ShowDraft(interaction, dialog, draft, refreshText);
            if (interaction.State == DialogState.Suspended)
            {
                // CloseWindow resolves the draft after the dialog has closed.
                // An unchanged draft stays unresolved, and so does a Discard
                // draft, which only the window's closing drops. A failed close
                // then reopens the dialog with the person's input.
                interaction.ResolveDraft = async () =>
                {
                    if (!draft.HasDraft || draft.ClosePolicy is ClosePolicy.Discard)
                        return true;
                    if (!await ResolveDraft(draft))
                        return false;
                    interaction.Resolve();
                    return true;
                };
            }
            else
            {
                interaction.Resolve();
                await draft.Discard();
            }
        }
        finally
        {
            draft.Stop();
            dialog.Content = null;
        }
    }

    // Applies the draft's ClosePolicy while the window closes. False keeps the
    // window open.
    private async Task<bool> ResolveDraft(IDraft draft)
    {
        switch (draft.ClosePolicy)
        {
            case ClosePolicy.Save:
                return await draft.Submit();
            case ClosePolicy.Ask question:
                // The person can close or exit from the taskbar or the tray
                // while the window is minimized, where a question is not seen.
                BringToFront();
                return await AskDraft(draft, question);
            default:
                await draft.Discard();
                return true;
        }
    }

    private async Task ShowAccount(AccountDialog content)
    {
        await Interact(async interaction =>
        {
            interaction.Restore = () => ShowAccount(content);
            var dialog = new Dialog
            {
                Content = content,
                Footer = content.Status is { } status ? new DialogFooter.Check(status) : null,
            };
            try
            {
                await ShowEditor(interaction, dialog, content, content.RefreshText);
            }
            finally
            {
                dialog.Footer = null;
            }
            return true;
        });
    }

    private Task ConfirmDatabaseDeletion() =>
        Confirm(
            new Dialog(),
            () =>
                new DialogLabels(
                    Model.Text.Get("window", "delete_database_title"),
                    Segoe.Database,
                    Act.Delete.Button(Model.Text, Model.Text.Get("window", "delete_database_tip"))
                ),
            () =>
                Lines(
                    (string[])[Model.Text.Get("window", "delete_database_body")],
                    (string[])[Model.Text.Get("window", "delete_database_kept")]
                ),
            Model.Features.Delete
        );

    // One question for all the disk work that Exit or a crash left unfinished.
    // Neither answer is Cancel, and the engine keeps the work waiting, so the
    // dialog has no Close button and Escape leaves it open. Only an
    // unavailable engine closes it, because no answer can reach it.
    private async Task AskUnfinished()
    {
        if (Model.Unfinished is not { } work)
            return;
        await Interact(async interaction =>
        {
            var preference = new DialogPreference(Model.Settings.Save);
            var dialog = new Dialog
            {
                Footer = new DialogFooter.OptOut(preference),
                IsMessage = true,
            };
            async Task<bool> Answer(UnfinishedAnswer answer)
            {
                // The engine can stop while it is asked, and the dialog then
                // closes without an answer.
                if (!await Model.AnswerUnfinished(answer))
                    return !Model.IsConnected;
                if (preference.NeverShow)
                    await Model.RememberUnfinished(answer);
                return true;
            }
            dialog.PrimaryButtonClick += async (_, args) =>
                await Submit(interaction, args, () => Answer(UnfinishedAnswer.Continue));
            dialog.SecondaryButtonClick += async (_, args) =>
                await Submit(interaction, args, () => Answer(UnfinishedAnswer.Abandon));
            dialog.Closing += (_, args) =>
            {
                if (
                    args.Result == ContentDialogResult.None
                    && interaction.State == DialogState.Open
                    && Model.Unfinished is not null
                )
                    args.Cancel = true;
            };
            void HideDisconnected(object? sender, PropertyChangedEventArgs args)
            {
                if (!Model.IsConnected)
                {
                    dialog.Hide();
                }
            }
            Model.PropertyChanged += HideDisconnected;
            try
            {
                await ShowDialog(
                    interaction,
                    dialog,
                    () =>
                        new DialogLabels(
                            Model.Text.Get("unfinished", "title"),
                            Segoe.ListChecks,
                            Act.Continue.Button(Model.Text, Model.Text.Get("unfinished", "continue_tip"))
                        )
                        {
                            Secondary = Act.Discard.Button(
                                Model.Text,
                                Model.Text.Get("unfinished", "abandon_tip")
                            ),
                        },
                    () =>
                    {
                        // An empty word hides WinUI's Close button.
                        dialog.CloseButtonText = string.Empty;
                        dialog.Content = Lines(
                            new[]
                            {
                                (Key: "moves", Count: work.Moves),
                                (Key: "checks", Count: work.Checks),
                                (Key: "deletions", Count: work.Deletions),
                            }
                                .Where(fact => fact.Count > 0)
                                .Select(fact =>
                                    Model.Text.FormatCount("unfinished", fact.Key, fact.Count)
                                )
                        );
                    }
                );
            }
            finally
            {
                Model.PropertyChanged -= HideDisconnected;
            }
            return true;
        });
    }

    // A confirmation's facts, one line each: first what the act does or
    // touches, then in quieter text what supports it.
    private static FrameworkElement Lines(
        IEnumerable<string> facts,
        IEnumerable<string>? support = null
    )
    {
        var lines = new StackPanel { Spacing = Fluent.Size40 };
        foreach (var text in facts)
            lines.Children.Add(Line(text));
        foreach (var text in support ?? [])
            lines.Children.Add(SupportLine(text));
        return new ScrollViewer { MaxHeight = 240, Content = lines };
    }

    private static TextBlock Line(string text)
    {
        var line = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis };
        Controls.Trimming.SetShowsToolTip(line, true);
        return line;
    }

    // The folder that files go to, shortened in the middle, so its drive and
    // its last folder stay readable.
    private Grid DestinationLine(string folder)
    {
        var path = new Controls.PathLine
        {
            Folder = folder,
            FlowDirection = FlowDirection.LeftToRight,
            TextStyle = (Style)Application.Current.Resources["TinyTorrentBodyTextStyle"],
        };
        Grid.SetColumn(path, 1);
        return new Grid
        {
            ColumnSpacing = Fluent.Size80,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            },
            Children = { SupportLine(Model.Text.Get("file_action", "destination")), path },
        };
    }

    private static TextBlock SupportLine(string text)
    {
        var line = Line(text);
        line.Style = (Style)Application.Current.Resources["TinyTorrentSecondaryTextStyle"];
        return line;
    }
}
