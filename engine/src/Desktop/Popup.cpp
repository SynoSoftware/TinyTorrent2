#include "Desktop/Popup.h"
#include "Engine.h"
#include <algorithm>
#include <cmath>
#include <sstream>
#include <utility>
#include <oleacc.h>
#include <windowsx.h>
#include <commctrl.h>

namespace tt::desktop
{
namespace
{
constexpr wchar_t windowClass[] = L"TinyTorrent.Popup";
constexpr UINT_PTR closeTimer = 1;
constexpr UINT_PTR slideTimer = 2;
// The slide in from the screen's edge and back out, as Windows notifications
// arrive and leave.
constexpr ULONGLONG slideDuration = 250;
constexpr UINT slideInterval = 10;
// Seconds, when Windows does not say how long notifications stay.
constexpr ULONG defaultDuration = 5;
// Segoe MDL2 Assets' ChromeClose, which Windows 10 and 11 both have.
constexpr wchar_t closeGlyph[] = L"\xE8BB";
// Segoe MDL2 Assets' More, the button Windows' own notifications show.
constexpr wchar_t moreGlyph[] = L"\xE712";
// Syno.Segoe.X, the Dismiss button's icon.
constexpr wchar_t dismissGlyph = L'\uE711';
constexpr UINT textFormat = DT_WORDBREAK | DT_EDITCONTROL | DT_NOPREFIX | DT_END_ELLIPSIS;
constexpr UINT labelFormat = DT_SINGLELINE | DT_VCENTER | DT_NOPREFIX | DT_END_ELLIPSIS;
constexpr UINT detailFormat = DT_SINGLELINE | DT_NOPREFIX;
constexpr UINT subjectFormat = detailFormat | DT_END_ELLIPSIS;
// A WM_KEYDOWN and WM_SYSKEYDOWN flag: the key was already down, because it
// repeats or was held before the popup had the focus.
constexpr LPARAM keyHeld = 1 << 30;

// Layout in effective pixels.
constexpr int popupWidth = 360;
constexpr int padding = 16;
constexpr int margin = 12;
constexpr int iconSize = 16;
constexpr int iconGap = 8;
constexpr int titleGap = 12;
constexpr int bodyGap = 8;
constexpr int detailGap = 12;
constexpr int actionGap = 16;
constexpr int actionHeight = 32;
constexpr int actionSpacing = 8;
constexpr int actionInset = 12;
// The window's buttons: a 16-pixel icon, 8 pixels before the word.
constexpr int actionIconSize = 16;
constexpr int actionIconGap = 8;
// Fluent's focus visual: a 2-pixel ring a pixel outside the button.
constexpr int focusWidth = 2;
constexpr int focusGap = 1;
constexpr int edgeWidth = 1;
constexpr int lineGap = 4;
constexpr int fontSize = 14;
constexpr int captionSize = 12;
constexpr int closeSize = 32;
constexpr int closeInset = 8;
constexpr int glyphSize = 10;
constexpr int radius = 4;
// Bound long names and diagnostics so a burst cannot fill the work area.
constexpr int textLimit = 160;

// The fill of the foreground colour over the backdrop under the pointer, out of 255.
constexpr BYTE hoverOpacity = 0x1A;
// The fill of a pressed button, below its rest fill as Fluent's pressed
// state is, out of 255.
constexpr BYTE pressedOpacity = 0x08;
// The fill of a button at rest, Fluent's subtle control fill, out of 255.
constexpr BYTE buttonOpacity = 0x0F;

// The monitor where Windows shows its notifications: the taskbar's.
MONITORINFO Taskbar()
{
    MONITORINFO monitor{sizeof(monitor)};
    GetMonitorInfoW(MonitorFromWindow(FindWindowW(L"Shell_TrayWnd", nullptr), MONITOR_DEFAULTTOPRIMARY),
        &monitor);
    return monitor;
}

// Windows' accessibility setting for how long notifications stay, in milliseconds.
UINT Duration()
{
    ULONG seconds = 0;
    if (!SystemParametersInfoW(SPI_GETMESSAGEDURATION, 0, &seconds, 0) || seconds == 0)
    {
        seconds = defaultDuration;
    }
    return seconds * 1000;
}

// Segoe Fluent Icons, Windows 11's icon font, which the window's icons use.
// Windows 10 lacks it; Segoe MDL2 Assets there has every glyph the popup draws.
wchar_t const* IconFont()
{
    static wchar_t const* const face = []
    {
        LOGFONTW query{};
        query.lfCharSet = DEFAULT_CHARSET;
        wcscpy_s(query.lfFaceName, L"Segoe Fluent Icons");
        auto found = false;
        auto device = GetDC(nullptr);
        EnumFontFamiliesExW(
            device, &query,
            [](LOGFONTW const*, TEXTMETRICW const*, DWORD, LPARAM found)
            {
                *reinterpret_cast<bool*>(found) = true;
                return 0;
            },
            reinterpret_cast<LPARAM>(&found), 0);
        ReleaseDC(nullptr, device);
        return found ? L"Segoe Fluent Icons" : L"Segoe MDL2 Assets";
    }();
    return face;
}
}

Popup::Popup(Strings const& strings)
    : strings_(strings), accessibility_(*this),
      menu_({.acrylic = acrylic_, .theme = theme_, .font = font_, .icons = icons_, .hoverOpacity = hoverOpacity,
                .radius = radius},
          {.closed = [this] { OnMenuClosed(); }, .dismissed = [this] { OnMenuDismissed(); },
              .chosen = [this] { Close(); }})
{
    Acrylic::Register(windowClass, Procedure);
}

Popup::~Popup()
{
    Close();
}

void Popup::Show(Content toast)
{
    // A prompt's or an interactive toast's window has other styles. Closing
    // it before the new content is stored keeps its teardown on its own
    // content.
    if (asking_ || Interactive() != (toast.stay == ToastStay::Interactive))
    {
        Close();
    }
    // The menu belongs to the content it was opened for.
    menu_.Close();
    toast.actions.push_back(Dismiss(toast.dismissed));
    content_ = std::move(toast);
    Present();
    if (!window_)
    {
        return;
    }
    // Screen readers announce the alert also when the toast takes no focus.
    NotifyWinEvent(EVENT_SYSTEM_ALERT, window_, OBJID_CLIENT, CHILDID_SELF);
    if (Interactive())
    {
        Focus(Answer());
        SetForegroundWindow(window_);
        SetFocus(window_);
    }
    ScheduleClose();
}

void Popup::Update(Content const& toast)
{
    if (!window_ || asking_)
        return;
    content_.title = toast.title;
    content_.subject = toast.subject;
    content_.body = toast.body;
    content_.detail = toast.detail;
    content_.location = toast.location;
    // A new count can change what the toast and its buttons do, such as Show
    // torrent for one torrent and Retry all for several.
    content_.select = toast.select;
    content_.dismissed = toast.dismissed;
    auto previous = std::exchange(content_.actions, toast.actions);
    content_.actions.push_back(Dismiss(toast.dismissed));
    Refresh();
    Settle(previous);
    InvalidateRect(window_, nullptr, FALSE);
}

void Popup::Settle(std::vector<Action> const& previous)
{
    auto kept = [this, &previous](std::size_t index)
    {
        return index < content_.actions.size() && index < previous.size() && content_.actions[index].enabled &&
            content_.actions[index].automationId == previous[index].automationId;
    };
    auto stale = [&kept](std::optional<Target> const& target)
    {
        return target && target->part == PopupPart::Action && !kept(target->index);
    };
    if (stale(pressed_))
    {
        pressed_.reset();
    }
    if (stale(hover_))
    {
        hover_.reset();
    }
    if (focused_ && !kept(*focused_))
    {
        Focus(std::nullopt);
    }
    if (!focused_ && (asking_ || Interactive()))
    {
        Focus(Answer());
    }
    for (std::size_t index = 0; index < content_.actions.size(); ++index)
    {
        if (index >= previous.size() || previous[index].enabled != content_.actions[index].enabled)
        {
            NotifyWinEvent(EVENT_OBJECT_STATECHANGE, window_, OBJID_CLIENT, static_cast<LONG>(index + 1));
        }
    }
}

// Invoke closes the toast before it runs the action.
Popup::Action Popup::Dismiss(std::function<void()> dismissed) const
{
    return {.glyph = dismissGlyph, .label = strings_.Text("notification", "dismiss"),
        .run = dismissed ? std::move(dismissed) : [] {}, .automationId = L"Dismiss"};
}

void Popup::CloseForPerson()
{
    // A copy, because the code it runs may replace the content.
    auto dismissed = content_.dismissed;
    Close();
    if (dismissed)
    {
        dismissed();
    }
}

void Popup::Ask(Prompt prompt, std::vector<MenuItem> menu)
{
    // A toast's window has other styles, so it closes before the prompt
    // replaces the content. Its More menu closes with it.
    auto asking = asking_;
    if (!asking)
    {
        Close();
    }
    else
    {
        menu_.Close();
    }
    auto menuTitle = prompt.title;
    Content content{.title = std::move(prompt.title), .body = std::move(prompt.body),
        .dismissed = std::move(prompt.dismissed), .location = std::move(prompt.location),
        .menuTitle = std::move(menuTitle), .menu = std::move(menu), .stay = ToastStay::Interactive};
    content.actions.push_back(std::move(prompt.answer));
    for (auto& action : prompt.others)
    {
        content.actions.push_back(std::move(action));
    }
    if (!asking)
    {
        content_ = std::move(content);
        asking_ = true;
        Present();
        if (!window_)
        {
            asking_ = false;
            CloseForPerson();
            return;
        }
        Focus(Answer());
        SetForegroundWindow(window_);
        SetFocus(window_);
        return;
    }
    auto previous = std::exchange(content_, std::move(content));
    Refresh();
    Settle(previous.actions);
    if (previous.title != content_.title || previous.body != content_.body)
    {
        NotifyWinEvent(EVENT_OBJECT_NAMECHANGE, window_, OBJID_CLIENT, CHILDID_SELF);
        NotifyWinEvent(EVENT_SYSTEM_ALERT, window_, OBJID_CLIENT, CHILDID_SELF);
    }
}

void Popup::Create()
{
    // Created hidden on the taskbar's monitor, so it has that monitor's DPI
    // before Layout sizes it. A toast stays above other windows without a
    // taskbar button, and only an interactive one takes the focus. A prompt
    // has a taskbar button and an Alt+Tab entry, so the person can return to
    // it, and is not topmost, so it never covers a window the person turns
    // to, such as the other TinyTorrent's own confirmation.
    auto work = Taskbar().rcWork;
    DWORD style = WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
    if (asking_)
    {
        style = 0;
    }
    else if (content_.stay != ToastStay::Interactive)
    {
        style |= WS_EX_NOACTIVATE;
    }
    CreateWindowExW(style, windowClass, productName, Acrylic::frame,
        (work.left + work.right) / 2, (work.top + work.bottom) / 2, 1, 1, nullptr, nullptr,
        GetModuleHandleW(nullptr), this);
    if (!window_)
    {
        return;
    }
    // A toast is mostly inactive, so the tooltip shows without activation.
    tooltip_ = CreateWindowExW(WS_EX_TOPMOST, TOOLTIPS_CLASSW, nullptr, WS_POPUP | TTS_ALWAYSTIP | TTS_NOPREFIX,
        CW_USEDEFAULT, CW_USEDEFAULT, CW_USEDEFAULT, CW_USEDEFAULT, window_, nullptr, GetModuleHandleW(nullptr),
        nullptr);
}

bool Popup::Interactive() const
{
    return window_ && content_.stay == ToastStay::Interactive;
}

std::size_t Popup::Answer() const
{
    // A prompt's answer comes first, and Dismiss last.
    return asking_ ? 0 : content_.actions.size() - 1;
}

void Popup::Present()
{
    if (!window_)
    {
        Create();
    }
    if (!window_)
    {
        return;
    }
    auto shown = IsWindowVisible(window_) != FALSE;
    // New content stops a slide out, so the popup stays for its full time.
    KillTimer(window_, closeTimer);
    StopSlide();
    Refresh();
    acrylic_.Apply(window_, theme_);
    if (!shown && Slides())
    {
        StartSlide(false);
    }
    ShowWindow(window_, Interactive() ? SW_SHOW : SW_SHOWNOACTIVATE);
}

// The taskbar and Alt+Tab name a prompt by its window text; accessibility
// reads the whole content from the popup's own object.
void Popup::Refresh()
{
    Layout();
    SetWindowTextW(window_, content_.title.c_str());
}

void Popup::Close()
{
    if (window_)
    {
        DestroyWindow(window_);
    }
    DeleteFonts();
}

void Popup::Wait(std::function<bool()> const& waiting, std::function<void(MSG const&)> const& thread)
{
    while (waiting())
    {
        MSG message{};
        auto received = GetMessageW(&message, nullptr, 0, 0);
        if (received == 0)
        {
            PostQuitMessage(static_cast<int>(message.wParam));
            return;
        }
        if (received < 0)
        {
            return;
        }
        if (!message.hwnd && thread)
        {
            thread(message);
            continue;
        }
        TranslateMessage(&message);
        DispatchMessageW(&message);
    }
}

void Popup::ScheduleClose()
{
    if (content_.stay == ToastStay::Timed && !tracking_ && !IsMenuOpen())
    {
        SetTimer(window_, closeTimer, Duration(), nullptr);
    }
}

void Popup::SetTheme(Theme theme)
{
    if (theme == theme_)
    {
        return;
    }
    theme_ = theme;
    if (window_)
    {
        acrylic_.Apply(window_, theme_);
    }
    menu_.ApplyTheme();
}

void Popup::DeleteFonts()
{
    for (auto font : {&font_, &caption_, &headline_, &glyphs_, &icons_})
    {
        if (*font)
        {
            DeleteObject(*font);
            *font = nullptr;
        }
    }
}

// Sizes the popup to its text and places it in the corner of the work area
// beside the notification area.
void Popup::Layout()
{
    auto dpi = GetDpiForWindow(window_);
    DeleteFonts();
    auto message = Acrylic::MessageFont(dpi);
    message.lfHeight = -Scale(captionSize, dpi);
    caption_ = CreateFontIndirectW(&message);
    message.lfHeight = -Scale(fontSize, dpi);
    font_ = CreateFontIndirectW(&message);
    auto headline = message;
    headline.lfWeight = FW_SEMIBOLD;
    headline_ = CreateFontIndirectW(&headline);
    LOGFONTW glyph{};
    glyph.lfHeight = -Scale(glyphSize, dpi);
    glyph.lfCharSet = DEFAULT_CHARSET;
    wcscpy_s(glyph.lfFaceName, L"Segoe MDL2 Assets");
    glyphs_ = CreateFontIndirectW(&glyph);
    glyph.lfHeight = -Scale(actionIconSize, dpi);
    wcscpy_s(glyph.lfFaceName, IconFont());
    icons_ = CreateFontIndirectW(&glyph);

    auto width = Scale(popupWidth, dpi);
    auto inset = Scale(padding, dpi);
    auto device = GetDC(window_);
    // The popup widens until every button holds its whole label, because
    // the buttons share equal widths and a cut action label hides the action.
    if (!content_.actions.empty())
    {
        auto previous = SelectObject(device, font_);
        LONG widest = 0;
        for (auto const& action : content_.actions)
        {
            SIZE label{};
            GetTextExtentPoint32W(device, action.label.c_str(), static_cast<int>(action.label.size()), &label);
            widest = std::max(widest, label.cx);
        }
        SelectObject(device, previous);
        auto icon = Scale(actionIconSize, dpi) + Scale(actionIconGap, dpi);
        auto count = static_cast<LONG>(content_.actions.size());
        auto button = widest + icon + 2 * Scale(actionInset, dpi);
        width = std::max<LONG>(width, 2 * inset + count * button + (count - 1) * Scale(actionSpacing, dpi));
    }
    close_ = {width - Scale(closeInset + closeSize, dpi), Scale(closeInset, dpi), width - Scale(closeInset, dpi),
        Scale(closeInset + closeSize, dpi)};
    more_ = {close_.left - Scale(closeSize, dpi), close_.top, close_.left, close_.bottom};
    header_ = {inset, close_.top, close_.left, close_.bottom};
    auto measure = [&](std::wstring const& text, HFONT font, LONG top)
    {
        RECT bounds{inset, top, width - inset, top};
        if (text.empty())
        {
            return bounds;
        }
        auto previous = SelectObject(device, font);
        DrawTextW(device, text.c_str(), -1, &bounds, DT_CALCRECT | textFormat);
        SelectObject(device, previous);
        bounds.right = width - inset;
        bounds.bottom = std::min<LONG>(bounds.bottom, top + Scale(textLimit, dpi));
        return bounds;
    };
    title_ = measure(content_.title, headline_, header_.bottom + Scale(titleGap, dpi));
    auto bottom = title_.bottom;
    subject_ = {};
    cut_ = false;
    if (!content_.subject.empty())
    {
        auto previous = SelectObject(device, font_);
        SIZE name{};
        GetTextExtentPoint32W(device, content_.subject.c_str(), static_cast<int>(content_.subject.size()), &name);
        SelectObject(device, previous);
        auto top = bottom + Scale(bodyGap, dpi);
        subject_ = {inset, top, width - inset, top + name.cy};
        cut_ = name.cx > subject_.right - subject_.left;
        bottom = subject_.bottom;
    }
    body_ = {};
    if (!content_.body.empty())
    {
        // An empty line separates the message from the name.
        auto gap = content_.subject.empty() ? Scale(bodyGap, dpi) : subject_.bottom - subject_.top;
        body_ = measure(content_.body, font_, bottom + gap);
        bottom = body_.bottom;
    }
    detail_ = {};
    auto lines = Lines();
    if (!lines.empty())
    {
        auto line = LineHeight(device);
        auto height = std::min<LONG>(static_cast<LONG>(lines.size()) * (line + Scale(lineGap, dpi)) -
            Scale(lineGap, dpi), Scale(textLimit, dpi));
        detail_ = {inset, bottom + Scale(detailGap, dpi), width - inset,
            bottom + Scale(detailGap, dpi) + height};
        bottom = detail_.bottom;
    }
    actions_.clear();
    if (!content_.actions.empty())
    {
        auto count = static_cast<LONG>(content_.actions.size());
        auto spacing = Scale(actionSpacing, dpi);
        auto each = (width - 2 * inset - spacing * (count - 1)) / count;
        auto top = bottom + Scale(actionGap, dpi);
        for (LONG index = 0; index < count; ++index)
        {
            auto left = inset + index * (each + spacing);
            actions_.push_back({left, top, left + each, top + Scale(actionHeight, dpi)});
        }
        bottom = actions_.back().bottom;
    }
    SetTooltips();
    ReleaseDC(window_, device);
    auto height = bottom + inset;
    auto work = Taskbar().rcWork;
    place_ = {work.right - Scale(margin, dpi) - width, work.bottom - Scale(margin, dpi) - height};
    // A slide keeps moving the popup toward or away from its new place. A
    // prompt keeps its place in the z-order, so asking again never raises it
    // over a window the person turned to.
    auto move = sliding_ ? SWP_NOMOVE : 0;
    auto order = asking_ ? SWP_NOZORDER : 0;
    SetWindowPos(window_, HWND_TOPMOST, place_.x, place_.y, width, height, SWP_NOACTIVATE | move | order);
    InvalidateRect(window_, nullptr, FALSE);
}

LONG Popup::LineHeight(HDC device) const
{
    auto previous = SelectObject(device, caption_);
    TEXTMETRICW metrics{};
    GetTextMetricsW(device, &metrics);
    SelectObject(device, previous);
    return metrics.tmHeight;
}

// Windows' animation effects setting stills the popup, as it stills Windows'
// own notifications. A popup that would slide onto a monitor beyond the
// taskbar's right edge appears without the slide.
bool Popup::Slides() const
{
    BOOL animates = TRUE;
    SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, &animates, 0);
    if (!animates)
    {
        return false;
    }
    auto monitor = Taskbar();
    RECT bounds{};
    GetWindowRect(window_, &bounds);
    RECT path{monitor.rcMonitor.right, place_.y, monitor.rcWork.right + bounds.right - bounds.left,
        place_.y + bounds.bottom - bounds.top};
    return IsRectEmpty(&path) || !MonitorFromRect(&path, MONITOR_DEFAULTTONULL);
}

