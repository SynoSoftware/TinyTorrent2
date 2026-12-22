#pragma once
#include "Enums.h"
#include "Strings.h"
#include "Desktop/Acrylic.h"
#include <filesystem>
#include <functional>
#include <optional>
#include <stdexcept>
#include <string>
#include <utility>
#include <vector>
#include <windows.h>

namespace tt::desktop
{
// A toast or a prompt that the engine draws above the notification area,
// where Windows shows its own notifications. Windows lets a person turn off
// every app's notifications, balloons included, and a toast the person turned
// on in Settings must still appear.
class Popup
{
public:
    struct MenuItem
    {
        // A glyph of Windows' icon font, the code point the window's
        // Syno.Segoe names.
        wchar_t glyph;
        std::wstring text;
        std::function<void()> run;
        std::wstring automationId;
    };

    // A button under the message: an icon glyph before a short label, as the
    // window's buttons are, with a tooltip for what the label does not say.
    struct Action
    {
        wchar_t glyph;
        std::wstring label;
        std::wstring tooltip;
        std::function<void()> run;
        // A button that only shows something, such as a folder, or that
        // waits for what it started, as a prompt's Exit does, leaves the popup
        // open, so its message and other buttons stay available.
        bool closes = true;
        // A disabled button looks unavailable, takes no hover, focus or click,
        // and accessibility reports it unavailable.
        bool enabled = true;
        std::wstring automationId;
    };

    // A program or folder path the person may need to identify: one line
    // shortened in its middle, the whole path in its tooltip, and Copy path on
    // the context menu and Ctrl+C.
    struct Location
    {
        std::wstring caption;
        std::filesystem::path path;
    };

    struct Content
    {
        std::wstring title;
        // The name of what the toast is about, on one line: cut at its end when
        // it is too long, with the whole name in its tooltip.
        std::wstring subject;
        std::wstring body;
        // Runs when the person selects a toast's message; without it,
        // selecting the message does nothing, because only Close and Dismiss
        // close a toast before its time.
        std::function<void()> select;
        // Runs when the person closes a toast with its close button, Dismiss or
        // Escape, and not when its time ends.
        std::function<void()> dismissed;
        std::optional<Location> location;
        // Diagnostic lines stay on one line each, with paths shortened to fit.
        std::wstring detail;
        // Buttons share one row under the message in equal widths, as on
        // Windows' own notifications.
        std::vector<Action> actions;
        // The More menu, under its title and a separator. With any items, the
        // More button that opens it shows in the header while the pointer is
        // over the popup or the popup has keyboard focus.
        std::wstring menuTitle;
        std::vector<MenuItem> menu;
        // Shown beside the product name in place of the product icon.
        HICON icon = nullptr;
        // Every toast ends its buttons with Dismiss, which the popup adds. An
        // interactive one takes the focus as a prompt does, without a taskbar
        // button, so Tab, Enter and Escape reach its buttons; Enter runs
        // Dismiss until another button has the focus.
        ToastStay stay = ToastStay::Timed;
    };

    struct Prompt
    {
        Prompt(std::wstring title, std::wstring body, Action answer)
            : title(std::move(title)), body(std::move(body)), answer(std::move(answer))
        {
            if (!this->answer.run)
                throw std::invalid_argument("A prompt needs an answer action.");
        }

        std::wstring title;
        std::wstring body;
        std::optional<Location> location;
        // The default answer, which Enter runs while no button has focus.
        Action answer;
        // Drawn after the answer, left to right.
        std::vector<Action> others;
    };

