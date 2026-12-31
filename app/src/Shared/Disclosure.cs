using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Syno.TinyTorrent.Controls;

namespace Syno.TinyTorrent.Shared;

/// <summary>
/// The flyout that tells what an online provider receives and links to the
/// provider's own policies.
/// </summary>
internal static class Disclosure
{
    // The facts are tooltip text: a line for each, its label before a tab.
    internal static Flyout Create(Strings text, string name, string facts, Uri privacy, Uri terms)
    {
        var panel = new StackPanel { Spacing = Fluent.Size120 };
        panel.Children.Add(
            new TextBlock
            {
                Text = name,
                Style = (Style)Application.Current.Resources["TinyTorrentGroupTitleTextStyle"],
            }
        );
        panel.Children.Add(new TipText { Text = facts });
        var links = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Fluent.Size160 };
        links.Children.Add(Link(text.Get("settings", "privacy"), privacy));
        links.Children.Add(Link(text.Get("settings", "terms"), terms));
        panel.Children.Add(links);
        return new Flyout { Content = panel };
    }

    private static TextBlock Link(string label, Uri target)
    {
        var link = new Hyperlink { NavigateUri = target };
        link.Inlines.Add(new Run { Text = label });
        var block = new TextBlock();
        block.Inlines.Add(link);
        return block;
    }
}
