using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Network;

namespace Syno.TinyTorrent.Controls;

/// <summary>What a <see cref="ChoiceList"/> shows: the choices, or a note in their place.</summary>
internal abstract record ChoiceView
{
    private ChoiceView() { }

    /// <summary>The choices under a heading that says what to do with them.</summary>
    internal sealed record Results(IReadOnlyList<object> Items, string Heading) : ChoiceView
    {
        // A fact about the whole list, at the right of the heading, with its
        // icon and the tooltip that explains it.
        public string Summary { get; init; } = string.Empty;
        public string SummaryGlyph { get; init; } = string.Empty;
        public string? SummaryTip { get; init; }

        // Why the chosen item was refused. It shows under the choices, so the
        // person can choose another or try again.
        public Note? Refusal { get; init; }
    }

    /// <summary>A state without choices: a wait, an empty answer or a failure.</summary>
    /// <param name="Text">Empty for a quiet note that has only a detail.</param>
    internal sealed record Note(string Text) : ChoiceView
    {
        public string Detail { get; init; } = string.Empty;
        public string Glyph { get; init; } = string.Empty;
        public bool IsFailure { get; init; }

        // The button that leads to the cause, which raises FixRequested.
        public DialogButton? Fix { get; init; }
    }

    internal static Note Failed(string message) =>
        Describe(message) with
        {
            Glyph = Segoe.CircleX,
            IsFailure = true,
        };

    /// <summary>Request protection holds the search or the download back.</summary>
    internal static Note Held(Strings text, RequestBlock block) =>
        Describe(text.Protection(block)) with
        {
            Glyph = Segoe.Clock,
        };

    private static Note Describe(string message)
    {
        var headline = Headline.Of(message);
        return new(headline.Title) { Detail = headline.Detail };
    }
}
