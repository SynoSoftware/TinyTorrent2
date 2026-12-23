using Microsoft.UI.Xaml.Controls;
using Syno.TinyTorrent.Controls;
using Syno.TinyTorrent.Shared;

namespace Syno.TinyTorrent.Library;

internal static class OriginActions
{
    internal static MenuEntry Create(Browser browser)
    {
        var text = browser.Text.Get("library", "show_torrents");
        var accessKey = browser.Text.MenuKey("show_torrents");
        if (browser.Origins.Count <= 1)
            return new MenuCommand(
                text,
                Segoe.LocateFixed,
                Command(browser, browser.Origins.FirstOrDefault())
            )
            {
                AccessKey = accessKey,
            };
        return new MenuSubmenu(
            text,
            Segoe.LocateFixed,
            [
                .. browser.Origins.Select(origin => new MenuCommand(
                    origin.Name,
                    Segoe.LocateFixed,
                    Command(browser, origin)
                )),
            ]
        )
        {
            AccessKey = accessKey,
            IsEnabled = browser.CanShowTorrent,
        };
    }

    internal static void Bind(Button button, Browser browser)
    {
        button.Command = null;
        button.Flyout?.Hide();
        button.Flyout = null;
        var action = Create(browser);
        button.IsEnabled = action is not MenuSubmenu { IsEnabled: false };
        if (action is MenuCommand command)
            button.Command = command.Command;
        else if (action is MenuSubmenu choices)
            button.Flyout = MenuItems.Flyout(() => choices.Entries, () => browser.Text);
    }

    internal static RelayCommand Command(Browser browser, Origin? origin)
    {
        var row = browser.Selected;
        return new(
            () =>
            {
                if (origin is not null)
                    browser.ShowTorrent(origin.OriginId);
            },
            () => browser.CanShowTorrent
                && ReferenceEquals(row, browser.Selected)
                && origin is not null
                && browser.Origins.Contains(origin)
        );
    }
}