void Popup::StartSlide(bool leaving)
{
    sliding_ = Sliding{GetTickCount64(), leaving};
    Slide();
    SetTimer(window_, slideTimer, slideInterval, nullptr);
}

void Popup::StopSlide()
{
    KillTimer(window_, slideTimer);
    sliding_.reset();
}

// Moves the popup between its place and beyond the work area's edge, easing
// toward rest as Windows' own motion does. A popup that has left closes.
void Popup::Slide()
{
    auto elapsed = GetTickCount64() - sliding_->start;
    auto progress = std::min(1.0, static_cast<double>(elapsed) / slideDuration);
    auto away = sliding_->leaving ? progress * progress * progress : std::pow(1 - progress, 3);
    auto distance = Taskbar().rcWork.right - place_.x;
    SetWindowPos(window_, nullptr, place_.x + static_cast<int>(distance * away), place_.y, 0, 0,
        SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    if (progress < 1)
    {
        return;
    }
    if (sliding_->leaving)
    {
        Close();
        return;
    }
    StopSlide();
}

void Popup::Paint(HWND window)
{
    Acrylic::Canvas canvas(acrylic_, window);
    auto dpi = GetDpiForWindow(window);
    auto corner = Scale(radius, dpi);
    auto foreground = acrylic_.Foreground();
    auto size = Scale(iconSize, dpi);
    canvas.Icon({header_.left, (header_.top + header_.bottom - size) / 2}, size, content_.icon);
    // A mouse press shows while the pointer stays on its part, as on Windows'
    // buttons; a key press shows until its release.
    auto fill = [this](Target target, BYTE rest)
    {
        if (pressed_ == target && (GetCapture() != window_ || hover_ == target))
        {
            return pressedOpacity;
        }
        return hover_ == target ? hoverOpacity : rest;
    };
    // Keyboard users see More while the popup has focus, without a pointer.
    auto showsMore = !content_.menu.empty() && (hover_ || menu_.IsOpen() || GetFocus() == window_);
    RECT name{header_.left + size + Scale(iconGap, dpi), header_.top, showsMore ? more_.left : header_.right,
        header_.bottom};
    canvas.Text(productName, name, labelFormat, caption_, foreground);
    if (showsMore)
    {
        if (auto opacity = menu_.IsOpen() ? hoverOpacity : fill({PopupPart::More}, 0))
        {
            canvas.Fill(more_, foreground, opacity, corner);
        }
        canvas.Text(moreGlyph, more_, DT_SINGLELINE | DT_CENTER | DT_VCENTER, glyphs_, foreground);
    }
    if (auto opacity = fill({PopupPart::Close}, 0))
    {
        canvas.Fill(close_, foreground, opacity, corner);
    }
    canvas.Text(closeGlyph, close_, DT_SINGLELINE | DT_CENTER | DT_VCENTER, glyphs_, foreground);
    canvas.Text(content_.title, title_, textFormat, headline_, foreground);
    canvas.Text(content_.subject, subject_, subjectFormat, font_, foreground);
    canvas.Text(content_.body, body_, textFormat, font_, foreground);
    auto height = LineHeight(canvas.Device());
    auto bounds = detail_;
    for (auto const& line : Lines())
    {
        if (bounds.top + height > detail_.bottom)
        {
            break;
        }
        bounds.bottom = bounds.top + height;
        auto ellipsis = line.find(L'\\') == std::wstring::npos ? DT_END_ELLIPSIS : DT_PATH_ELLIPSIS;
        canvas.Text(line, bounds, detailFormat | ellipsis, caption_, foreground);
        bounds.top = bounds.bottom + Scale(lineGap, dpi);
    }
    auto iconWidth = Scale(actionIconSize, dpi) + Scale(actionIconGap, dpi);
    auto focused = GetFocus() == window_;
    auto previous = SelectObject(canvas.Device(), font_);
    for (std::size_t index = 0; index < actions_.size(); ++index)
    {
        auto const& action = content_.actions[index];
        auto button = actions_[index];
        auto opacity = action.enabled ? fill({PopupPart::Action, index}, buttonOpacity) : buttonOpacity;
        canvas.Fill(button, foreground, opacity, corner);
        if (auto edge = acrylic_.Edge())
        {
            canvas.Stroke(button, *edge, Scale(edgeWidth, dpi), corner);
        }
        // With no emphasised button, the ring is what shows where Enter goes.
        if (focused && focused_ == index)
        {
            auto ring = button;
            auto offset = Scale(focusWidth + focusGap, dpi);
            InflateRect(&ring, offset, offset);
            canvas.Stroke(ring, acrylic_.Focus(), Scale(focusWidth, dpi), corner + offset);
        }
        auto color = action.enabled ? foreground : acrylic_.Disabled();
        SIZE label{};
        GetTextExtentPoint32W(canvas.Device(), action.label.c_str(), static_cast<int>(action.label.size()), &label);
        // The icon and word are centred together, and a word too long for the
        // button ends in an ellipsis.
        auto inner = Scale(actionInset, dpi);
        auto left = std::max<LONG>(button.left + inner,
            (button.left + button.right - iconWidth - label.cx) / 2);
        RECT glyph{left, button.top, left + Scale(actionIconSize, dpi), button.bottom};
        canvas.Text(std::wstring(1, action.glyph), glyph, DT_SINGLELINE | DT_CENTER | DT_VCENTER, icons_, color);
        RECT text{left + iconWidth, button.top, button.right - inner, button.bottom};
        canvas.Text(action.label, text, labelFormat, font_, color);
    }
    SelectObject(canvas.Device(), previous);
}

void Popup::Hover(std::optional<Target> target)
{
    if (target != hover_)
    {
        hover_ = target;
        InvalidateRect(window_, nullptr, FALSE);
    }
}

std::optional<Popup::Target> Popup::PartAt(POINT point) const
{
    RECT client{};
    GetClientRect(window_, &client);
    if (!PtInRect(&client, point))
    {
        return std::nullopt;
    }
    if (PtInRect(&close_, point))
    {
        return Target{PopupPart::Close};
    }
    if (!content_.menu.empty() && PtInRect(&more_, point))
    {
        return Target{PopupPart::More};
    }
    for (std::size_t index = 0; index < actions_.size(); ++index)
    {
        if (PtInRect(&actions_[index], point))
        {
            return Target{PopupPart::Action, index};
        }
    }
    return Target{PopupPart::Body};
}

void Popup::SetTooltips()
{
    if (!tooltip_)
    {
        return;
    }
    TOOLINFOW tool{sizeof(tool)};
    tool.hwnd = window_;
    // Each tool's id is its index, so the earlier ids are known.
    for (auto count = SendMessageW(tooltip_, TTM_GETTOOLCOUNT, 0, 0); count > 0; --count)
    {
        tool.uId = static_cast<UINT_PTR>(count - 1);
        SendMessageW(tooltip_, TTM_DELTOOLW, 0, reinterpret_cast<LPARAM>(&tool));
    }
    tool.uFlags = TTF_SUBCLASS;
    tool.uId = 0;
    auto add = [this, &tool](RECT const& bounds, std::wstring const& text)
    {
        tool.rect = bounds;
        tool.lpszText = const_cast<LPWSTR>(text.c_str());
        SendMessageW(tooltip_, TTM_ADDTOOLW, 0, reinterpret_cast<LPARAM>(&tool));
        ++tool.uId;
    };
    for (std::size_t index = 0; index < actions_.size(); ++index)
    {
        add(actions_[index], content_.actions[index].tooltip);
    }
    if (content_.location)
    {
        add(detail_, content_.location->path.native());
    }
    if (cut_)
    {
        add(subject_, content_.subject);
    }
    add(close_, strings_.Text("notification", "close"));
    if (!content_.menu.empty())
    {
        add(more_, strings_.Text("notification", "more"));
    }
}

std::vector<std::wstring> Popup::Lines() const
{
    std::vector<std::wstring> lines;
    if (content_.location)
    {
        lines.push_back(content_.location->caption);
        lines.push_back(content_.location->path.wstring());
    }
    std::wistringstream detail(content_.detail);
    for (std::wstring line; std::getline(detail, line);)
    {
        lines.push_back(std::move(line));
    }
    return lines;
}

// The window first, then the buttons, so a button's child ID is its index
// plus one, then Close and More.
std::vector<Popup::Target> Popup::Targets() const
{
    std::vector<Target> targets{{PopupPart::Body}};
    for (std::size_t index = 0; index < content_.actions.size(); ++index)
    {
        targets.push_back({PopupPart::Action, index});
    }
    targets.push_back({PopupPart::Close});
    // Listed whether or not the pointer shows it, so a person without a
    // pointer can reach the menu.
    if (!content_.menu.empty())
    {
        targets.push_back({PopupPart::More});
    }
    return targets;
}

std::vector<Accessibility::Element> Popup::Elements() const
{
    RECT client{};
    GetClientRect(window_, &client);
    long hidden = IsWindowVisible(window_) ? 0 : STATE_SYSTEM_INVISIBLE;
    auto focused = GetFocus() == window_;
    std::vector<Accessibility::Element> elements;
    for (auto target : Targets())
    {
        switch (target.part)
        {
        case PopupPart::Body:
        {
            // The whole content, which an alert announces.
            auto text = content_.title;
            for (auto const& part : {content_.subject, content_.body})
            {
                if (!part.empty())
                {
                    text += L"\n" + part;
                }
            }
            for (auto const& line : Lines())
            {
                text += L"\n" + line;
            }
            long state = hidden;
            if (Interactive())
            {
                state |= STATE_SYSTEM_FOCUSABLE | (focused && !focused_ ? STATE_SYSTEM_FOCUSED : 0);
            }
            elements.push_back({.name = std::move(text), .role = asking_ ? ROLE_SYSTEM_DIALOG : ROLE_SYSTEM_ALERT,
                .state = state, .defaultAction = content_.select ? content_.title : std::wstring(),
                .bounds = client});
            break;
        }
        case PopupPart::Action:
        {
            auto const& action = content_.actions[target.index];
            long state = hidden;
            if (!action.enabled)
            {
                state |= STATE_SYSTEM_UNAVAILABLE;
            }
            else if (Interactive())
            {
                state |= STATE_SYSTEM_FOCUSABLE;
            }
            if (Interactive() && Answer() == target.index)
            {
                state |= STATE_SYSTEM_DEFAULT;
            }
            if (focused && focused_ == target.index)
            {
                state |= STATE_SYSTEM_FOCUSED;
            }
            if (pressed_ == target)
            {
                state |= STATE_SYSTEM_PRESSED;
            }
            auto bounds = target.index < actions_.size() ? actions_[target.index] : RECT{};
            elements.push_back({.name = action.label, .description = action.tooltip,
                .automationId = action.automationId, .role = ROLE_SYSTEM_PUSHBUTTON, .state = state,
                .defaultAction = action.label, .bounds = bounds});
            break;
        }
        case PopupPart::Close:
        {
            auto name = strings_.Text("notification", "close");
            elements.push_back({.name = name, .automationId = L"Close", .role = ROLE_SYSTEM_PUSHBUTTON,
                .state = hidden, .defaultAction = name, .bounds = close_});
            break;
        }
        case PopupPart::More:
        {
            auto name = strings_.Text("notification", "more");
            auto state = hidden | STATE_SYSTEM_HASPOPUP |
                (menu_.IsOpen() ? STATE_SYSTEM_EXPANDED : STATE_SYSTEM_COLLAPSED);
            elements.push_back({.name = name, .automationId = L"More", .role = ROLE_SYSTEM_BUTTONMENU,
                .state = state, .defaultAction = name, .bounds = more_});
            break;
        }
        }
    }
    return elements;
}

std::optional<long> Popup::FocusedChild() const
{
    if (GetFocus() != window_)
    {
        return std::nullopt;
    }
    return focused_ ? static_cast<long>(*focused_ + 1) : CHILDID_SELF;
}

bool Popup::Select(long child, long flags)
{
    // Only a prompt or an interactive toast takes the focus, and then only
    // its window and its enabled buttons do.
    if (!Interactive() || !(flags & SELFLAG_TAKEFOCUS))
    {
        return false;
    }
    auto target = Targets()[child];
    if (target.part == PopupPart::Body)
    {
        Focus(std::nullopt);
    }
    else if (target.part != PopupPart::Action || !Focus(target.index))
    {
        return false;
    }
    SetFocus(window_);
    return true;
}

bool Popup::Focus(std::optional<std::size_t> action)
{
    if (action && !content_.actions[*action].enabled)
    {
        return false;
    }
    focused_ = action;
    InvalidateRect(window_, nullptr, FALSE);
    if (GetFocus() == window_)
    {
        NotifyWinEvent(EVENT_OBJECT_FOCUS, window_, OBJID_CLIENT,
            action ? static_cast<LONG>(*action + 1) : CHILDID_SELF);
    }
    return true;
}

void Popup::Run(Target target)
{
    switch (target.part)
    {
    case PopupPart::More:
        // Accessibility toggles the menu here. A click on More closes an open
        // menu with its press.
        if (menu_.IsOpen())
        {
            menu_.Close();
        }
        else
        {
            OpenMenu();
        }
        return;
    case PopupPart::Close:
        CloseForPerson();
        return;
    case PopupPart::Action:
        Invoke(target.index);
        return;
    case PopupPart::Body:
        // Only Close and Dismiss close a toast before its time, so selecting
        // its message does nothing unless the content acts on it, which a
        // prompt's never does.
        if (content_.select)
        {
            // A copy, because the code it runs may replace the content.
            auto select = content_.select;
            Close();
            select();
        }
        return;
    }
}

void Popup::Invoke(std::size_t index)
{
    if (!content_.actions[index].enabled)
    {
        return;
    }
    ReleaseCapture();
    // A copy, because the code it runs may replace the content.
    auto action = content_.actions[index];
    if (action.closes)
    {
        Close();
    }
    action.run();
}

// Windows runs the menu in its own message loop, in which an update can change
// the content or close the popup.
void Popup::OpenPathMenu(POINT point)
{
    auto path = content_.location->path;
    auto window = window_;
    KillTimer(window, closeTimer);
    // A click elsewhere closes the menu only while its window has the
    // foreground.
    auto foreground = GetForegroundWindow();
    SetForegroundWindow(window);
    pathMenu_ = CreatePopupMenu();
    AppendMenuW(pathMenu_, MF_STRING, 1, strings_.Text("notification", "copy_path").c_str());
    auto selected = TrackPopupMenuEx(pathMenu_, TPM_RETURNCMD | TPM_NONOTIFY, point.x, point.y, window, nullptr);
    DestroyMenu(pathMenu_);
    pathMenu_ = nullptr;
    // Without it, Windows closes the next menu as soon as it opens.
    PostMessageW(window, WM_NULL, 0, 0);
    if (window_ != window)
    {
        // The open menu held back the timer of a popup that opened meanwhile.
        if (window_)
        {
            ScheduleClose();
        }
        return;
    }
    if (selected == 1)
    {
        CopyPath(path);
    }
    // A toast takes no focus, so the person can paste where they were typing.
    if (!Interactive() && foreground && GetForegroundWindow() == window)
    {
        SetForegroundWindow(foreground);
    }
    ScheduleClose();
}

void Popup::CopyPath(std::filesystem::path const& path)
{
    auto const& text = path.native();
    auto bytes = (text.size() + 1) * sizeof(wchar_t);
    auto memory = GlobalAlloc(GMEM_MOVEABLE, bytes);
    if (!memory)
    {
        return;
    }
    auto target = GlobalLock(memory);
    if (!target)
    {
        GlobalFree(memory);
        return;
    }
    memcpy(target, text.c_str(), bytes);
    GlobalUnlock(memory);
    if (OpenClipboard(window_))
    {
        // The clipboard owns the memory once it accepts it.
        if (EmptyClipboard() && SetClipboardData(CF_UNICODETEXT, memory))
        {
            memory = nullptr;
        }
        CloseClipboard();
    }
    if (memory)
    {
        GlobalFree(memory);
    }
}

LRESULT CALLBACK Popup::Procedure(HWND window, UINT message, WPARAM first, LPARAM second)
{
    auto owner = reinterpret_cast<Popup*>(GetWindowLongPtrW(window, GWLP_USERDATA));
    if (message == WM_NCCREATE)
    {
        owner = static_cast<Popup*>(reinterpret_cast<CREATESTRUCTW*>(second)->lpCreateParams);
        owner->window_ = window;
        SetWindowLongPtrW(window, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(owner));
    }
    return owner ? owner->Handle(window, message, first, second) :
        DefWindowProcW(window, message, first, second);
}

LRESULT Popup::Handle(HWND window, UINT message, WPARAM first, LPARAM second)
{
    switch (message)
    {
    case WM_GETOBJECT:
        if (static_cast<LONG>(second) == OBJID_CLIENT)
        {
            return accessibility_.Serve(window, first);
        }
        break;
    case WM_SETFOCUS:
        Focus(focused_);
        return 0;
    case WM_KILLFOCUS:
        pressed_.reset();
        InvalidateRect(window, nullptr, FALSE);
        return 0;
    case WM_KEYDOWN:
    case WM_KEYUP:
        // Only a prompt or an interactive toast has the focus.
        if (Interactive() && HandleKey(message, first, second))
        {
            return 0;
        }
        break;
    case WM_SYSKEYDOWN:
        // Alt+F4 held since before the popup had the focus would close it
        // unread.
        if (Interactive() && (second & keyHeld))
        {
            return 0;
        }
        break;
    case WM_CONTEXTMENU:
        if (GET_X_LPARAM(second) == -1 && GET_Y_LPARAM(second) == -1 && !content_.menu.empty())
        {
            OpenMenu(true);
            return 0;
        }
        if (content_.location)
        {
            POINT point{GET_X_LPARAM(second), GET_Y_LPARAM(second)};
            // The context menu key gives no point.
            if (point.x == -1 && point.y == -1)
            {
                point = {detail_.left, detail_.bottom};
                ClientToScreen(window, &point);
            }
            OpenPathMenu(point);
            return 0;
        }
        break;
    case WM_CLOSE:
        CloseForPerson();
        return 0;
    case WM_COMMAND:
    {
        // An accessible default action, posted with the part's child ID.
        auto targets = Targets();
        if (first < targets.size())
        {
            Run(targets[first]);
        }
        return 0;
    }
    case WM_TIMER:
        if (first == closeTimer)
        {
            KillTimer(window, closeTimer);
            if (content_.stay != ToastStay::Timed)
            {
                return 0;
            }
            if (Slides())
            {
                StartSlide(true);
            }
            else
            {
                Close();
            }
        }
        else if (first == slideTimer && sliding_)
        {
            Slide();
        }
        return 0;
    case WM_MOUSEACTIVATE:
        return Interactive() ? MA_ACTIVATE : MA_NOACTIVATE;
    case WM_MOUSEMOVE:
        // The popup stays while the pointer is over it, so it can be read.
        if (!tracking_)
        {
            TRACKMOUSEEVENT track{sizeof(track), TME_LEAVE, window, 0};
            tracking_ = TrackMouseEvent(&track) != FALSE;
            KillTimer(window, closeTimer);
        }
        if (sliding_ && sliding_->leaving)
        {
            StopSlide();
            SetWindowPos(window, nullptr, place_.x, place_.y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        }
        Hover(PartAt({GET_X_LPARAM(second), GET_Y_LPARAM(second)}));
        return 0;
    case WM_MOUSELEAVE:
        tracking_ = false;
        // A toast that takes no focus never has the foreground, so Windows
        // sends it no mouse input outside it, and the release of a press
        // dragged off it never arrives.
        if (!Interactive())
        {
            pressed_.reset();
        }
        Hover(std::nullopt);
        ScheduleClose();
        return 0;
    case WM_LBUTTONDOWN:
    {
        auto target = PartAt({GET_X_LPARAM(second), GET_Y_LPARAM(second)});
        // A disabled button takes no press.
        if (target && target->part == PopupPart::Action && !content_.actions[target->index].enabled)
        {
            target.reset();
        }
        // A press on a popup that takes the focus also closes the menu, so by
        // the release More would find it closed and open it again.
        if (target && target->part == PopupPart::More && menu_.IsOpen())
        {
            menu_.Close();
            target.reset();
        }
        // Captured first, because taking the capture from this window would
        // clear the new press.
        if (target)
        {
            SetCapture(window);
        }
        pressed_ = target;
        InvalidateRect(window, nullptr, FALSE);
        return 0;
    }
    case WM_LBUTTONUP:
    {
        // A copy, because releasing the capture clears the press.
        auto pressed = pressed_;
        pressed_.reset();
        ReleaseCapture();
        InvalidateRect(window, nullptr, FALSE);
        // Only a release on the pressed part acts, so a press dragged onto a
        // button, or off one, does nothing.
        if (pressed && pressed == PartAt({GET_X_LPARAM(second), GET_Y_LPARAM(second)}))
        {
            Run(*pressed);
        }
        return 0;
    }
    case WM_CAPTURECHANGED:
    {
        pressed_.reset();
        // Tracking starts again, so a pointer released outside the popup still
        // reports its leave, at once, and a toast schedules its close.
        TRACKMOUSEEVENT track{sizeof(track), TME_LEAVE, window, 0};
        tracking_ = TrackMouseEvent(&track) != FALSE;
        InvalidateRect(window, nullptr, FALSE);
        return 0;
    }
    case WM_CANCELMODE:
        pressed_.reset();
        break;
    case WM_PAINT:
        Paint(window);
        return 0;
    case WM_DPICHANGED:
        Layout();
        return 0;
    // A new message font or work area changes the popup's size and place;
    // Acrylic then applies the theme.
    case WM_SETTINGCHANGE:
        Layout();
        break;
    case WM_NCDESTROY:
        accessibility_.Disconnect();
        if (pathMenu_)
        {
            EndMenu();
        }
        // The tooltip is owned by the popup, so Windows has destroyed it.
        window_ = nullptr;
        tooltip_ = nullptr;
        tracking_ = false;
        hover_.reset();
        pressed_.reset();
        focused_.reset();
        asking_ = false;
        sliding_.reset();
        break;
    }
    if (auto result = acrylic_.Handle(window, message, theme_))
    {
        return *result;
    }
    return DefWindowProcW(window, message, first, second);
}

bool Popup::HandleKey(UINT message, WPARAM key, LPARAM flags)
{
    if (message == WM_KEYUP)
    {
        if (key == VK_F10 && !content_.menu.empty())
            return true;
        // Space acts on its release, as on Windows' buttons.
        if (key != VK_SPACE || !focused_ || pressed_ != Target{PopupPart::Action, *focused_})
        {
            return false;
        }
        pressed_.reset();
        InvalidateRect(window_, nullptr, FALSE);
        Invoke(*focused_);
        return true;
    }
    // A repeat, or a key held since before the popup had the focus, could
    // answer it unread.
    if (flags & keyHeld)
    {
        return true;
    }
    switch (key)
    {
    case VK_F10:
        if (GetKeyState(VK_SHIFT) < 0 || content_.menu.empty())
            return false;
        OpenMenu(true);
        return true;
    case VK_ESCAPE:
        CloseForPerson();
        return true;
    case VK_TAB:
    {
        pressed_.reset();
        auto count = content_.actions.size();
        auto back = GetKeyState(VK_SHIFT) < 0;
        // Without a focused button, Tab starts at the first and Shift+Tab at
        // the last.
        auto index = focused_.value_or(back ? 0 : count - 1);
        for (std::size_t step = 0; step < count; ++step)
        {
            index = (index + (back ? count - 1 : 1)) % count;
            if (Focus(index))
            {
                break;
            }
        }
        return true;
    }
    case VK_RETURN:
        Invoke(focused_.value_or(Answer()));
        return true;
    case VK_SPACE:
        if (focused_)
        {
            pressed_ = Target{PopupPart::Action, *focused_};
            InvalidateRect(window_, nullptr, FALSE);
        }
        return true;
    case 'C':
        if (GetKeyState(VK_CONTROL) < 0 && content_.location)
        {
            CopyPath(content_.location->path);
            return true;
        }
        return false;
    }
    return false;
}

void Popup::OpenMenu(bool keyboard)
{
    menu_.Open(content_.menuTitle, content_.menu, {window_, more_, Taskbar().rcWork}, keyboard);
    if (menu_.IsOpen())
    {
        KillTimer(window_, closeTimer);
        InvalidateRect(window_, nullptr, FALSE);
    }
}

void Popup::OnMenuClosed()
{
    if (window_)
    {
        ScheduleClose();
        InvalidateRect(window_, nullptr, FALSE);
    }
}

void Popup::OnMenuDismissed()
{
    if (Interactive())
    {
        SetForegroundWindow(window_);
        SetFocus(window_);
    }
}
}
