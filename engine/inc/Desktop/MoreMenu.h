#pragma once
#include "Enums.h"
#include "Desktop/Accessibility.h"
#include "Desktop/Acrylic.h"
#include <functional>
#include <optional>
#include <string>
#include <vector>
#include <windows.h>

namespace tt::desktop
{
// The menu under the popup's More button: a title, a separator and items with
// icons, in an acrylic window that takes the focus while it is open. The
// popup's window owns it, so Windows closes the menu with the popup.
class MoreMenu : private Accessibility::Source
{
public:
    struct Item
    {
        // A glyph of Windows' icon font, the code point the window's
        // Syno.Segoe names.
        wchar_t glyph;
        std::wstring text;
        std::function<void()> run;
        std::wstring automationId;
    };

    // The look the menu shares with the popup. The references are to the
    // popup's own, because it replaces its fonts and theme while the menu is
    // open.
    struct Style
    {
        Acrylic& acrylic;
        Theme const& theme;
        HFONT const& font;
        HFONT const& icons;
        // The fill of the item under the pointer, out of 255.
        BYTE hoverOpacity;
        // Of an item's corners, in effective pixels.
        int radius;
    };

    struct Events
    {
        // Runs when the menu has closed, whatever closed it.
        std::function<void()> closed;
        // Runs after `closed` when a key closed the menu, so the popup can
        // take the focus back.
        std::function<void()> dismissed;
        // Runs before the chosen item's code, which expects the popup closed.
        std::function<void()> chosen;
    };

    struct Place
    {
        // The popup's window.
        HWND owner;
        // The More button, in the owner's client coordinates.
        RECT button;
        // Where the menu may appear on the screen.
        RECT work;
    };

    MoreMenu(Style style, Events events);
    MoreMenu(MoreMenu const&) = delete;
    MoreMenu& operator=(MoreMenu const&) = delete;
    bool IsOpen() const { return window_ != nullptr; }
    // The menu stays closed when it cannot take the foreground. A menu opened
    // by the keyboard starts on its first item.
    void Open(std::wstring title, std::vector<Item> items, Place const& place, bool keyboard);
    void Close();
    // Applies the popup's theme to an open menu.
    void ApplyTheme();
private:
    static LRESULT CALLBACK Procedure(HWND window, UINT message, WPARAM first, LPARAM second);
    LRESULT Handle(HWND window, UINT message, WPARAM first, LPARAM second);
    std::vector<Accessibility::Element> Elements() const override;
    std::optional<long> FocusedChild() const override;
    bool Select(long child, long flags) override;
    void Paint(HWND window);
    // Where the first item begins, below the title and separator.
    int ItemsTop(UINT dpi) const;
    // The width the icons and their gap take before the text.
    int IconsWidth(UINT dpi) const;
    std::optional<std::size_t> ItemAt(POINT point) const;
    RECT Bounds(std::size_t item) const;
    void Hover(std::optional<std::size_t> item);
    void Choose(std::size_t item);
    Style style_;
    Events events_;
    std::wstring title_;
    std::vector<Item> items_;
    HWND window_ = nullptr;
    Accessibility accessibility_;
    // The height of one item, set when the menu opens.
    int row_ = 0;
    std::optional<std::size_t> hover_;
};
}
