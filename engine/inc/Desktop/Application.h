#pragma once
#include "Owned.h"
#include "Pipe.h"
#include "Registration.h"
#include "Store.h"
#include "Strings.h"
#include "Desktop/Instance.h"
#include "Desktop/Toasts.h"
#include "Desktop/PowerRequest.h"
#include "Desktop/Tray.h"
#include "Desktop/Window.h"
#include <optional>
#include <thread>

namespace tt::desktop
{
class Application
{
    // Ends the window and this process 10 seconds after Exit starts, whatever
    // they still do, also when a thread waits on a drive that stopped
    // responding; cancelling Exit stops it. After the final save it ends the
    // teardown sooner. The first member, so it is released last, and it still
    // ends a teardown that runs out of time.
    std::jthread watchdog_;

public:
    Application(std::filesystem::path directory, std::wstring sid, bool headless);
    ~Application() = default;
    int Run(bool background, std::vector<std::string> sources = {});
#ifdef _DEBUG
    // Shows the popup of an Added toast for a sample torrent once the engine
    // has loaded, whatever the toast switches say.
    void ShowSampleToast();
#endif
private:
    static LRESULT CALLBACK Procedure(HWND window, UINT message, WPARAM first, LPARAM second);
    LRESULT Handle(UINT message, WPARAM first, LPARAM second);
    // Retries every torrent that waits for the person's Retry.
    void RetryAll();
    // Saves that the person closed the notice of these missing files.
    void PostponeMissing(std::vector<Toast::Question> questions);
    void OnTimer();
    void Dispatch(std::shared_ptr<Pipe::Connection> client, Json request, Reply reply);
    void Receive(std::shared_ptr<Pipe::Connection> const& client, Json const& request, Reply const& reply);
    // Asks the person first when transfers are active. Choosing Exit again
    // while the question is open brings it to the front.
    void Exit();
    // The answer to the question, from the window or from the engine's prompt.
    void Answer(ExitAnswer answer);
    // Asks in the engine's own prompt.
    void ConfirmExit();
    void BeginExit();
    void StartWatchdog();
    // Ends both processes at `deadline`, this one with `code`. Before the
    // Exit limit, the window still gets the time until shortly before it.
    void Watch(std::chrono::steady_clock::time_point deadline, UINT code);
    // Exit's last wait, which closes the pipe: the window's process ends by
    // itself, or is ended shortly before the Exit limit.
    void EndWindow();
    void Shutdown();
    bool IsExiting() const;
    void CancelExit();
    void EndSession();
    void Tick();
    void Refresh();
    void Pause();
    Json Activate(std::vector<std::string> sources);
    void AddSources();
    void FinishSource(Outcome const& outcome, Added const& added);
    void CheckPrograms();
    bool headless_;
    ExitPhase exit_ = ExitPhase::Idle;
    // When the watchdog ends an Exit that has not ended.
    std::chrono::steady_clock::time_point exitDeadline_;
    bool ticking_ = false;
    bool adding_ = false;
    // A plain start opens the window once startup has read whether the person
    // chose to start in the tray.
    bool pendingStart_ = false;
    bool endSaved_ = false;
    bool programsChecked_ = false;
    bool unfinishedNotified_ = false;
#ifdef _DEBUG
    bool showsSample_ = false;
#endif
    unsigned sequence_ = 0;
    Activity activity_;
    Strings strings_;
    PowerRequest power_;
    Registration registration_;
    std::deque<Activation> incoming_;
    std::mutex mutex_;
    std::deque<std::function<void()>> requests_;
    // Members are released in reverse order, so the last one goes first: the
    // power notification, which owner_ receives, then the pipe, whose dispatch
    // uses mutex_ and requests_, then the product window, the engine, the
    // toasts, the tray and the windows that they use.
    OwnedHandle ownership_;
    OwnedWindow owner_;
    // Runs every use of registration_, because its handler lookups can wait
    // for a drive, and the owner thread keeps answering requests meanwhile.
    // Its completions run on the owner thread.
    Store registrations_;
    OwnedWindow broadcast_;
    OwnedIcon errorIcon_;
    std::unique_ptr<Tray> tray_;
    std::unique_ptr<Toasts> toasts_;
    std::unique_ptr<Engine> engine_;
    std::unique_ptr<Window> window_;
    std::unique_ptr<Pipe> pipe_;
    OwnedNotification powerNotification_;
};
}