    // `strings` names the popup's own parts, read when they show, so a
    // language change applies at once. The caller keeps it alive.
    // Selecting a button or a More menu item closes the popup, except a button
    // that does not close it, and then runs what the content gave that part,
    // as selecting a toast's message does when the content acts on it. That
    // code may show new content.
    explicit Popup(Strings const& strings);
    ~Popup();
    Popup(Popup const&) = delete;
    Popup& operator=(Popup const&) = delete;
    // Replaces the shown popup with a toast. Only an interactive toast takes
    // the focus.
    void Show(Content toast);
    // Updates a shown toast, its buttons included, without another
    // announcement or lifetime restart.
    void Update(Content const& toast);
    // A prompt never closes by itself; Escape, Alt+F4 and Close cancel it.
    // The first Ask requests the foreground and focuses the answer when it
    // is enabled. Asking again changes the open prompt's text and buttons
    // in place, without requesting the foreground. The focused button keeps
    // focus while it stays enabled.
    // Without a focused button, the answer takes the focus as soon as it is
    // enabled, so the focus ring shows where Enter goes.
    void Ask(Prompt prompt, std::vector<MenuItem> menu = {});
    void Close();
    // Runs this thread's messages while `waiting` returns true, so a caller
    // waits for the person to answer a popup. A message without a window, such
    // as a thread timer's, goes to `thread` when given, outside every window
    // procedure. A WM_QUIT ends the wait and is posted again, so the thread's
    // own loop ends too.
    static void Wait(std::function<bool()> const& waiting, std::function<void(MSG const&)> const& thread = {});
    void SetTheme(Theme theme);
    bool IsOpen() const { return window_ != nullptr; }
    bool IsPersistent() const { return window_ && content_.stay != ToastStay::Timed; }
    bool IsMenuOpen() const { return menu_ != nullptr; }
private:
    class Accessibility;
    // A part the pointer or a key can press; `index` is the button's when the
    // part is one.
    struct Target
    {
        PopupPart part;
        std::size_t index = 0;
        bool operator==(Target const&) const = default;
    };
    // What accessibility reports for one part of a popup window; the first
    // element of a window is the window itself.
    struct Element
    {
        std::wstring name;
        std::wstring description;
        std::wstring automationId;
        long role = 0;
        long state = 0;
        // Empty when the part has none.
        std::wstring defaultAction;
        // In client coordinates.
        RECT bounds{};
    };
    // A slide that began at `start`, and takes the popup away from its place
    // when `leaving`.
    struct Sliding
    {
        ULONGLONG start;
        bool leaving;
    };
    static LRESULT CALLBACK Procedure(HWND window, UINT message, WPARAM first, LPARAM second);
    LRESULT Handle(HWND window, UINT message, WPARAM first, LPARAM second);
    static LRESULT CALLBACK MenuProcedure(HWND window, UINT message, WPARAM first, LPARAM second);
    LRESULT HandleMenu(HWND window, UINT message, WPARAM first, LPARAM second);
    // The keys of a popup that has the focus; false for a key left to
    // DefWindowProc, such as the Menu key, whose release opens the context
    // menu.
    bool HandleKey(UINT message, WPARAM key, LPARAM flags);
    // Creates the window, with the styles of a prompt, an interactive toast
    // or a toast.
    void Create();
    // An open prompt or interactive toast, which takes the focus and keys.
    bool Interactive() const;
    // The button Enter runs while no button has the focus: a prompt's answer,
    // or an interactive toast's Dismiss.
    std::size_t Answer() const;
    // Shows the current content, creating the window when there is none.
    void Present();
    // Lays out content that changed and names the window by its title.
    void Refresh();
    void OpenMenu(bool keyboard = false);
    void PaintMenu(HWND window);
    // Where the first menu item begins, below the title and separator.
    int MenuItemsTop(UINT dpi) const;
    // The width the icons and their gap take before the menu's text.
    int MenuIconsWidth(UINT dpi) const;
    std::optional<std::size_t> MenuItemAt(POINT point) const;
    RECT MenuBounds(std::size_t item) const;
    void HoverMenu(std::optional<std::size_t> item);
    void Choose(std::size_t item);
    void Layout();
    // The height of one line under the message, in the caption font.
    LONG LineHeight(HDC device) const;
    bool Slides() const;
    void StartSlide(bool leaving);
    void StopSlide();
    void Slide();
    // Starts the timer that closes the popup, unless it stays until dismissed,
    // is under the pointer, or is under its open More menu.
    void ScheduleClose();
    void Paint(HWND window);
    void Hover(std::optional<Target> target);
    // Nothing outside the client area, so a press dragged off the popup and
    // released elsewhere selects nothing.
    std::optional<Target> PartAt(POINT point) const;
    // Gives each button its tooltip, over the bounds Layout gave it.
    void SetTooltips();
    // The lines under the message: the location's caption and path, then the
    // diagnostic detail.
    std::vector<std::wstring> Lines() const;
    // The parts accessibility lists, in child ID order after the window.
    std::vector<Target> Targets() const;
    std::vector<Element> Elements(HWND window) const;
    // The child ID with keyboard focus, when `window` has the focus.
    std::optional<long> FocusedChild(HWND window) const;
    bool Select(HWND window, long child, long flags);
    LRESULT Serve(Accessibility*& accessibility, HWND window, WPARAM first);
    // Gives the focus to a button, or to none. A disabled button never takes
    // the focus, so Focus refuses it, changes nothing and returns false.
    bool Focus(std::optional<std::size_t> action);
    // What a click on `target`, or its accessible default action, does.
    void Run(Target target);
    // The only path that runs a button, and the one that refuses a disabled
    // one.
    void Invoke(std::size_t action);
    void CopyPath();
    void DeleteFonts();
    Action Dismiss(std::function<void()> dismissed) const;
    // Closes the popup by the person's act, and tells the content.
    void CloseForPerson();
    // After the buttons changed, keeps a press, hover or focus only on a
    // button that is still the same enabled button, so nothing shows on, or
    // runs, a button the person did not point at. The focus that went
    // returns to the default answer.
    void Settle(std::vector<Action> const& previous);
    Strings const& strings_;
    Acrylic acrylic_;
    Theme theme_ = Theme::System;
    HWND window_ = nullptr;
    Content content_;
    // The popup asks a prompt, which has a taskbar button and stays below the
    // windows the person turns to.
    bool asking_ = false;
    HFONT font_ = nullptr;
    HFONT caption_ = nullptr;
    HFONT headline_ = nullptr;
    HFONT glyphs_ = nullptr;
    HFONT icons_ = nullptr;
    RECT header_{};
    RECT close_{};
    RECT title_{};
    RECT subject_{};
    // The subject is wider than its line.
    bool cut_ = false;
    RECT body_{};
    RECT detail_{};
    std::vector<RECT> actions_;
    RECT more_{};
    HWND tooltip_ = nullptr;
    Accessibility* accessibility_ = nullptr;
    // Where Layout places the popup.
    POINT place_{};
    std::optional<Sliding> sliding_;
    // The pointer is over the popup, which then stays open.
    bool tracking_ = false;
    HWND menu_ = nullptr;
    Accessibility* menuAccessibility_ = nullptr;
    // The height of one menu item, set when the menu opens.
    int menuRow_ = 0;
    std::optional<std::size_t> menuHover_;
    std::optional<Target> hover_;
    // What a mouse press or a Space press holds down until its release.
    std::optional<Target> pressed_;
    // The button with keyboard focus while the prompt has the focus.
    std::optional<std::size_t> focused_;
};
}
