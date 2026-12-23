#pragma once
#include <optional>
#include <string>
#include <vector>
#include <windows.h>

namespace tt::desktop
{
// Describes a window the engine paints itself to screen readers and UI
// Automation, which see no controls in it.
class Accessibility
{
public:
    // What accessibility reports for one part of a window.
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

    // The window described. A default action arrives in its procedure as a
    // posted WM_COMMAND with the part's child ID.
    class Source
    {
    public:
        // The window itself first, so an element's index is its child ID.
        virtual std::vector<Element> Elements() const = 0;
        // The child ID with keyboard focus, when the window has the focus.
        virtual std::optional<long> FocusedChild() const = 0;
        // Answers IAccessible::accSelect for a child that exists; false when
        // the part cannot take what `flags` ask.
        virtual bool Select(long child, long flags) = 0;
    protected:
        ~Source() = default;
    };

    explicit Accessibility(Source& source);
    ~Accessibility();
    Accessibility(Accessibility const&) = delete;
    Accessibility& operator=(Accessibility const&) = delete;
    // Answers a WM_GETOBJECT for OBJID_CLIENT, whose WPARAM is `first`.
    LRESULT Serve(HWND window, WPARAM first);
    // The window is being destroyed. A client can hold its objects longer, and
    // they then report that the window has gone.
    void Disconnect();
private:
    class Provider;
    Source& source_;
    Provider* provider_ = nullptr;
};
}
