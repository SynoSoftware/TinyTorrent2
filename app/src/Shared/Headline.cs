using System.Text.RegularExpressions;

namespace Syno.TinyTorrent.Shared;

/// <summary>
/// A message as its two lines: what happened, then the reason or the next step.
/// </summary>
internal sealed partial record Headline(string Title, string Detail)
{
    /// <summary>The first sentence is the title; a single sentence has no detail.</summary>
    internal static Headline Of(string message)
    {
        var lines = Lines(message).Split('\n', 2);
        return new(
            lines[0].TrimEnd('.', '。'),
            lines.Length > 1 ? lines[1].Replace('\n', ' ') : string.Empty
        );
    }

    /// <summary>The message with each sentence on a line of its own.</summary>
    internal static string Lines(string message) =>
        SentenceEnd().Replace(message.ReplaceLineEndings("\n"), "\n");

    // Spaces after a sentence, before a capital or an opening Spanish mark.
    // Chinese puts none after its full stop, but a text that follows a
    // placeholder can. Text after a backslash on the same line is a path, whose
    // names can hold a full stop.
    [GeneratedRegex(@"(?<!\\.*)(?:(?<=[.!?])\s+(?=[\p{Lu}¿¡])|(?<=[。！？])\s*(?=.))")]
    private static partial Regex SentenceEnd();
}
