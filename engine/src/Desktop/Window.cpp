#include "Desktop/Window.h"
#include "Resources.h"
#include <algorithm>
#include <dwmapi.h>
#include <shellapi.h>
#include <shobjidl.h>
#include <propkey.h>
#include <propvarutil.h>

namespace tt::desktop
{
namespace
{
// How long the window may take to open before reporting a failure, in
// milliseconds, as GetTickCount64 counts.
constexpr ULONGLONG windowTimeout = 30'000;
// How long the window may take to respond to Exit before Exit goes on without
// it, in milliseconds. It leaves the final save time within Exit's limit.
constexpr ULONGLONG exitTimeout = 5'000;

// WinUI 3 gives its top-level windows this class.
constexpr wchar_t winUiWindowClass[] = L"WinUIDesktopWin32WindowClass";

// The window from the same build, which is always beside the engine.
std::filesystem::path WindowExecutable()
{
    return std::filesystem::path(Executable()).parent_path() / TT_WINDOW_FILE;
}

HWND FindWinUiWindow(DWORD processId)
{
    struct Target
    {
        DWORD processId;
        HWND window = nullptr;
    } target{processId};
    EnumWindows([](HWND window, LPARAM parameter) -> BOOL
    {
        auto& target = *reinterpret_cast<Target*>(parameter);
        DWORD processId = 0;
        GetWindowThreadProcessId(window, &processId);
        if (processId != target.processId)
        {
            return TRUE;
        }
        wchar_t name[128]{};
        GetClassNameW(window, name, static_cast<int>(std::size(name)));
        if (wcscmp(name, winUiWindowClass) != 0)
        {
            return TRUE;
        }
        target.window = window;
        return FALSE;
    }, reinterpret_cast<LPARAM>(&target));
    return target.window;
}

// Lets the window's process take the foreground. A connection whose process
// the pipe could not identify has 0.
void AllowForeground(DWORD processId)
{
    if (processId)
    {
        AllowSetForegroundWindow(processId);
    }
}

// The window stays cloaked until it is ready or has a connection failure to show.
bool IsShown(HWND window)
{
    DWORD cloaked = 0;
    return window && IsWindowVisible(window) &&
        SUCCEEDED(DwmGetWindowAttribute(window, DWMWA_CLOAKED, &cloaked, sizeof(cloaked))) && !cloaked;
}

// Makes the taskbar relaunch the engine, under the product's name and icon,
// when the person pins the window of `processId`.
void SetRelaunch(DWORD processId)
{
    auto window = FindWinUiWindow(processId);
    if (!window)
    {
        return;
    }
    auto executable = Executable();
    Apartment apartment;
    IPropertyStore* properties = nullptr;
    auto outcome = SHGetPropertyStoreForWindow(window, IID_PPV_ARGS(&properties));
    if (SUCCEEDED(outcome))
    {
        auto set = [properties, &outcome](PROPERTYKEY const& key, std::wstring const& value)
        {
            if (FAILED(outcome))
            {
                return;
            }
            PROPVARIANT property{};
            outcome = InitPropVariantFromString(value.c_str(), &property);
            if (SUCCEEDED(outcome))
            {
                outcome = properties->SetValue(key, property);
            }
            PropVariantClear(&property);
        };
        set(PKEY_AppUserModel_RelaunchCommand, L"\"" + executable + L"\"");
        set(PKEY_AppUserModel_RelaunchDisplayNameResource,
            L"@" + executable + L",-" + std::to_wstring(IDS_PRODUCT_NAME));
        set(PKEY_AppUserModel_RelaunchIconResource, executable + L",-" + std::to_wstring(IDI_TINYTORRENT));
        set(PKEY_AppUserModel_ID, appId);
        if (SUCCEEDED(outcome))
        {
            outcome = properties->Commit();
        }
        properties->Release();
    }
    if (FAILED(outcome))
    {
        OutputDebugStringW(L"TinyTorrent could not set taskbar relaunch properties.\n");
    }
}
}

bool ValidSources(std::vector<std::string> const& sources)
{
    return !sources.empty() && sources.size() <= sourceLimit &&
        std::all_of(sources.begin(), sources.end(), Engine::IsSource);
}

Window::Window(Strings const& strings, Engine& engine, Toasts& toasts, bool headless, Commands commands)
    : strings_(strings), engine_(engine), toasts_(toasts), headless_(headless), commands_(std::move(commands)),
      splash_(strings)
{
}

bool Window::Open()
{
    if (IsClosing() || engine_.IsShuttingDown())
    {
        return false;
    }
    if (wait_ && wait_->kind == WindowWait::Confirmation)
    {
        return Confirm();
    }
    reopen_ = true;
    if (client_)
    {
        AllowForeground(client_->processId);
        client_->Send(Json{{"type", "activate"}});
        Await(WindowWait::Activation);
        return true;
    }
    if (IsRunning())
    {
        // It will not send `ready`, so waiting would only end in a false report.
        if (auto window = Shown())
        {
            reopen_ = false;
            if (IsIconic(window))
            {
                ShowWindow(window, SW_RESTORE);
            }
            SetForegroundWindow(window);
            return true;
        }
        if (!wait_)
        {
            AwaitReady();
        }
        return true;
    }
    process_.reset();
    reopen_ = false;
    // Starting the window process takes time, so the splash appears first.
    AwaitReady();
    auto executable = WindowExecutable();
    std::wstring arguments = L"\"" + executable.wstring() + L"\" --engine";
    STARTUPINFOW startup{sizeof(startup)};
    PROCESS_INFORMATION process{};
    // Only a warm launch times the window alone; a cold one also waits for the
    // engine to load.
    launchedAt_ = launch_ == Launch::Warm ? std::optional(GetTickCount64()) : std::nullopt;
    if (!CreateProcessW(executable.c_str(), arguments.data(), nullptr, nullptr, FALSE, 0, nullptr,
        executable.parent_path().c_str(), &startup, &process))
    {
        auto error = GetLastError();
        wait_.reset();
        target_.reset();
        splash_.Close();
        auto key = "launch";
        switch (error)
        {
        case ERROR_FILE_NOT_FOUND:
        case ERROR_PATH_NOT_FOUND:
            key = "window_missing";
            break;
        case ERROR_ACCESS_DENIED:
            key = "window_denied";
            break;
        case ERROR_BAD_EXE_FORMAT:
        case ERROR_EXE_MACHINE_TYPE_MISMATCH:
            key = "window_invalid";
            break;
        case ERROR_MOD_NOT_FOUND:
        case ERROR_DLL_NOT_FOUND:
            key = "window_dependency";
            break;
        }
        auto name = executable.filename().wstring();
        bool named = error == ERROR_BAD_EXE_FORMAT || error == ERROR_EXE_MACHINE_TYPE_MISMATCH;
        auto detail = strings_.Format("notification", "windows_error", {std::to_wstring(error)});
        if (auto reason = Reason(error, named ? name.c_str() : nullptr))
        {
            detail += L" \u00B7 " + *reason;
        }
        ShowStartError({.code = key, .detail = executable.wstring() + L"\n" + detail, .interactive = true});
        return true;
    }
    CloseHandle(process.hThread);
    process_.reset(process.hProcess);
    starting_ = true;
    AllowForeground(process.dwProcessId);
    return true;
}

void Window::OpenSettings(std::string card)
{
    OpenTarget({WindowTarget::Settings, std::move(card)});
}

void Window::OpenTorrent(std::string torrentId)
{
    OpenTarget({WindowTarget::Torrent, std::move(torrentId)});
}

void Window::RecoverMove(MoveRecovery recovery)
{
    OpenTarget({WindowTarget::Recovery, {}, std::move(recovery)});
}

void Window::OpenTarget(Target target)
{
    // Set first, so a launch failure inside Open can clear it.
    target_ = std::move(target);
    if (!Open())
    {
        target_.reset();
    }
    ShowTarget();
}

void Window::Reopen()
{
    if (reopen_ && !wait_ && !client_ && !IsRunning())
    {
        reopen_ = false;
        Open();
    }
}

// The open window asks in its own style.
bool Window::Confirm()
{
    if (!client_)
    {
        return false;
    }
    AllowForeground(client_->processId);
    auto asking = wait_ && wait_->kind == WindowWait::Confirmation;
    client_->Send(Json{{"type", asking ? "activate" : "confirm_exit"}});
    // Asking again does not give a silent window more time.
    if (!asking || !wait_->deadline)
    {
        Await(WindowWait::Confirmation);
    }
    return true;
}

bool Window::Close()
{
    // Closing the splash delivers a `ready` reply that it holds, whose
    // continuation sends `close` only once the wait below has begun, so a
    // window that is still starting gets one `close` as soon as it connects.
    splash_.Close();
    if (!client_ && !IsRunning())
    {
        wait_.reset();
        return false;
    }
    // A window that has not appeared holds nothing the person entered, and
    // it can take many seconds to start, so Exit does not wait for it.
    if (starting_ && !Shown())
    {
        TerminateProcess(process_.get(), 0);
        wait_.reset();
        return false;
    }
    Await(WindowWait::Closing);
    if (client_)
    {
        // The window may need to come forward to ask about an unfinished edit.
        AllowForeground(client_->processId);
        client_->Send(Json{{"type", "close"}});
    }
    return true;
}

OwnedHandle Window::Process() const
{
    HANDLE copy = nullptr;
    if (process_)
    {
        DuplicateHandle(GetCurrentProcess(), process_.get(), GetCurrentProcess(), &copy, 0, FALSE,
            DUPLICATE_SAME_ACCESS);
    }
    return OwnedHandle(copy);
}

void Window::End()
{
    wait_ = Wait{WindowWait::Closing, std::nullopt};
    splash_.Close();
}

void Window::Offer(Activation activation)
{
    offered_.push_back(std::move(activation));
    if (client_)
    {
        client_->Send(Json{{"type", "activations"}});
    }
    if (!client_ || engine_.RaisesAdd())
    {
        Open();
    }
}

std::size_t Window::Offered() const
{
    std::size_t count = 0;
    for (auto const& activation : offered_)
    {
        count += activation.sources.size();
    }
    return count;
}

bool Window::Notify(Toast const& toast)
{
    if (!client_)
    {
        return false;
    }
    auto toasts = Switch(toast.kind);
    auto word = toasts ? Engine::SwitchWord(*toasts) : std::nullopt;
    Json condition = nullptr;
    Json recovery = nullptr;
    if (toast.recovery)
        recovery = {{"torrent_ids", toast.recovery->torrentIds}, {"destination", toast.recovery->destination}};
    if (toast.condition)
    {
        auto change = toast.condition->change == ProblemChange::Raised ? "raised" :
            toast.condition->change == ProblemChange::Updated ? "updated" : "resolved";
        condition = {{"key", toast.condition->key}, {"change", change}};
    }
    auto questions = Json::array();
    for (auto const& question : toast.questions)
    {
        questions.push_back({{"torrent_id", question.torrentId}, {"question", question.number},
            {"files", question.files}, {"size", question.size}});
    }
    client_->Send(Json{{"type", "toast"}, {"kind", ToString(toast.kind)},
        {"torrent_id", toast.torrentId}, {"name", toast.name}, {"detail", toast.detail}, {"code", toast.code},
        {"folder", toast.folder}, {"count", toast.count}, {"condition", std::move(condition)}, {"recovery", std::move(recovery)},
        {"questions", std::move(questions)},
        {"switch", word ? Json(std::string(*word)) : Json(nullptr)}});
    return true;
}

// The window has drawn its first state and waits to appear.
void Window::OnReady(std::shared_ptr<Pipe::Connection> const& client, Reply const& reply)
{
    if (client_)
    {
        reply(Failure(ErrorCode::WindowConnected));
        return;
    }
    client_ = client;
    starting_ = false;
    if (auto processId = client->processId)
    {
        // The window of a headless engine is a test's own process, which Exit
        // must not end.
        auto actual = OpenProcess(SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION |
            (headless_ ? 0 : PROCESS_TERMINATE), FALSE, processId);
        if (actual)
        {
            process_.reset(actual);
        }
        SetRelaunch(processId);
    }
    if (!IsClosing())
    {
        wait_.reset();
    }
    reopen_ = false;
    if (launchedAt_)
    {
        splash_.Record(GetTickCount64() - *launchedAt_);
        launchedAt_.reset();
    }
    // The reply lets the drawn window appear, and its activate reply closes
    // the splash.
    splash_.Finish([this, client, reply]
    {
        AllowForeground(client->processId);
        reply(Success());
        if (client_ != client)
        {
            return;
        }
        if (!offered_.empty())
        {
            client_->Send(Json{{"type", "activations"}});
        }
        // The window shows lasting conditions in its message bar, so it
        // needs those that began before it connected.
        for (auto const& condition : engine_.Conditions())
            Notify(condition);
        ShowTarget();
        if (IsClosing())
        {
            client_->Send(Json{{"type", "close"}});
        }
    });
}

void Window::OnClosed(Reply const& reply)
{
    reply(Success());
    auto closing = IsClosing();
    Forget();
    if (!closing && !reopen_)
    {
        toasts_.Queue({.kind = ToastKind::Background});
    }
}

// The window answers `activate`: whether it could show itself.
void Window::OnActivateReply(std::shared_ptr<Pipe::Connection> const& client, bool available, Reply const& reply)
{
    if (client_ != client)
    {
        reply(Failure(ErrorCode::InvalidRequest));
        return;
    }
    if (IsClosing() || engine_.IsShuttingDown())
    {
        reply(Success());
        return;
    }
    reopen_ = !available;
    if (available)
    {
        // A window that answers can also show its Exit prompt, so that wait
        // is the person's.
        if (wait_ && wait_->kind == WindowWait::Activation)
        {
            wait_.reset();
        }
        else if (wait_)
        {
            wait_->deadline.reset();
        }
        splash_.Close();
    }
    reply(Success());
}

void Window::OnCloseReply(std::shared_ptr<Pipe::Connection> const& client, CloseState state, Reply const& reply)
{
    auto confirming = wait_ && wait_->kind == WindowWait::Confirmation;
    // Refusing `waiting` tells a window that responded too late that the
    // engine asks the person itself.
    if (client_ != client || !(IsClosing() || (confirming && state == CloseState::Waiting)))
    {
        reply(Failure(ErrorCode::InvalidRequest));
        return;
    }
    reply(Success());
    // A window that answers has not stopped responding, and after `closing`
    // it may still save its last file.
    wait_->deadline.reset();
    if (state == CloseState::Waiting)
    {
        splash_.Close();
        return;
    }
    if (state == CloseState::Closing)
    {
        // The window sends the engine nothing after this reply, so the final
        // save need not wait for its process to end.
        commands_.shutdown();
        return;
    }
    // The final save has started, so Exit can no longer be cancelled.
    if (engine_.IsShuttingDown())
    {
        return;
    }
    wait_.reset();
    splash_.Close();
    commands_.cancelExit();
}

void Window::OnExitReply(std::shared_ptr<Pipe::Connection> const& client, ExitAnswer answer, Reply const& reply)
{
    if (client_ != client)
    {
        reply(Failure(ErrorCode::InvalidRequest));
        return;
    }
    reply(Success());
    // An answer that comes too late changes nothing: the engine asks the
    // person itself, or Exit already goes on.
    if (!wait_ || wait_->kind != WindowWait::Confirmation)
    {
        return;
    }
    wait_.reset();
    commands_.answer(answer);
}

void Window::OnPendingActivations(std::shared_ptr<Pipe::Connection> const& client, Reply const& reply)
{
    if (client_ != client)
    {
        reply(Failure(ErrorCode::InvalidRequest));
        return;
    }
    auto activations = Json::array();
    for (auto const& activation : offered_)
    {
        activations.push_back({{"activation_id", activation.activationId}, {"sources", activation.sources}});
    }
    reply(Success({{"activations", std::move(activations)}}));
}

// The window has taken these activations, so they stop waiting.
void Window::OnActivationsReceived(std::shared_ptr<Pipe::Connection> const& client,
    std::vector<std::string> const& ids, Reply const& reply)
{
    if (client_ != client || ids.size() > sourceLimit)
    {
        reply(Failure(ErrorCode::InvalidRequest));
        return;
    }
    std::erase_if(offered_, [&ids](Activation const& activation)
    {
        return std::find(ids.begin(), ids.end(), activation.activationId) != ids.end();
    });
    reply(Success());
}

void Window::Disconnect(std::shared_ptr<Pipe::Connection> const& client)
{
    if (client_ != client)
    {
        return;
    }
    // A window closing for Exit may still save its own state.
    if (IsClosing() && IsRunning())
    {
        client_.reset();
        return;
    }
    Forget();
}

void Window::OnTimer()
{
    if (!wait_)
    {
        return;
    }
    if (process_ && WaitForSingleObject(process_.get(), 0) == WAIT_OBJECT_0 && !client_)
    {
        if (IsClosing())
        {
            wait_.reset();
            commands_.shutdown();
            return;
        }
        DWORD code = 0;
        GetExitCodeProcess(process_.get(), &code);
        if (code != 0)
        {
            wait_.reset();
            reopen_ = false;
            target_.reset();
            splash_.Close();
            ShowStartError({.code = "startup", .detail = std::to_wstring(code)});
            return;
        }
        if (reopen_)
        {
            wait_.reset();
            return;
        }
    }
    // A launched window that appears without `ready` shows its own failure,
    // so the splash closes and the engine reports nothing.
    if (wait_->kind == WindowWait::Ready && Shown())
    {
        wait_.reset();
        reopen_ = false;
        launchedAt_.reset();
        splash_.Close();
        return;
    }
    if (!wait_->deadline || GetTickCount64() <= *wait_->deadline)
    {
        return;
    }
    if (IsClosing())
    {
        // A frozen window cannot hide itself. One that is hidden without a
        // connection was closed before Exit and may still save its state. The
        // window of a headless engine is a test's own process, which this
        // handle has no right to end.
        if (client_ || Shown())
            TerminateProcess(process_.get(), 2);
        wait_->deadline.reset();
        commands_.shutdown();
        return;
    }
    auto kind = wait_->kind;
    wait_.reset();
    reopen_ = false;
    target_.reset();
    if (kind == WindowWait::Confirmation)
    {
        commands_.answer(ExitAnswer::Unavailable);
        return;
    }
    splash_.Close();
    ShowStartError({.code = "startup"});
}

void Window::Refresh(Theme theme)
{
    splash_.SetTheme(theme);
    ShowSplash();
}

void Window::Translate()
{
    splash_.Translate();
}

bool Window::IsClosing() const
{
    return wait_ && wait_->kind == WindowWait::Closing;
}

bool Window::IsPresent() const
{
    return client_ || IsRunning();
}

bool Window::IsRunning() const
{
    return process_ && WaitForSingleObject(process_.get(), 0) == WAIT_TIMEOUT;
}

HWND Window::Shown() const
{
    if (client_ || !IsRunning())
    {
        return nullptr;
    }
    auto window = FindWinUiWindow(GetProcessId(process_.get()));
    return IsShown(window) ? window : nullptr;
}

// The window has gone: Exit that waited for it continues, and the engine asks
// the question that the window did not answer.
void Window::Forget()
{
    client_.reset();
    auto kind = wait_ ? std::optional(wait_->kind) : std::nullopt;
    wait_.reset();
    splash_.Close();
    if (kind == WindowWait::Confirmation)
    {
        // The person wants to exit, so no new window opens.
        reopen_ = false;
        commands_.answer(ExitAnswer::Unavailable);
    }
    else if (kind == WindowWait::Closing)
    {
        commands_.shutdown();
    }
}

void Window::Await(WindowWait kind)
{
    auto exits = kind == WindowWait::Confirmation || kind == WindowWait::Closing;
    wait_ = Wait{kind, GetTickCount64() + (exits ? exitTimeout : windowTimeout)};
}

void Window::AwaitReady()
{
    Await(WindowWait::Ready);
    launch_ = engine_.IsLoading() ? Launch::Cold : Launch::Warm;
    ShowSplash();
}

// The splash covers the wait for a window to appear when the saved choice
// allows it. Before startup has read the settings that choice is unknown, and
// Refresh asks again once they are read.
void Window::ShowSplash()
{
    if (!wait_ || wait_->kind != WindowWait::Ready || client_ || headless_ || !engine_.HasSettings() ||
        !engine_.ShowsSplash())
    {
        return;
    }
    splash_.Show(launch_);
}

void Window::ShowTarget()
{
    if (target_ && client_)
    {
        if (target_->kind == WindowTarget::Settings)
            client_->Send(Json{{"type", "settings"}, {"setting", target_->key}});
        else if (target_->kind == WindowTarget::Recovery)
            client_->Send(Json{{"type", "redownload"}, {"torrent_ids", target_->recovery->torrentIds},
                {"destination", target_->recovery->destination}});
        else
            client_->Send(Json{{"type", "torrent"}, {"torrent_id", target_->key}});
        target_.reset();
    }
}

// The window did not start: Retry opens it again, and Open folder shows the
// folder that holds the window program.
void Window::ShowStartError(Toasts::Failure failure)
{
    failure.actions.push_back(
        Toasts::Retry(strings_, strings_.Text("notification", "retry_tip"), [this] { Open(); }));
    failure.actions.push_back(Toasts::OpenFolder(strings_, WindowExecutable().parent_path(),
        strings_.Text("notification", "open_folder_tip")));
    toasts_.Report(std::move(failure));
}
}
