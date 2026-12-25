using System.ComponentModel;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Syno.TinyTorrent.Controls;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Network;

namespace Syno.TinyTorrent.Library;

public sealed partial class BatchDialog : UserControl, IDraft
{
    private readonly Browser _library;
    private readonly ProviderOption _source;
    private readonly IReadOnlyList<VideoFetch> _entries;
    private readonly int _videos;

    /// <param name="videos">The number of selected videos, including those <paramref name="entries"/> leaves out.</param>
    internal BatchDialog(
        Browser library,
        ProviderOption source,
        IReadOnlyList<VideoFetch> entries,
        int videos
    )
    {
        _library = library;
        _source = source;
        _entries = entries;
        _videos = videos;
        InitializeComponent();
        foreach (var (box, _, answer) in Groups)
        {
            box.IsEnabled = _entries.Any(entry => entry.Answer == answer);
            box.IsChecked = answer == ProviderAnswer.Unasked && box.IsEnabled;
            box.Checked += (_, _) => PropertyChanged?.Invoke(this, new(nameof(CanSubmit)));
            box.Unchecked += (_, _) => PropertyChanged?.Invoke(this, new(nameof(CanSubmit)));
        }
        RefreshText();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool IsPending => false;
    public bool HasDraft => false;
    public bool CanSubmit => Chosen.Count > 0;
    public ClosePolicy ClosePolicy => new ClosePolicy.Discard();
    public DialogLabels Labels =>
        new(
            _library.Text.Get("library", "fetch_metadata"),
            Segoe.Film,
            new DialogButton(_library.Text.Get("library", "fetch"), Segoe.Download)
        )
        {
            SubjectDetail = _library.Text.Format(
                "units",
                "detail",
                _library.Text.FormatCount("request_protection", "videos", _videos),
                _source.Name
            ),
        };

    private (CheckBox Box, ValueLine Line, ProviderAnswer Answer)[] Groups =>
        [
            (Unasked, UnaskedLine, ProviderAnswer.Unasked),
            (NotFound, NotFoundLine, ProviderAnswer.NotFound),
            (Found, FoundLine, ProviderAnswer.Found),
        ];

    private HashSet<ProviderAnswer> Chosen =>
        Groups
            .Where(item => item.Box.IsEnabled && item.Box.IsChecked == true)
            .Select(item => item.Answer)
            .ToHashSet();

    internal void RefreshText()
    {
        var text = _library.Text;
        foreach (var (box, line, answer) in Groups)
        {
            line.Label = text.Get(
                "request_protection",
                answer switch
                {
                    ProviderAnswer.Unasked => "unasked",
                    ProviderAnswer.NotFound => "not_found",
                    _ => "found",
                }
            );
            var number = _entries.Count(entry => entry.Answer == answer);
            line.Value = Number(number);
            // The check box's content is two texts, so its name joins them
            // for screen readers.
            AutomationProperties.SetName(box, text.Format("filters", "count", line.Label, number));
        }
        List<BatchNote> notes = [];
        // With this row the counts add up to the selection, so a smaller
        // count is not read as what the provider has.
        if (_videos > _entries.Count)
        {
            notes.Add(
                new(
                    Segoe.Ban,
                    text.Format("request_protection", "outside", _source.Name),
                    Number(_videos - _entries.Count)
                )
            );
        }
        notes.AddRange(
            _entries
                .Select(entry => entry.Wait)
                .OfType<RequestBlock>()
                .Distinct()
                .Select(wait => new BatchNote(
                    Segoe.Clock,
                    text.Protection(wait.Kind),
                    text.Retry(wait)
                ))
        );
        Notes.ItemsSource = notes;

        static string Number(int count) => count.ToString("N0", CultureInfo.CurrentCulture);
    }

    public Task<bool> Submit()
    {
        _library.Fetch(_entries, _source, Chosen);
        return Task.FromResult(true);
    }

    public Task Discard() => Task.CompletedTask;

    public void Stop() { }
}

// A line under the check boxes: videos the provider cannot check with their
// count, or a wait with its end.
public sealed record BatchNote(string Glyph, string Text, string Value);
