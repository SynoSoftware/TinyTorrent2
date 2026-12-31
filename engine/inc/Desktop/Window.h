#pragma once
#include "Owned.h"
#include "Pipe.h"
#include "Strings.h"
#include "Desktop/Toasts.h"
#include "Desktop/Splash.h"
#include <deque>
#include <optional>

namespace tt::desktop
{
// The most sources that wait to be added at one time.
inline constexpr std::size_t sourceLimit = 256;

// Whether a launch or an activation may hand over `sources`.
bool ValidSources(std::vector<std::string> const& sources);

// Sources that a later launch or the shell handed to this engine.
struct Activation
{
    std::string activationId;
    bool batch;
    std::vector<std::string> sources;
};

// The product window: its process, its connection to this engine, what the
// engine waits for from it, and the splash that covers its start.
class Window
{
public:
    // What the window's state decides for Exit, which the desktop host owns.
    struct Commands
    {
        // The window has settled its edits for Exit, or has gone or does not
        // respond while Exit closes it. It can run more than once.
        std::function<void()> shutdown;
        // The window cancelled Exit while Exit closed it.
        std::function<void()> cancelExit;
        // The answer to Confirm. It is Unavailable also when the window has
        // gone or does not respond.
        std::function<void(ExitAnswer answer)> answer;
    };

    // The caller keeps `strings`, `engine` and `toasts` alive.
    Window(Strings const& strings, Engine& engine, Toasts& toasts, bool headless, Commands commands);
    Window(Window const&) = delete;
    Window& operator=(Window const&) = delete;

    // Starts or raises the window; false while it closes for Exit or the
    // engine shuts down.
    bool Open();
    // Opens the window at `card`, a card on the General page of Settings,
    // which the window highlights.
    void OpenSettings(std::string card);
    void OpenTorrent(std::string torrentId);
    void RecoverMove(MoveRecovery recovery);
    // Opens the window the person asked for once its old process has ended.
    void Reopen();
    // Asks the connected window to confirm Exit; false without one. A window
    // that already asks comes to the front instead, and must respond again.
    bool Confirm();
    // Asks the window to end for Exit and waits for it; false when no window
    // runs. Ends one that has not appeared yet, and is false for it too.
    bool Close();
    // The caller's own handle to the window's process, through which Exit
    // waits for it and ends it; empty when no window was started.
    OwnedHandle Process() const;
    // Windows ends the session and the window with it, so nothing more is
    // waited for and a window that closes is not reported. Only a window
    // whose `ready` reply the splash still holds is sent `close`.
    void End();
    // Hands sources to the window's Add dialog, opening it when needed.
    void Offer(Activation activation);
    // How many sources wait for the window's Add dialog.
    std::size_t Offered() const;
    // Shows a toast in the connected window; false without one.
    bool Notify(Toast const& toast);
    // Whether a window is connected or starting.
    bool IsPresent() const;
    bool Owns(std::shared_ptr<Pipe::Connection> const& client) const { return client == client_; }
    void OnReady(std::shared_ptr<Pipe::Connection> const& client, Reply const& reply);
    void OnClosed(Reply const& reply);
    void OnActivateReply(std::shared_ptr<Pipe::Connection> const& client, bool available, Reply const& reply);
    void OnCloseReply(std::shared_ptr<Pipe::Connection> const& client, CloseState state, Reply const& reply);
    void OnExitReply(std::shared_ptr<Pipe::Connection> const& client, ExitAnswer answer, Reply const& reply);
    void OnPendingActivations(std::shared_ptr<Pipe::Connection> const& client, Reply const& reply);
    void OnActivationsReceived(std::shared_ptr<Pipe::Connection> const& client,
        std::vector<std::string> const& ids, Reply const& reply);
    void Disconnect(std::shared_ptr<Pipe::Connection> const& client);
    // Ends a wait whose window has gone, appeared on its own or timed out.
    void OnTimer();
    // Takes the splash theme, and shows the splash once the saved choice to
    // show it is known.
    void Refresh(Theme theme);
    void Translate();
private:
    struct Target
    {
        WindowTarget kind;
        std::string key;
        std::optional<MoveRecovery> recovery;
    };
    struct Wait
    {
        WindowWait kind;
        // When the engine goes on without a response, as GetTickCount64
        // counts; none while the window waits for the person, and once
        // Exit's watchdog alone ends the wait.
        std::optional<ULONGLONG> deadline;
    };
    bool IsClosing() const;
    bool IsRunning() const;
    // The launched window when it is on screen without a connection to this
    // engine, showing its own failure, such as an engine of another version.
    HWND Shown() const;
    void Forget();
    // Starts a wait for a window that must respond in time.
    void Await(WindowWait kind);
    // Starts waiting for the window's `ready`, with the splash that covers
    // the wait.
    void AwaitReady();
    void ShowSplash();
    void OpenTarget(Target target);
    void ShowTarget();
    void ShowStartError(Toasts::Failure failure);
    Strings const& strings_;
    Engine& engine_;
    Toasts& toasts_;
    bool headless_;
    Commands commands_;
    std::optional<Wait> wait_;
    // The person asked for the window while an old window process could not
    // show it, so a new one opens once that process has ended.
    bool reopen_ = false;
    // The destination to show once the window connects.
    std::optional<Target> target_;
    // Cold when the current wait for a window began while the engine loaded.
    Launch launch_ = Launch::Warm;
    // When the warm launch now waiting for `ready` started its window process.
    std::optional<ULONGLONG> launchedAt_;
    std::deque<Activation> offered_;
    std::shared_ptr<Pipe::Connection> client_;
    OwnedHandle process_;
    // The launched process has not sent `ready`.
    bool starting_ = false;
    Splash splash_;
};
}
