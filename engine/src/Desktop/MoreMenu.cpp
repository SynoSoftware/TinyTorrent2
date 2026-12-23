#include "Desktop/MoreMenu.h"
#include "Engine.h"
#include <algorithm>
#include <utility>
#include <oleacc.h>
#include <windowsx.h>

namespace tt::desktop
{
namespace
{
constexpr wchar_t menuClass[] = L"TinyTorrent.PopupMenu";
constexpr UINT labelFormat = DT_SINGLELINE | DT_VCENTER | DT_NOPREFIX | DT_END_ELLIPSIS;
// A WM_KEYDOWN flag: the key was already down.
constexpr LPARAM keyHeld = 1 << 30;

// Layout in effective pixels, sized as Windows' own notification menu.
constexpr int menuPadding = 4;
constexpr int menuRow = 36;
constexpr int menuInset = 12;
// The size of the popup's icon font, which draws the icons.
constexpr int menuIconSize = 16;
constexpr int menuIconGap = 12;
constexpr int menuGap = 4;
// The separator under the menu's title: a one-pixel line centred in it.
constexpr int menuSeparator = 9;

// Fluent's divider stroke, out of 255.
constexpr BYTE dividerOpacity = 0x14;
}

MoreMenu::MoreMenu(Style style, Events events)
    : style_(style), events_(std::move(events)), accessibility_(*this)
{
    Acrylic::Register(menuClass, Procedure);
}

// The menu opens above the More button, aligned to its right edge, as
// Windows' own notification menu does, or below it when the work area leaves
// no room above. It takes the focus, so Escape and a click elsewhere close it.
void MoreMenu::Open(std::wstring title, std::vector<Item> items, Place const& place, bool keyboard)
{
    title_ = std::move(title);
    items_ = std::move(items);
    auto dpi = GetDpiForWindow(place.owner);
    auto device = GetDC(place.owner);
    auto previous = SelectObject(device, style_.font);
    auto measure = [device](std::wstring const& text)
    {
        RECT bounds{};
        DrawTextW(device, text.c_str(), -1, &bounds, DT_CALCRECT | DT_SINGLELINE | DT_NOPREFIX);
        return bounds.right;
    };
    auto widest = measure(title_);
    for (auto const& item : items_)
    {
        widest = std::max(widest, measure(item.text));
    }
    SelectObject(device, previous);
    ReleaseDC(place.owner, device);
    row_ = Scale(menuRow, dpi);
    auto width = widest + Scale(2 * menuPadding + 2 * menuInset, dpi) + IconsWidth(dpi);
    auto height = ItemsTop(dpi) + static_cast<int>(items_.size()) * row_ + Scale(menuPadding, dpi);
    auto anchor = place.button;
    MapWindowPoints(place.owner, nullptr, reinterpret_cast<POINT*>(&anchor), 2);
    auto const& work = place.work;
    auto x = std::max<LONG>(work.left, anchor.right - width);
    auto y = anchor.top - Scale(menuGap, dpi) - height;
    if (y < work.top)
    {
        y = anchor.bottom + Scale(menuGap, dpi);
    }
    CreateWindowExW(WS_EX_TOOLWINDOW | WS_EX_TOPMOST, menuClass, productName, Acrylic::frame,
        x, y, width, height, place.owner, nullptr, GetModuleHandleW(nullptr), this);
    if (!window_)
    {
        return;
    }
    style_.acrylic.Apply(window_, style_.theme);
    ShowWindow(window_, SW_SHOW);
    // Without the focus, nothing would close the menu, and it would keep the
    // toast open. That happens when accessibility opens it while another
    // app is in front.
    if (!SetForegroundWindow(window_))
    {
        DestroyWindow(window_);
        return;
    }
    SetFocus(window_);
    NotifyWinEvent(EVENT_SYSTEM_MENUPOPUPSTART, window_, OBJID_CLIENT, CHILDID_SELF);
    NotifyWinEvent(EVENT_OBJECT_FOCUS, window_, OBJID_CLIENT, CHILDID_SELF);
    if (keyboard)
        Hover(0);
}

void MoreMenu::Close()
{
    if (window_)
    {
        DestroyWindow(window_);
    }
}

void MoreMenu::ApplyTheme()
{
    if (window_)
    {
        style_.acrylic.Apply(window_, style_.theme);
    }
}

std::vector<Accessibility::Element> MoreMenu::Elements() const
{
    RECT client{};
    GetClientRect(window_, &client);
    long hidden = IsWindowVisible(window_) ? 0 : STATE_SYSTEM_INVISIBLE;
    auto focused = GetFocus() == window_;
    std::vector<Accessibility::Element> elements;
    elements.push_back({.name = title_, .role = ROLE_SYSTEM_MENUPOPUP,
        .state = STATE_SYSTEM_FOCUSABLE | hidden | (focused && !hover_ ? STATE_SYSTEM_FOCUSED : 0),
        .bounds = client});
    for (std::size_t index = 0; index < items_.size(); ++index)
    {
        auto const& item = items_[index];
        long state = STATE_SYSTEM_FOCUSABLE | STATE_SYSTEM_SELECTABLE | hidden;
        if (hover_ == index)
        {
            state |= STATE_SYSTEM_SELECTED | (focused ? STATE_SYSTEM_FOCUSED : 0);
        }
        elements.push_back({.name = item.text, .automationId = item.automationId, .role = ROLE_SYSTEM_MENUITEM,
            .state = state, .defaultAction = item.text, .bounds = Bounds(index)});
    }
    return elements;
}

std::optional<long> MoreMenu::FocusedChild() const
{
    if (GetFocus() != window_)
    {
        return std::nullopt;
    }
    return hover_ ? static_cast<long>(*hover_ + 1) : CHILDID_SELF;
}

bool MoreMenu::Select(long child, long)
{
    SetFocus(window_);
    Hover(child == CHILDID_SELF ? std::nullopt : std::optional<std::size_t>(child - 1));
    return true;
}

void MoreMenu::Paint(HWND window)
{
    Acrylic::Canvas canvas(style_.acrylic, window);
    auto dpi = GetDpiForWindow(window);
    auto padding = Scale(menuPadding, dpi);
    auto inset = Scale(menuInset, dpi);
    auto width = canvas.Bounds().right;
    auto foreground = style_.acrylic.Foreground();
    // The title lines up with the items' text, as in Windows' menu.
    RECT title{padding + inset + IconsWidth(dpi), padding, width - padding - inset, padding + row_};
    canvas.Text(title_, title, labelFormat, style_.font, foreground);
    auto line = title.bottom + Scale(menuSeparator, dpi) / 2;
    canvas.Fill({0, line, width, line + Scale(1, dpi)}, foreground, dividerOpacity, 0);
    for (std::size_t index = 0; index < items_.size(); ++index)
    {
        auto const& item = items_[index];
        auto row = Bounds(index);
        if (hover_ == index)
        {
            canvas.Fill(row, foreground, style_.hoverOpacity, Scale(style_.radius, dpi));
        }
        auto left = row.left + inset;
        RECT icon{left, row.top, left + Scale(menuIconSize, dpi), row.bottom};
        canvas.Text(std::wstring(1, item.glyph), icon, DT_SINGLELINE | DT_CENTER | DT_VCENTER, style_.icons,
            foreground);
        RECT text{left + IconsWidth(dpi), row.top, row.right - inset, row.bottom};
        canvas.Text(item.text, text, labelFormat, style_.font, foreground);
    }
}

int MoreMenu::ItemsTop(UINT dpi) const
{
    return Scale(menuPadding + menuSeparator, dpi) + row_;
}

int MoreMenu::IconsWidth(UINT dpi) const
{
    return Scale(menuIconSize + menuIconGap, dpi);
}

std::optional<std::size_t> MoreMenu::ItemAt(POINT point) const
{
    for (std::size_t item = 0; item < items_.size(); ++item)
    {
        auto bounds = Bounds(item);
        if (PtInRect(&bounds, point))
        {
            return item;
        }
    }
    return std::nullopt;
}

RECT MoreMenu::Bounds(std::size_t item) const
{
    RECT bounds{};
    GetClientRect(window_, &bounds);
    auto dpi = GetDpiForWindow(window_);
    auto padding = Scale(menuPadding, dpi);
    auto top = ItemsTop(dpi) + static_cast<int>(item) * row_;
    return {padding, top, bounds.right - padding, top + row_};
}

void MoreMenu::Hover(std::optional<std::size_t> item)
{
    if (item != hover_)
    {
        hover_ = item;
        InvalidateRect(window_, nullptr, FALSE);
        NotifyWinEvent(EVENT_OBJECT_FOCUS, window_, OBJID_CLIENT,
            item ? static_cast<LONG>(*item + 1) : CHILDID_SELF);
    }
}

void MoreMenu::Choose(std::size_t item)
{
    // A copy, because the code it runs may open the menu again.
    auto run = items_[item].run;
    events_.chosen();
    run();
}

LRESULT CALLBACK MoreMenu::Procedure(HWND window, UINT message, WPARAM first, LPARAM second)
{
    auto owner = reinterpret_cast<MoreMenu*>(GetWindowLongPtrW(window, GWLP_USERDATA));
    if (message == WM_NCCREATE)
    {
        owner = static_cast<MoreMenu*>(reinterpret_cast<CREATESTRUCTW*>(second)->lpCreateParams);
        owner->window_ = window;
        SetWindowLongPtrW(window, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(owner));
    }
    return owner ? owner->Handle(window, message, first, second) :
        DefWindowProcW(window, message, first, second);
}

LRESULT MoreMenu::Handle(HWND window, UINT message, WPARAM first, LPARAM second)
{
    switch (message)
    {
    case WM_GETOBJECT:
        if (static_cast<LONG>(second) == OBJID_CLIENT)
        {
            return accessibility_.Serve(window, first);
        }
        break;
    case WM_COMMAND:
        if (first > 0 && first <= items_.size())
        {
            Choose(first - 1);
        }
        return 0;
    case WM_MOUSEMOVE:
    {
        TRACKMOUSEEVENT track{sizeof(track), TME_LEAVE, window, 0};
        TrackMouseEvent(&track);
        Hover(ItemAt({GET_X_LPARAM(second), GET_Y_LPARAM(second)}));
        return 0;
    }
    case WM_MOUSELEAVE:
        Hover(std::nullopt);
        return 0;
    case WM_LBUTTONUP:
        if (auto item = ItemAt({GET_X_LPARAM(second), GET_Y_LPARAM(second)}))
        {
            Choose(*item);
        }
        return 0;
    case WM_KEYDOWN:
    {
        if (first == VK_F10 && (second & keyHeld))
            return 0;
        auto count = items_.size();
        if (first == VK_ESCAPE || first == VK_F10)
        {
            DestroyWindow(window);
            events_.dismissed();
        }
        else if (first == VK_DOWN)
        {
            Hover(hover_ ? (*hover_ + 1) % count : 0);
        }
        else if (first == VK_UP)
        {
            Hover(hover_ ? (*hover_ + count - 1) % count : count - 1);
        }
        else if ((first == VK_RETURN || first == VK_SPACE) && hover_)
        {
            Choose(*hover_);
        }
        return 0;
    }
    case WM_KEYUP:
        if (first == VK_F10)
            return 0;
        break;
    case WM_ACTIVATE:
        // A click elsewhere closes the menu, as it closes Windows' own.
        if (LOWORD(first) == WA_INACTIVE)
        {
            PostMessageW(window, WM_CLOSE, 0, 0);
        }
        break;
    case WM_PAINT:
        Paint(window);
        return 0;
    case WM_NCDESTROY:
        NotifyWinEvent(EVENT_SYSTEM_MENUPOPUPEND, window, OBJID_CLIENT, CHILDID_SELF);
        accessibility_.Disconnect();
        window_ = nullptr;
        hover_.reset();
        events_.closed();
        break;
    }
    if (auto result = style_.acrylic.Handle(window, message, style_.theme))
    {
        return *result;
    }
    return DefWindowProcW(window, message, first, second);
}
}
