using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Syno.TinyTorrent.Controls;
using Syno.TinyTorrent.Shared;

namespace Syno.TinyTorrent.Subtitles;

internal sealed class Batch : UserControl, INotifyPropertyChanged
{
    private readonly Strings _text;
    private readonly Bridge _bridge;
    private readonly IReadOnlySet<long>? _entries;
    private readonly ComboBox _scope = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _download = new()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch,
    };
    private readonly TextBlock _status = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    private string? _language;
    private string[] _scopeLabels = [];
    private bool _busy;
    private bool _refreshing;
    private long? _batchId;
    private int[] _counts = [0, 0, 0];
    private int Count => _counts[Math.Max(0, _scope.SelectedIndex)];
    private int _recount;
    private bool _reading;
    private SettingsRow? _coverage;
    private readonly SettingsRow _scopeRow = new();
    private readonly SettingsRow _downloadRow = new() { BorderThickness = new Thickness(0) };
    internal string Coverage
    {
        set
        {
            if (_coverage is not null)
                _coverage.Header = value;
        }
    }

    // A batch runs from Find until its manual jobs finish, so manual jobs kept
    // from an earlier session count as one.
    public bool Finding => _busy || _bridge.Model?.Finding == true;

    // Each host draws one button for the batch: Search while none runs and Stop
    // while one does, so the pressed button stays enabled and keeps focus.
    public bool CanAct =>
        Finding ? _bridge.Model is not null : _bridge.Model is { CanFind: true } && Count > 0;
    internal Act Act => Finding ? Act.Stop : Act.Search;
    internal string Tip => T(Finding ? "stop_hint" : "batch_hint");
    public event PropertyChangedEventHandler? PropertyChanged;

    internal Batch(
        Strings text,
        Action<Exception, string> report,
        IReadOnlySet<long>? entries = null
    )
    {
        _text = text;
        _bridge = new Bridge(DispatcherQueue, Refresh, report);
        _entries = entries;
        AutomationProperties.SetAutomationId(_scope, "SubtitleScope");
        AutomationProperties.SetAutomationId(_download, "SubtitleDownload");
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        Trimming.SetShowsToolTip(_status, true);
        _scope.SelectionChanged += OnChoice;
        _download.SelectionChanged += OnChoice;
        Refresh();
    }

    internal void Attach(Acquisition? model)
    {
        if (!_bridge.Attach(model))
        {
            return;
        }
        _counts = [0, 0, 0];
        _batchId = null;
        Refresh();
    }

    internal void SetVisible(bool visible)
    {
        if (_bridge.SetVisible(visible))
        {
            Refresh();
        }
    }

    // The form of a dialog, whose footer holds the batch's button.
    internal void ShowForm()
    {
        var resources = Application.Current.Resources;
        _status.Style = (Style)resources["TinyTorrentSecondaryTextStyle"];
        foreach (var (row, field) in new[] { (_scopeRow, _scope), (_downloadRow, _download) })
        {
            row.Style = (Style)resources["TinyTorrentFieldRowStyle"];
            row.Content = new Grid
            {
                Width = (double)resources["TinyTorrentFieldWidth"],
                Children = { field },
            };
        }
        Content = new Border
        {
            Style = (Style)resources["TinyTorrentSectionStyle"],
            Padding = new Thickness(16, 8, 16, 8),
            Child = new StackPanel
            {
                Children =
                {
                    _scopeRow,
                    _downloadRow,
                    new Grid { MinHeight = 32, Children = { _status } },
                },
            },
        };
        Present();
    }

    // The form of the Settings section, which gives its own button.
    internal void ShowSettings(ActionButton action)
    {
        _scope.Width = _download.Width = 260;
        var choices = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = (double)Application.Current.Resources["ButtonSpacing"],
        };
        choices.Children.Add(_download);
        choices.Children.Add(action);
        _scopeRow.Content = _scope;
        _downloadRow.Content = choices;
        _coverage = new SettingsRow { BorderThickness = new Thickness(0) };
        // The status is feedback, so it keeps its own single line: in a row's
        // description it would wrap and move the Find button while it runs.
        _status.Margin = new Thickness(0, 0, 0, 10);
        Content = new StackPanel
        {
            Children = { _coverage, _scopeRow, _downloadRow, _status },
        };
        Present();
    }

    private void OnChoice(object sender, SelectionChangedEventArgs args)
    {
        if (_refreshing)
            return;
        _batchId = null;
        Refresh();
    }

    private string T(string key) => _text.Get("subtitles", key);

    internal void Refresh()
    {
        _recount++;
        if (!_bridge.IsVisible)
            return;
        Present();
        if (!_reading && _bridge.Model?.Finding != true)
            _ = Recount();
    }

    private async Task Recount()
    {
        _reading = true;
        try
        {
            while (_bridge.IsVisible && _bridge.Model is { Finding: false } model)
            {
                var version = _recount;
                var counts = await model.Count(_entries);
                if (version != _recount)
                    continue;
                _counts = counts;
                Present();
                break;
            }
        }
        finally
        {
            _reading = false;
        }
    }

    private void Present()
    {
        _refreshing = true;
        var download = _download.SelectedIndex < 0 ? 2 : _download.SelectedIndex;
        _scopeRow.Header = T("movies_to_search");
        _downloadRow.Header = T("matches_to_download");
        // Only Settings has the room to explain the choice.
        if (_coverage is not null)
            _downloadRow.Description = T("matches_hint");
        if (_language != _text.Language)
        {
            _language = _text.Language;
            // A choice's index is the guesses Find takes, so the last choice
            // is the best match and every extra one.
            var upTo = Enumerable
                .Range(2, Acquisition.MaximumExtras)
                .Select(count => _text.Format("subtitles", "up_to", count));
            _download.ItemsSource = new[] { T("exact_only"), T("best_match") }.Concat(upTo).ToArray();
            _download.SelectedIndex = download;
        }
        // Plain strings, so a closed box shows its selected text as the
        // source gives it; a ComboBoxItem whose Content changes does not.
        var keys = new[] { "new", "missing_data", "all" };
        var labels = keys.Select(
                (key, index) =>
                {
                    var label = _text.Get("request_protection", key);
                    return _bridge.Model?.Finding == true
                        ? label
                        : _text.Format("filters", "count", label, _counts[index]);
                }
            )
            .ToArray();
        if (!labels.SequenceEqual(_scopeLabels))
        {
            _scopeLabels = labels;
            var scope = Math.Max(0, _scope.SelectedIndex);
            _scope.ItemsSource = labels;
            _scope.SelectedIndex = scope;
        }
        AutomationProperties.SetName(_scope, T("movies_to_search"));
        AutomationProperties.SetName(_download, T("matches_to_download"));
        _scope.IsEnabled = _download.IsEnabled = !_busy && _bridge.Model?.Finding != true;
        _status.Text =
            _bridge.Model is { Finding: true } finding ? Waiting(finding)
            : _bridge.Model is { Found: { } found } completed && _batchId == completed.BatchId
                ? _text.Format("subtitles", "batch_found", found, completed.FindTotal)
            : _text.Format("subtitles", "to_search", Count);
        _refreshing = false;
        PropertyChanged?.Invoke(this, new(nameof(CanAct)));
    }

    // A batch that waits for the supplier, the folder or the database names
    // the reason, so the wait is not mistaken for a search in progress.
    private string Waiting(Acquisition model) =>
        model.Failure switch
        {
            SubtitleFailure.None when model.Blocked > 0 => T("blocked"),
            SubtitleFailure.None => T("searching"),
            SubtitleFailure.Quota when model.RetryAt is { } reset => _text.Format(
                "subtitles",
                "retry_at",
                _text.Resumption(reset)
            ),
            var failure => SubtitleException.Describe(_text, failure),
        };

    internal Task Toggle() => Finding ? Stop() : Find();

    private async Task Find()
    {
        if (!CanAct || Finding)
        {
            return;
        }
        var scope = (SubtitleScope)_scope.SelectedIndex;
        var guesses = _download.SelectedIndex;
        _busy = true;
        await _bridge.Run(
            async model =>
            {
                try
                {
                    await model.Find(scope, guesses, _entries);
                    _batchId = model.BatchId;
                }
                finally
                {
                    _busy = false;
                }
            },
            "failed_subtitle_find"
        );
    }

    private Task Stop() => _bridge.Run(model => model.StopFinding(), "failed_subtitle_stop");
}
