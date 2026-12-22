#pragma once

#include "Changes.h"
#include "Drives.h"
#include "Engine.h"
#include "Log.h"
#include "Payload.h"
#include "RecycleBin.h"
#include "SpeedHistory.h"
#include "Store.h"
#include "Torrent.h"
#include "Tree.h"
#include <libtorrent/add_torrent_params.hpp>
#include <libtorrent/alert_types.hpp>
#include <libtorrent/session.hpp>
#include <chrono>
#include <atomic>
#include <deque>
#include <filesystem>
#include <functional>
#include <list>
#include <map>
#include <memory>
#include <mutex>
#include <optional>
#include <set>
#include <span>
#include <stop_token>
#include <string>
#include <variant>
#include <vector>

namespace tt
{
struct ConnectionMeasurement
{
    std::chrono::seconds duration{5};
    std::atomic<std::chrono::steady_clock::time_point> started{};
    std::atomic<std::chrono::steady_clock::time_point> finished{};
    std::atomic<std::uint64_t> bytes{0};
    std::atomic<double> rate{0};
};

struct NetworkAdapter
{
    unsigned ipv4Index = 0;
    unsigned ipv6Index = 0;
    std::vector<std::string> addresses;
};

// The engine's state and behavior. Engine.cpp holds the public API, and each
// source file in src/Engine holds one responsibility.
class Engine::State
{
public:
    static constexpr std::size_t torrentLimit = 10'000;
    // The bdecode tokens a .torrent file or magnet metadata may hold:
    // libtorrent's default for a .torrent, which a preview reads with. What a
    // resume file adds per file (a priority, a renamed path, and for v2 its
    // `trees` entry) never costs more tokens than the file's own entry in the
    // info dictionary, so twice this reads the resume file of every torrent
    // the preview accepts, and the next start never re-adds it from its
    // hashes for its size.
    static constexpr int metadataTokens = 3'000'000;
    // A resume file holds the info dictionary and, while the unfinished-file
    // suffix is on, a full path per unfinished file, which repeats the
    // torrent's folder name: 250,000 files with 400-character paths take
    // about 120 MB.
    static constexpr std::size_t resumeLimit = 256 << 20;
    // How long a failed save waits before it runs again.
    static constexpr auto checkpointRetry = std::chrono::seconds(30);

    struct Preview
    {
        std::string previewId;
        std::string connectionId;
        lt::add_torrent_params params;
        // The .torrent file the preview read; empty for a magnet.
        std::string torrentFile;
        lt::torrent_handle handle;
        std::string error;
        bool cancelled = false;
        // The person's choice for each file, which `add` downloads with:
        // the default priorities once the metadata arrives, then each edit.
        std::vector<lt::download_priority_t> priorities;

        lt::info_hash_t InfoHashes() const
        {
            return params.ti ? params.ti->info_hashes() : params.info_hashes;
        }
    };

    struct Addition
    {
        // The watch folder's file that an addition reads, with the stamp the
        // engine records once it is added, so later scans skip it.
        struct Watch
        {
            std::string source;
            std::string stamp;
        };

        struct Choices
        {
            std::string destination;
            Intent intent = Intent::Resumed;
            bool sequential = false;
            bool firstLast = false;
            bool queueTop = false;
            std::optional<Watch> watch;
        };

        std::string torrentId;
        lt::add_torrent_params params;
        Facts facts;
        bool queueTop = false;
        std::optional<Watch> watch;
        std::function<void(Outcome, Added)> completion;
        lt::torrent_handle handle;
        AdditionPhase phase = AdditionPhase::Adding;
        std::set<lt::file_index_t> renaming;
        // Whether the addition chose its file names. One that did not, such
        // as a magnet without metadata, leaves them to ContinueNames.
        bool named = false;
    };

    // The person's settings, saved in the document. A setting that the
    // document lacks or holds incorrectly keeps its default.
    struct Settings
    {
        struct Limits
        {
            int download = 0;
            int upload = 0;

            bool operator==(Limits const&) const = default;
        };

        struct Period
        {
            std::vector<int> days;
            int start = 0;
            int end = 0;
            ScheduleMode mode = ScheduleMode::Alternative;

            bool operator==(Period const&) const = default;
            bool Contains(int day, int minute) const;
            Json ToJson() const;
            static std::optional<Period> Read(Json const& value);
        };

        struct Proxy
        {
            ProxyType type = ProxyType::None;
            std::string host;
            int port = 0;
            std::string username;
            std::string password;

            bool operator==(Proxy const&) const = default;
            // A proxy works only with its address, so a chosen type needs
            // its host and port.
            bool IsComplete() const { return type == ProxyType::None || (!host.empty() && port != 0); }
        };

        std::string destination;
        std::string lastFolder;
        bool startsDownload = true;
        bool queueTop = false;
        bool usesLastFolder = false;
        bool startsPaused = false;
        bool raisesAdd = true;
        Layout layout = Layout::Keep;
        DuplicatePolicy duplicates = DuplicatePolicy::Keep;
        bool excludes = false;
        std::string patterns = "*.tmp\nThumbs.db";
        int inactiveMinutes = 0;
        SeedRule seedRule = SeedRule::Any;
        bool watches = false;
        std::string watchPath;
        std::string watchDestination;
        bool rechecksFinished = false;
        std::string language;
        std::string incompleteFolder;
        bool usesIncompleteFolder = false;
        bool appendsSuffix = true;
        bool confirmsExit = true;
        bool showsExternalIp = false;
        bool showsTitleSpeeds = false;
        bool showsFreeSpace = true;
        bool showsMemory = false;
        int refreshInterval = 1000;
        int recentInterval = 1;
        int historyInterval = 60;
        int diskBufferMib = 100;
        int checkingMib = 4;
        int hashingThreads = 1;
        int fileLimit = 40;
        // The window, the splash and the popup follow the theme.
        Theme theme = Theme::System;
        // Only the window's background follows it; the popup keeps its own acrylic.
        Backdrop backdrop = Backdrop::Mica;
        bool mapsPorts = true;
        int listenPort = 6881;
        std::string networkAdapter;
        int activeDownloads = 3;
        int activeSeeds = 5;
        int connections = 200;
        int activeTotal = 0;
        double capacityDownload = 0;
        double capacityUpload = 0;
        int torrentConnections = 0;
        bool ignoresSlow = true;
        int slowDownload = 2048;
        int slowUpload = 2048;
        int slowWait = 60;
        Transport transport = Transport::Both;
        IpFamily ipFamily = IpFamily::Both;
        int outgoingRate = 30;
        bool dht = true;
        bool pex = true;
        bool lsd = true;
        bool includesOverhead = true;
        bool limitsLan = true;
        Encryption encryption = Encryption::Preferred;
        Proxy proxy;
        // proxy.password as settings.json holds it, encrypted for the current
        // Windows user. Configure encrypts only a changed password, so a failed
        // encryption refuses that change and never another save.
        std::string encryptedPassword;
        double ratio = 0;
        int seedingMinutes = 0;
        bool checksUpdates = true;
        bool scheduleEnabled = false;
        std::vector<Period> schedule;
        bool showsTorrentDialog = true;
        bool showsMagnetDialog = true;
        bool confirmsDelete = true;
        // The Remove dialog's check boxes as the person last submitted them.
        bool deletesDownloaded = false;
        bool deletesTorrentFile = false;
        bool showsSplash = true;
        bool startsInTray = false;
        bool allPaused = false;
        Limits limits;
        Limits alternative;
        // The choice while no schedule applies.
        LimitMode limitMode = LimitMode::None;
        bool notificationsEnabled = false;
        bool notifiesProblems = true;
        bool notifiesAdded = false;
        bool notifiesBackground = true;
        bool preventsSleep = true;
        bool preventsSleepSeeding = false;
        // What the engine does at start with the work that the last end left
        // unfinished.
        TaskAnswer unfinished = TaskAnswer::Ask;
        // The missing programs that torrent handlers start, as last reported
        // to the person, so each one is reported once.
        std::vector<std::string> reportedPrograms;

        // The settings for the settings reply and the snapshot.
        Json ToJson() const;
        // The settings for settings.json, which holds the proxy password
        // encrypted; Read decrypts it.
        Json ToFile() const;
        void Read(Json const& saved);
        // A copy with a settings command's changes applied, or nothing when a
        // change names an unknown setting, holds an invalid value or leaves
        // the proxy without its address.
        std::optional<Settings> With(Json const& changes) const;
        // Where a new torrent saves when the person chooses `destination`:
        // the incomplete-download folder while one is in use, so the torrent
        // moves to `destination` when it finishes.
        std::string SavePath(std::string const& destination) const;
        std::string const& AdditionFolder() const;
        Limits Caps(LimitMode mode) const;
        // A seeding limit is set: a ratio, a seeding time or an inactivity
        // time.
        bool LimitsSeeding() const { return ratio != 0 || seedingMinutes != 0 || inactiveMinutes != 0; }
        // A seeding limit that time reaches is set: a seeding time or an
        // inactivity time.
        bool LimitsSeedingTime() const { return seedingMinutes != 0 || inactiveMinutes != 0; }
        // The mode's name in settings.json, the settings command and the snapshot.
        static char const* Name(LimitMode mode);
        static std::optional<LimitMode> Named(Json const& value);
        struct Switch
        {
            Setting setting;
            char const* name;
            bool Settings::* field;
            std::optional<std::string_view> word;
        };
        static std::span<Switch const> Switches();
        static Switch const& SwitchFor(Setting setting);
    private:
        // Visits each setting that settings.json, the settings reply and the
        // settings command share, with its key and the values it accepts.
        template <typename Self, typename Visit>
        static void Fields(Self& settings, Visit&& visit);
    };

    struct PathLess
    {
        bool operator()(std::string const& left, std::string const& right) const;
    };
    // PathLess for paths that are full already, so no comparison makes them
    // full again.
    struct FullPathLess
    {
        bool operator()(std::filesystem::path const& left, std::filesystem::path const& right) const;
    };

    struct TransferTotals
    {
        std::int64_t downloaded = 0;
        std::int64_t uploaded = 0;

        bool operator==(TransferTotals const&) const = default;
        Json ToJson() const;
    };

    // Disk work, which the document saves in its order, so that the next
    // start finds the work that Exit, the end of Exit at 10 seconds or a
    // crash left unfinished.
    struct Task
    {
        // Torrents moving to one folder, or waiting for their turn to. The
        // files of a torrent with a marker for the folder may be in both
        // folders; the files of one without a marker have not changed.
        struct Move
        {
            std::vector<std::string> ids;
            std::string destination;
            MoveMode mode = MoveMode::Files;

            bool operator==(Move const&) const = default;
        };
        // A check of a torrent's files that runs or waits for its drive, or
        // a Verify that waits for its files.
        struct Check
        {
            std::string torrentId;

            bool operator==(Check const&) const = default;
        };
        // Files that a deletion has not deleted yet: the files of removed
        // torrents, their .torrent files, or the old files of a torrent whose
        // move saved its new folder (`cleans`). `roots` hold the folder of each
        // of `ids`, in their order, and bound the emptied folders it removes.
        struct Deletion
        {
            std::vector<std::string> ids;
            DeletionMode mode = DeletionMode::Permanent;
            std::vector<std::filesystem::path> files;
            std::vector<std::filesystem::path> roots;
            std::string names;
            bool cleans = false;

            bool operator==(Deletion const&) const = default;
        };
        // The files at `root` of a move whose torrent the person removed
        // during the move, which go back to their sources. Nothing continues
        // the move of a torrent that left the list, so each start gives them
        // back without asking.
        struct Return
        {
            std::string torrentId;
            std::string name;
            std::filesystem::path root;
            std::vector<Payload::File> files;

            bool operator==(Return const&) const = default;
        };

        std::variant<Move, Check, Deletion, Return> work;

        bool operator==(Task const&) const = default;
        Json ToJson() const;
        static std::optional<Task> Read(Json const& saved);
    };

    // The saved document. A change edits a copy of the saved one and commits
    // it.
    struct Document
    {
        static constexpr int format = 1;

        Settings settings;
        TransferTotals transfers;
        std::map<std::string, Facts> torrents;
        std::vector<std::string> queueOrder;
        std::map<std::string, std::string, PathLess> watchedSources;
        std::vector<Task> tasks;
        // The engine continued `tasks` at start without asking, and no Exit
        // has saved them since.
        bool tasksContinued = false;
        // The finished files of each torrent whose mark of the web was being
        // written, which the next start writes, because an end can cut the
        // mark off and no later event marks a finished file.
        std::map<std::string, std::set<lt::file_index_t>> unmarked;

        Json ToJson() const;
        void Read(Json const& saved);
        // The tasks without the parts that no longer apply to `torrents`: the
        // move of a torrent that is in the folder without a marker, and the
        // move or check of a torrent that left the list.
        Json SavedTasks() const;
    };

    struct ProxyCheck
    {
        ProxyOutcome outcome = ProxyOutcome::TimedOut;
        std::chrono::milliseconds elapsed{};
    };

    // A check that check_proxy started; its result is nothing while it runs.
    struct RequestedCheck
    {
        std::string checkId;
        std::optional<ProxyCheck> result;
    };

    // What the saved settings and the environment ask of the session, in the
    // parts that apply separately.
    struct Policy
    {
        // What the policy depends on besides the saved settings.
        struct Environment
        {
            // The chosen adapter, when one is chosen and Windows has it.
            std::optional<NetworkAdapter> adapter;
            // The session pauses for a reason other than a missing adapter,
            // which the policy finds itself.
            bool paused = false;
            LimitMode limits = LimitMode::None;
        };
        // How traffic leaves the computer. A change cancels the proxy checks
        // and reconnects.
        struct Route
        {
            Settings::Proxy proxy;
            // The adapter's name as libtorrent matches it; empty for any.
            std::string adapter;
            bool adapterMissing = false;

            bool operator==(Route const&) const = default;
        };
        // A change reconnects, because these apply only to new peers.
        struct Connection
        {
            std::string listen;
            std::string outgoing;
            Transport transport = Transport::Both;
            IpFamily family = IpFamily::Both;
            bool limitsLan = false;
            Encryption encryption = Encryption::Preferred;

            bool operator==(Connection const&) const = default;
        };
        struct Session
        {
            int activeDownloads = 0;
            int activeSeeds = 0;
            int activeTotal = 0;
            int diskBufferMib = 0;
            int checkingMib = 0;
            int hashingThreads = 0;
            int fileLimit = 0;
            bool ignoresSlow = false;
            int slowDownload = 0;
            int slowUpload = 0;
            int slowWait = 0;
            int outgoingRate = 0;
            int connections = 0;
            bool dht = false;
            bool lsd = false;
            bool includesOverhead = false;

            bool operator==(Session const&) const = default;
        };
        struct Torrents
        {
            int connections = 0;
            bool pex = false;

            bool operator==(Torrents const&) const = default;
        };
        // The sample intervals of the speed histories.
        struct Intervals
        {
            int recent = 0;
            int history = 0;

            bool operator==(Intervals const&) const = default;
        };

        Policy(Settings const& settings, Environment const& environment);
        bool operator==(Policy const&) const = default;

        Route route;
        Connection connection;
        // Port mapping, which applies without reconnecting.
        bool maps = false;
        Session session;
        Torrents torrents;
        Intervals intervals;
        Settings::Limits rates;
        bool paused = false;
    };

    // A command's work on a list of torrents that all exist.
    using Action = std::function<void(std::vector<std::string> const& ids, std::function<void(Outcome)> done)>;

    // Routine updates, seed limit queries and detail queries all answer in a
    // state_update_alert. Answered tells the answers apart by what only some
    // queries ask for: only a detail query asks for the save path, and only
    // seed and detail queries ask for the metadata.
    static constexpr lt::status_flags_t routineQuery = lt::torrent_handle::query_name;
    static constexpr lt::status_flags_t seedQuery = routineQuery | lt::torrent_handle::query_torrent_file;
    static constexpr lt::status_flags_t detailQuery = seedQuery | lt::torrent_handle::query_save_path |
        lt::torrent_handle::query_renamed_files | lt::torrent_handle::query_pieces;
    static StatusQuery Answered(lt::torrent_status const& status);

    // Declared before the members that they initialize, because IntelliSense
    // cannot find them otherwise.
    static std::string NewId();
    static Settings Defaults();

    std::filesystem::path directory;
    // Workers may query libtorrent, so the session outlives their jobs.
    std::unique_ptr<lt::session> session;
    Store store;
    // Reads preview sources, which can block on a slow share, and does the
    // disk work of previews, which touches no torrent's files. An addition
    // chooses its names on its destination drive's worker instead, so a share
    // that does not answer holds up only the additions to that share.
    Store sources;
    // Checks proxies, which can wait for one that does not answer.
    Store checks;
    // Builds file trees and finds the files that folder and query choices
    // cover, so a scan of every path of a large torrent never holds up the
    // engine thread or waits behind a preview source on a slow share. It also
    // asks libtorrent for a torrent's pieces, which the engine thread does not
    // wait for.
    Store trees;
    // Lists the watched folder, which can wait for a share that does not
    // answer, so that wait holds up nothing else.
    Store watching;
    // Runs gozler.exe for the searches, so a gozler that does not answer
    // holds up no drive's work and no save.
    Store finder;
    // Serializes route cancellation with nonblocking proxy connect/send calls.
    std::mutex checkGate;
    // Ends proxy checks when their route changes or the engine closes.
    std::stop_source checkStop;
    struct ConnectionTest
    {
        std::string id;
        std::string connectionId;
        std::atomic<ConnectionPhase> phase{ConnectionPhase::Stopping};
        ConnectionPhase outcome = ConnectionPhase::Completed;
        std::stop_source stop;
        std::chrono::steady_clock::time_point deadline;
        std::optional<std::chrono::steady_clock::time_point> quietSince;
        std::optional<TransferTotals> sampled;
        ConnectionMeasurement download;
        ConnectionMeasurement upload;
        bool complete = false;
        std::optional<ConnectionFailure> failure;
    };
    std::shared_ptr<ConnectionTest> connectionTest;
    Log log{store, directory};
    Changes changes{store, directory / L"settings.json", log};
    std::function<void()> wake;
    std::string sessionId = NewId();
    TransferTotals transferred;
    TransferTotals previousTransfers;
    TransferTotals savedTransfers;
    bool transfersPending = false;
    lt::time_point transfersRequested{};
    std::string externalIpv4;
    std::string externalIpv6;
    Settings settings = Defaults();
    bool launchPaused = false;
    std::map<std::string, std::string, PathLess> watchedSources;
    struct WatchedFile
    {
        std::string stamp;
        std::chrono::steady_clock::time_point readyAt;
        bool reported = false;
    };
    std::map<std::string, WatchedFile, PathLess> watchedFiles;
    // The files that the scan started at watchAt found ready, in path order,
    // each until its addition starts. One addition runs at a time.
    struct WatchScan
    {
        std::string folder;
        std::deque<Addition::Watch> files;
    };
    WatchScan watchScan;
    std::chrono::steady_clock::time_point watchAt{};
    WatchPhase watchPhase = WatchPhase::Idle;
    bool watchFailed = false;
    bool watchSaveFailed = false;
    std::vector<std::string> queueOrder;
    bool queuePending = false;
    std::string language;
    // Listed torrents: they have rows, are saved, and accept commands.
    std::map<std::string, Torrent> torrents;
    // The moves, give-backs and deletions that run or wait, each
    // with the folders it uses and the torrent whose files lie in each. The
    // drive turns, the gates of renames and names, the root probes, the
    // location notices, the stall rule, Exit and Tick read them here. Renames
    // keep their own record in `renames`. A job stays in flight while the
    // record that started it holds it, so no way that the work ends can leave
    // its job behind.
    class FileWork
    {
    public:
        struct Use
        {
            std::string folder;
            std::string torrentId;
        };
        class Job
        {
        public:
            Job(WorkKind kind, std::vector<Use> uses) : kind(kind), uses(std::move(uses)) {}

            WorkKind kind;
            // A waiting row names the torrent of the first use as the one
            // whose job holds the drive.
            std::vector<Use> uses;
            // Its own worker, shared so that a drain can finish the
            // completion that ends the job. Nothing for a removal, for a job
            // that does not run, and for a give-back between its tries.
            std::shared_ptr<Store> worker;
            // What the stall rule times while `placing` is set; nothing for
            // work that is not timed.
            std::shared_ptr<Payload::Progress> progress;
            std::optional<Pulse> pulse;
            // A listed torrent's give-back waits for its drives with this
            // turn, among the checks and moves; 0 for work that takes no turn.
            std::uint64_t turn = 0;

            // The folders of its uses, each once.
            std::vector<std::string> Folders() const;
            // The folders its Windows calls can be in now: a move's current
            // member, whose uses come first, and every folder of other work.
            std::vector<std::string> Touched() const;
            JobPhase Phase() const { return phase_; }
            // The folder whose root did not answer, while Unanswered.
            std::string const& Unanswered() const { return unanswered_; }
            // The failure that waits for the person, while Failed.
            std::optional<Problem> const& Failure() const { return failure_; }
            // A job that stops running lets go of its worker, its progress
            // and its pulse.
            void Queue();
            void Run();
            void Await(std::string folder);
            void Fail(Problem failure);
            // Disk work ended; Running can still cover a terminal save.
            void Settle();

        private:
            JobPhase phase_ = JobPhase::Queued;
            std::string unanswered_;
            std::optional<Problem> failure_;
        };

        // Records a queued job, which is in flight while the returned
        // pointer lives.
        std::shared_ptr<Job> Start(WorkKind kind, std::vector<Use> uses);
        // Visits each job in flight, in the order they started.
        template <class Visit> void Each(Visit visit) const
        {
            for (auto const& entry : jobs_)
            {
                if (auto job = entry.lock())
                    visit(*job);
            }
        }
        // Whether a deletion or a move uses a folder that `on` selects, such
        // as one on a root, which holds the renames and restores there; with
        // `names`, whether a deletion does, which holds the name choices
        // there too.
        bool Holds(std::function<bool(std::string const& folder)> const& on, bool names) const;
        // The probe of a root opened it, so the jobs that waited for a folder
        // that `on` selects, one on that root, wait for their turn again.
        void Opened(std::function<bool(std::string const& folder)> const& on);
    private:
        std::vector<std::weak_ptr<Job>> jobs_;
    };
    FileWork fileWork;
    // A torrent the person removed, out of the list and the saved document. It
    // stays until RemoveHandles gives its handle to libtorrent: in the
    // removal's own commit when nothing holds it, otherwise from
    // RemoveDeferred once CanRemove and, with a mode, NamesReadyFor allow it.
    struct Removal
    {
        Torrent torrent;
        // Nothing when the person kept the files.
        std::optional<DeletionMode> mode;
    };
    std::map<std::string, Removal> removed;
    // The handles of listed torrents only.
    std::map<lt::torrent_handle, Torrent*> handles;
    std::vector<Toast> toasts;
    // Last reported conditions, and their latest undelivered changes.
    std::map<std::string, Toast> problems;
    // When each condition began and when it last held. It is reported once it
    // has lasted noticeDelay, and a gap shorter than that does not restart it.
    struct Lasting
    {
        std::chrono::steady_clock::time_point since;
        std::chrono::steady_clock::time_point seen;
    };
    std::map<std::string, Lasting> lasting;
    std::map<std::string, Toast> problemChanges;
    std::map<std::string, Preview> previews;
    // The edits in flight on a preview's or torrent's files, keyed by its
    // id, and the tree reads that wait for them to end.
    struct Editing
    {
        int edits = 0;
        std::vector<std::function<void()>> reads;
    };
    std::map<std::string, Editing> editing;
    std::map<std::string, Addition> additions;
    std::vector<std::shared_ptr<Preview>> parsing;
    Startup startup = Startup::Settings;
    ShutdownPhase shutdownPhase = ShutdownPhase::Idle;
    std::vector<lt::torrent_handle> pausing;
    // When the current shutdown phase started to wait.
    std::optional<std::chrono::steady_clock::time_point> phaseStarted;
    // Set during shutdown when the final save cannot complete: its cause, or
    // empty when the cause is unknown.
    std::optional<std::string> saveFailure;
    // Why startup failed, as the person sees it; it may be empty.
    std::string startupError;
    std::function<void(ShutdownEnd end)> shutdown;
    // Stops file work between files once Exit starts; the saved tasks and
    // markers keep what it did not do.
    std::stop_source exitStop;
    // The finished files whose mark of the web the last end cut off, of
    // torrents that cannot take the mark yet: one that waits to be restored,
    // or one whose metadata has not arrived. During Exit, also the files
    // whose mark Exit stopped or that finished after Exit began.
    std::map<std::string, std::set<lt::file_index_t>> waitingMarks;
    // The work that the last end left unfinished, while it waits for the
    // person's answer.
    std::vector<Task> asked;
    // The work as the saved document holds it: as the start read it, or as
    // the last save that RecordTasks made found it; nothing after that save
    // failed.
    std::optional<std::vector<Task>> recordedTasks;
    // How a try of a give-back ended: what giving back did, the folder whose
    // root did not answer, or the failure.
    using GiveBackTry = std::expected<std::expected<GivenBack, std::string>, StorageOutcome>;
    // The engine continued the last end's work at start without asking, and
    // that work has not finished yet.
    bool tasksContinued = false;
    std::chrono::steady_clock::time_point checkpointAt = std::chrono::steady_clock::now();
    // The torrent CheckpointUnsaved chose last; the next choice starts after it.
    std::string checkpointCursor;
    std::string storageCursor;
    std::chrono::steady_clock::time_point stoppedCheckAt{};
    // The folders whose minute check has not returned.
    std::set<std::string, PathLess> stoppedChecks;
    // The reloads of this engine turn, by torrent, whose first step is the
    // save of their question.
    std::map<std::string, std::shared_ptr<Control::Job const>> reloads;
    // A look command's reply, which waits for the look and the search of
    // each torrent that it lists, or for FindMoved to name the folder.
    struct Lookout
    {
        // The folder each torrent's files moved to, or nothing.
        std::map<std::string, std::optional<std::string>> folders;
        std::size_t pending = 0;
        Reply reply;

        void Answer() const;
    };
    // The look commands that wait for each torrent's search to end.
    std::map<std::string, std::vector<std::shared_ptr<Lookout>>> lookouts;
    std::chrono::steady_clock::time_point statusAt{};
    bool statusPending = false;
    bool statusOutstanding = false;
    bool snapshotPending = false;
    // Keep the cadence's phase when a collection tick arrives late.
    std::chrono::steady_clock::time_point snapshotAt = std::chrono::steady_clock::now();
    std::int64_t snapshotSequence = 0;
    std::map<std::string, Push> snapshotSubscribers;
    std::optional<ScheduleMode> scheduledMode;
    bool bypassesScheduledPause = false;
    std::optional<LimitMode> limitOverride;
    // The policy the session last received; nothing before the first.
    std::optional<Policy> applied;
    lt::peer_class_type_filter peerClasses;
    // The check of the proxy in use; nothing until it ends.
    std::optional<ProxyOutcome> proxyOutcome;
    // The check that check_proxy started last. The snapshot reports it,
    // because a check can take longer than the client waits for a reply.
    std::optional<RequestedCheck> requestedCheck;
    std::vector<std::string> limitingSeeds;
    std::vector<lt::torrent_handle> seedQueue;
    std::set<lt::torrent_handle> seedQueries;

    // What a file operation on the selected torrents reaches. Both path lists
    // are sorted by PathBefore.
    struct Scope
    {
        // Outside torrents that share files with the selection, directly or
        // through another of them.
        std::vector<std::string> shared;
        std::vector<std::filesystem::path> files;
        std::vector<std::filesystem::path> holds;
        // The selection's files that an outside torrent also uses.
        std::vector<std::filesystem::path> kept;

        // The selection's files that a deletion removes: those no outside
        // torrent uses.
        std::vector<std::filesystem::path> Deleted() const;
    };
    struct Move
    {
        std::vector<std::string> ids;
        std::string destination;
        MoveMode mode = MoveMode::Files;
        std::vector<std::string> unavailable;
        // Members that had a marker before this move, so their files can
        // still be in two folders.
        std::vector<std::string> recovering;
        // Two members use one file, so a member's move can change the other's.
        bool shared = false;
        // The engine's own moves run for one torrent alone: FinishDownload
        // queues the move to the final folder, and a search the follow.
        MoveCause cause = MoveCause::Person;
        // The follow goes to a folder that gozler found on another drive.
        bool announced = false;
        std::size_t current = 0;
        std::vector<std::filesystem::path> holds;
        std::vector<std::filesystem::path> moved;
        // The files in `moved` that no copy of a member's own files put
        // there, sorted.
        std::vector<std::filesystem::path> found;
        // Members that found files without a source and need verification.
        std::set<std::string> checks;
        std::map<std::string, Problem> problems;
        std::optional<lt::typed_bitfield<lt::piece_index_t>> pieces;
        // Download mode's files that the current member's records prove at
        // the destination, whose records stay.
        std::set<lt::file_index_t> proven;
        // The current member's lost files that its reload settles: their
        // pieces are left out, or verified again at the destination.
        std::vector<lt::file_index_t> lost;
        // Files that earlier members put at the destination, kept while
        // members share files. On one volume, a member that shares one no
        // longer has it in its old folder.
        std::vector<std::filesystem::path> placed;
        // Bytes per second copied and checked between the last two status
        // samples, and the current member's copied and compared bytes at the
        // last one.
        double rate = 0;
        double checkRate = 0;
        std::uint64_t sampled = 0;
        std::uint64_t checkSampled = 0;
        // The current member's old files, from just before its new folder is
        // saved until a deletion takes them.
        std::optional<Task::Deletion> cleaning;
        MovePhase phase = MovePhase::Staging;
        // Uses the members' folders when the move started and the
        // destination, until the move ends. Its worker checks the
        // destination, places this move's files and confirms libtorrent's new
        // folder. Each can take many minutes or hang on a drive, so the
        // volume workers' renames and names and other moves do not wait for
        // it. Its progress is the current member's bytes, which the worker
        // writes while it copies, and only that copy is timed.
        std::shared_ptr<FileWork::Job> job;
    };
    // The torrent whose running job uses a drive.
    struct Claim
    {
        std::string torrentId;
        // A move pauses its own torrents, so their checks never keep it
        // waiting.
        bool check = false;
    };
    // The claims on drives, by Drives::Of name, and on the hashing threads
    // of roots, by RootOf key.
    struct Claims
    {
        std::map<std::string, Claim> drives;
        std::map<std::string, Claim> roots;
    };
    // A job that waits for its drives: a check of one torrent, the move of
    // the torrents of one request, or a listed torrent's give-back.
    struct Job
    {
        std::vector<std::string> ids;
        // Nothing for a check or a give-back.
        std::optional<std::string> destination;
        std::uint64_t turn = 0;
        bool forced = false;
        // The give-back's file work, which names its folders; nothing for a
        // check or a move.
        FileWork::Job const* giveBack = nullptr;
        MoveMode mode = MoveMode::Files;
    };
    struct Deletion
    {
        // The work on one root, a RootOf key: libtorrent's removal of the
        // torrents saved there, then the deletion of their files there. Each
        // part runs and waits on its own, so a root that does not answer
        // holds up only its own part.
        struct Part
        {
            // The removed torrents' handles that libtorrent still holds.
            std::vector<lt::torrent_handle> waiting;
            std::vector<std::filesystem::path> files;
            // Uses the save folders of the torrents whose files lie there.
            std::shared_ptr<FileWork::Job> job;

            // Forgets the handles that `released` selects, and returns
            // whether it forgot one. Once no handle is left, the part waits
            // for its turn to delete.
            bool Release(std::function<bool(lt::torrent_handle const&)> const& released);
        };
        // The removed torrents whose files it deletes, or the moved torrent
        // whose old files it deletes.
        std::vector<std::string> ids;
        std::optional<DeletionMode> mode;
        std::vector<std::filesystem::path> holds;
        std::vector<std::filesystem::path> roots;
        std::string names;
        // It deletes a moved torrent's old files, which the new folder also
        // holds, so a failure is logged rather than notified.
        bool cleans = false;
        DeletionPhase phase = DeletionPhase::Saving;
        // Keyed by RootOf. A part leaves once it has ended, and the deletion
        // once no part is left.
        std::map<std::string, Part> parts;
    };
    struct DestinationCheck
    {
        std::string destination;
        std::function<void(Outcome)> completion;
    };
    std::list<DestinationCheck> destinationChecks;
    // Moves share no drive, so they share no file. A list, so a move's
    // asynchronous steps can hold on to it.
    std::list<Move> moves;
    // The drives of the real path of each folder a job used, so a folder
    // that a lookup finds elsewhere reads the drives of where it is now.
    // Kept until the engine exits, storage recovery finds the folder
    // answering again, or their lookup fails; nothing while it runs.
    std::map<std::string, std::optional<Drives>, PathLess> drives;
    // The Recycle Bin of each root, a RootOf key, as the root's lookup worker
    // last read it with each lookup there; nothing for a root without one. A
    // root that is not in it is not known yet. Only deletion_preview reads it:
    // a deletion reads the Recycle Bin again where it deletes.
    std::map<std::string, std::optional<RecycleBin>> recycleBins;
    // Where a folder really is, as FollowLinks finds it on workers. RootOf,
    // NoticeRoot and FindDrives read it, so libtorrent's disk threads, the
    // volume workers, the gates of file work, the stalled checks, the root
    // probes, the location notices and the drive turns all key a folder by
    // the drive or server it really is on.
    struct Location
    {
        // A lookup under way: the path it has reached, which the lookup
        // worker of that path's root follows further.
        struct Walk
        {
            std::filesystem::path path;
            // The links followed so far.
            int links = 0;
            // Whether that worker has it now; otherwise it waits for the
            // worker's current batch to return.
            bool sent = false;
        };
        // The folder as first written, which the lookup follows.
        std::string folder;
        // Nothing until the first lookup returns.
        std::optional<std::string> real;
        // When the last lookup started.
        std::chrono::steady_clock::time_point at{};
        std::optional<Walk> walk;
    };
    // Keyed by the folder's full path.
    std::map<std::filesystem::path, Location, FullPathLess> locations;
    // The workers for all work that waits on a root's drive or share: finding
    // drives, following links, reading names, storage probes and checks,
    // reloads and renames. Each can block on a share that does not answer, so
    // each root, such as a drive letter or a server, has its own.
    std::map<std::pair<WorkerKind, std::string>, std::unique_ptr<Store>> volumes;
    // A probe that opens a drive root or share once a minute on a thread of
    // its own, so a long job on the root's volume worker never delays it. A
    // probe that has not returned after noticeDelay shows that the root does
    // not answer.
    struct RootProbe
    {
        std::unique_ptr<Store> worker;
        // When the last probe started; nothing before the first.
        std::optional<std::chrono::steady_clock::time_point> at;
        bool pending = false;

        // Whether the root does not answer: its probe has not returned
        // after noticeDelay.
        bool Hangs(std::chrono::steady_clock::time_point now) const;
    };
    // Keyed by the RootKey of the NoticeRoot.
    std::map<std::string, RootProbe> rootProbes;
    // The last turn number that a job got when it started to wait.
    std::uint64_t turns = 0;
    // Nothing while no torrent's files are being checked.
    std::optional<double> checkRate;
    std::list<Deletion> deletions;
    // Removal changes the target of the same operation, including while its
    // worker or final save runs. A removed target keeps its task until the
    // files are back, because their deletion waits for it.
    struct Returning
    {
        struct Listed
        {
            std::string torrentId;
        };
        std::variant<Listed, Task::Return> target;
        std::shared_ptr<FileWork::Job> job;
        // The one automatic retry after a failure is spent. EndTry owns it.
        bool retried = false;

        std::string const& TorrentId() const;
    };
    std::list<Returning> returning;
    struct Rename
    {
        struct Owner
        {
            std::string torrentId;
            lt::file_index_t index;
            std::string name;
        };
        std::vector<Owner> owners;
        std::size_t current = 0;
        std::filesystem::path source;
        std::filesystem::path target;
        RenamePhase phase = RenamePhase::Ready;
    };
    // The rename that runs on each root, keyed by RootOf: one per drive or
    // server, so a share that does not answer holds up only its own renames.
    std::map<std::string, Rename> renames;
    // The roots whose file names QueryFiles reads.
    std::set<std::string> queryingFiles;
    struct Loaded
    {
        std::vector<std::string> folders;
        std::vector<lt::file_index_t> files;
    };
    // A read of one torrent's detail. A display read, with a context, belongs
    // to its connection's subscription: it receives every observation of its
    // torrent until the subscription ends. A complete read, without one, is
    // answered once, when its facts are complete; without a view it asks for
    // the torrent itself.
    struct Reader
    {
        std::string connectionId;
        std::string torrentId;
        std::optional<TorrentView> view;
        Reply reply;
        std::chrono::steady_clock::time_point started{};
        std::optional<std::int64_t> context;
        // A Files read from a browser that holds part of the tree names
        // what it holds, and gets their values instead of every file's.
        std::optional<Loaded> loaded;

        // A display read takes only facts that arrived after it started; a
        // complete read also takes those a little older.
        std::chrono::steady_clock::time_point Since() const;
        // The detail holds every fact the read needs, recent enough for it.
        bool Complete(Detail const& detail, bool metadata) const;
    };
    // Complete reads accept facts this much older than the request, because
    // answers received during a read count until its other queries finish.
    static constexpr auto answerAge = std::chrono::seconds(3);
    // The detail of one torrent that reads hold. It ends with its last read,
    // so detail accumulates only for torrents someone reads.
    struct Collection
    {
        Detail detail;
        // An answer arrived since the observations were last published.
        bool changed = false;
        // It waits in `demanded` or `refreshing`.
        bool queued = false;
        std::vector<Reader> held;
    };
    std::map<std::string, Collection> collections;
    // libtorrent's alert queue drops alerts past its size, so at most this
    // many collections have queries outstanding at once.
    static constexpr std::size_t collectionLimit = 8;
    // Each status query posts its own alert, and libtorrent's alert queue
    // drops alerts past its size, so completion recovery and the seeding
    // limits each keep at most this many queries outstanding.
    static constexpr std::size_t queryLimit = 64;
    std::set<std::string> collecting;
    // Collections that wait for room: new demand first, then the periodic
    // refresh of held subscriptions.
    std::deque<std::string> demanded;
    std::deque<std::string> refreshing;

    using Resumes = std::map<std::string, lt::add_torrent_params>;

    State(std::filesystem::path path, std::function<void()> wake);
    ~State();
    static bool Contains(std::vector<std::string> const& values, std::string const& value);
    void Start(Document const& saved, Resumes& resumes, std::map<std::string, SavedRecords>& records);
    // Lists a saved torrent that waits to be added: libtorrent serves a
    // torrent on the root where its folder really is, which only the
    // folder's lookup tells, so RestorePending adds it.
    void Restore(std::string const& id, Facts facts, lt::add_torrent_params params);
    // Adds each waiting torrent once its folder's lookup answers, its files
    // are free and no other torrent holds its identity.
    void RestorePending();
    // Adds a waiting torrent to libtorrent from its parameters.
    void AddRestored(std::string const& id, Torrent& torrent);
    // Another listed torrent that libtorrent did not refuse shares an alias
    // identity with `torrent`; a refused one holds nothing. With `ahead`,
    // only one that libtorrent holds or that was added before `torrent`
    // counts, so of two saved records with one identity the one the person
    // added first is added again.
    bool SharesIdentity(Torrent const& torrent, bool ahead) const;
    // Another torrent holds the identity of `torrent`, so it and each torrent
    // libtorrent holds with that identity show the alias conflict.
    void MarkConflict(Torrent& torrent);
    std::filesystem::path ResumeFile(std::string const& id) const;
    Document Saved() const;
    // Saves `edit` applied to the facts of `ids`, then applies it to the live
    // facts of each torrent whose saved facts changed and calls `done` with
    // those ids. With no change nothing is written and `done` runs at once.
    // `edit` runs twice, so it reads only the facts and what it captures.
    // Call once, inside a queued change.
    void CommitFacts(std::vector<std::string> const& ids,
        std::function<void(std::string const& id, Facts& facts)> edit,
        std::function<void(Outcome outcome, std::vector<std::string> const& changed)> done);
    TransferTotals TotalTransfers() const;
    void SaveTransfers();
    void Tick();
    void Maintain();
    bool SuspendsForConnectionTest() const;
    Json ConnectionTestSnapshot() const;
    bool StartConnectionTest(std::string const& connectionId, bool longer);
    void ReleaseConnectionTest(std::string const& connectionId, ConnectionPhase outcome = ConnectionPhase::Completed);
    void MaintainConnectionTest();
    void ObserveConnectionTest(lt::session_stats_alert const& alert);
    void MeasureConnection(std::shared_ptr<ConnectionTest> const& test);
    Torrent* Find(lt::torrent_handle const& handle);
    // A listed or removed torrent: the ones whose files the engine may still
    // change. Throws like map::at when neither holds the id.
    Torrent& Working(std::string const& id);
    Torrent const& Working(std::string const& id) const;
    Torrent* FindWorking(std::string const& id);
    Torrent const* FindWorking(std::string const& id) const;
    // For the alert handlers that write names, renames, marking and file
    // completion, which a removed torrent's release still depends on.
    Torrent* FindWorking(lt::torrent_handle const& handle);
    // Visits every listed torrent, then every removed one.
    template <class Visit> void EachWorking(Visit visit)
    {
        for (auto& [id, torrent] : torrents)
            visit(torrent);
        for (auto& [id, removal] : removed)
            visit(removal.torrent);
    }
    template <class Visit> void EachWorking(Visit visit) const
    {
        for (auto const& [id, torrent] : torrents)
            visit(torrent);
        for (auto const& [id, removal] : removed)
            visit(removal.torrent);
    }
    // A removal in `removed` that libtorrent still holds loads this content,
    // so a second copy is refused as torrent_removing.
    bool Removing(lt::info_hash_t const& hashes) const;
    Torrent& Install(std::string const& id, lt::torrent_handle handle, Facts facts,
        lt::add_torrent_params const& params);
    void Notify(ToastKind kind, Torrent const& torrent, std::string detail = {}, std::string code = {});
    void Notify(ToastKind kind, std::string name, std::string detail, std::string torrentId = {},
        std::string code = {}, std::string folder = {});
    void Notify(Toast toast);
    void UpdateProblems();
    tt::Activity Activity() const;
    Json Snapshot();
    void PublishSnapshot();
    void RequestStatus(bool immediate = true);
    std::optional<std::string> FindDuplicate(lt::info_hash_t const& hashes, std::string const& excluded = {}) const;
    static bool Overlaps(std::vector<std::string> const& hashes, std::vector<std::string> const& others);
    void RecordHashes(Torrent& torrent);
    void RecordHashes(Torrent& torrent, lt::info_hash_t const& hashes);

    // Applies the parts of the policy that changed since the last call.
    void RefreshPolicy();
    static std::optional<NetworkAdapter> FindAdapter(std::string const& name);
    void ApplyPolicy(lt::torrent_handle const& handle);
    ScheduleMode ScheduledMode() const;
    // Why the session is paused, or nothing when it is not. A pause that Resume
    // all lifts, the person's and then the schedule's, comes first; Resume all
    // cannot lift the other reasons.
    std::optional<PauseReason> Paused() const;
    // As Paused, with the adapter missing or not as given, for the policy that
    // finds that out itself.
    std::optional<PauseReason> Paused(bool adapterMissing) const;
    // The chosen adapter is missing, so transfers wait for it.
    bool IsAdapterMissing() const;
    LimitMode CurrentLimits() const;
    void LimitSeeds();
    void QuerySeeds();
    bool ReachedSeedLimit(Torrent const& torrent) const;
    void Configure(Json const& choices, std::function<void(Outcome)> completion);
    // Saves every setting at its default, as a new installation starts.
    void ResetSettings(std::function<void(Outcome)> completion);
    void TurnOff(std::vector<Setting> const& switches, std::function<void(Outcome)> completion);
    // Saves `next` as the settings and applies it; `settled` runs once it
    // applies, before the snapshot is published.
    void SaveSettings(Settings next, std::function<void()> settled, std::function<void(Outcome)> completion);
    // Connects to the proxy and signs in, without changing the session.
    // `completion` receives nothing when the check cannot run.
    void CheckProxy(Settings::Proxy proxy, std::function<void(std::optional<ProxyCheck>)> completion);
    // The outcome's name in the snapshot.
    static std::string_view Name(ProxyOutcome outcome);
    static bool IsAbsolute(std::string const& path);
    void PauseSession(bool paused, std::function<void(Outcome)> completion);
    void RecordPrograms(std::vector<std::string> programs, std::function<void(Outcome)> completion);

    void UpdatePreview(Preview& preview);
    void Merge(Preview& existing, Preview const& source);
    bool CanMerge(Preview const& preview) const;
    Json Describe(Preview const& preview, std::string const& destination) const;
    void Inspect(std::string source, std::string connectionId, std::function<void(Outcome, Preview*)> completion);
    // What the tree worker reads of the files: nothing before the metadata
    // arrives, or, for a torrent, while its identity conflicts.
    std::expected<Listing, Outcome> Listed(Preview& preview);
    std::expected<Listing, Outcome> Listed(Torrent const& torrent) const;
    // Answers a `tree` request.
    void AnswerTree(Json const& request, std::string const& connectionId, Tree::Target target, Reply reply);
    // The preview or torrent that an `edit` or `tree` request names.
    static std::string EditedId(Json const& request);
    // Ends one edit of `id`'s files, and runs the tree reads that waited
    // once none is left.
    void EndEdit(std::string const& id);
    // Builds the `tree` reply for `target` on the tree worker.
    void ReadTree(Listing listing, Tree::Target target, std::function<void(std::expected<Json, Outcome>)> completion);
    // Adds each listed file's name on disk to a `tree` folder object.
    void NameFiles(Torrent const& torrent, Json& folder) const;
    Preview* FindPreview(std::string const& previewId, std::string const& connectionId);
    void Discard(std::function<bool(Preview const&)> const& matches);
    void Disconnect(std::string const& connectionId);
    std::vector<std::string> SharedFiles(std::shared_ptr<lt::torrent_info const> const& metadata,
        std::string const& destination) const;
    static std::vector<std::string> Missing(std::vector<std::string> const& urls,
        std::vector<std::string> known);
    void On(lt::metadata_failed_alert const& alert);

    void Add(Preview& preview, Addition::Choices choices, std::function<void(Outcome, Added)> completion);
    // Starts each addition that waits for its folder's lookup once the
    // answer has come. Part of the maintenance pass.
    void ContinueAdditions();
    // Starts the addition's disk work on the root where its folder really is:
    // the preview's move, or its names and its add.
    void StartAddition(Addition& pending);
    // A `watchStamp` marks a file from the watch folder, which saves to the
    // watch destination when one is set.
    void AddSource(std::string source, std::function<void(Outcome, Added)> completion,
        std::optional<std::string> watchStamp = std::nullopt);
    void WatchFolder();
    // Whether the engine still watches `folder`. What a scan found applies
    // only to the watch that produced it.
    bool Watches(std::string const& folder) const;
    // Adds the next file that the last scan found ready, once the addition
    // before it has ended. Part of the maintenance pass, so that the file work
    // that waits for an addition on its root can start between two of them.
    void ContinueWatching();
    // Starts the addition of the first ready file.
    void AddWatched();
    void RecordWatch(std::string source, std::string stamp, std::function<void(Outcome)> completion);
    static void Guard(lt::add_torrent_params& params);
    static std::optional<std::vector<lt::download_priority_t>> Priorities(
        std::vector<lt::download_priority_t> chosen, std::shared_ptr<lt::torrent_info const> const& metadata);
    void SaveAddition(std::string id, lt::torrent_handle handle);
    void PrepareAddition(std::string const& id, lt::torrent_handle handle);
    void CommitAddition(std::string const& id);
    void Abandon(std::string id, Outcome outcome, Added added = {});
    // How an addition of content the list holds ends: refused with
    // torrent_removing while that torrent is being removed, or as that
    // torrent's duplicate. Nothing for content the list does not hold.
    std::optional<std::pair<Outcome, Added>> DuplicateEnd(lt::info_hash_t const& hashes);
    std::optional<std::string> MovingAddition(lt::torrent_handle const& handle) const;
    void RecoverAdditions();
    void On(lt::add_torrent_alert const& alert);
    void On(lt::storage_moved_alert const& alert);
    void On(lt::storage_moved_failed_alert const& alert);

    std::optional<ErrorCode> Refusal() const;
    void Execute(Json const& request, std::string const& connectionId, Reply reply, Push push);
    void MergeTrackers(Preview& preview, std::string const& torrentId, std::function<void(Outcome)> completion);
    void Act(std::vector<std::string> ids, std::function<void(Outcome)> completion, Action action);
    // Rechecks each torrent now, or once its files are no longer busy.
    void Verify(std::vector<std::string> const& ids, std::function<void(Outcome)> completion,
        Requester requester);
    // Clears the storage error that stopped each torrent and runs it again
    // under its current intent, which Retry leaves unchanged. Every Retry
    // also tries the removed torrents' failed give-backs again.
    void Retry(std::vector<std::string> const& ids, std::function<void(Outcome)> completion);
    // Saves that the person closed the notice of each torrent's question that
    // still has the number shown.
    void PostponeMissing(std::map<std::string, std::uint64_t> shown, std::function<void(Outcome)> completion);
    // Why the answer cannot act on the torrent now, or nothing when it can.
    // Retry stands for Start and Force too. The row's offer and every command
    // that answers use this one rule.
    std::optional<ErrorCode> Refuses(Torrent const& torrent, FailureAnswer answer) const;
    // A failure waits for the person and Retry can act, so the row and the
    // stopped notice offer Retry, and Retry all collects the torrent.
    bool OffersRetry(Torrent const& torrent) const;
    // The torrents of `ids` that the answer can act on, so one torrent never
    // blocks the others. `refusal` names the rest, with the first one's error.
    std::vector<std::string> Acting(std::vector<std::string> const& ids, FailureAnswer answer,
        Outcome& refusal) const;
    // The one owner of what each answer ends: the failed move, the storage
    // failure, an alias conflict and a failed add. Only the person's commands
    // and the removal answer: work the engine starts by itself, such as a
    // seed limit's stop, never ends a stop.
    void Answer(Torrent& torrent, FailureAnswer answer);
    void Recheck(Torrent& torrent);
    // Runs a torrent's verification and file choices that waited for its
    // files.
    void ApplyWaiting(Torrent& torrent);
    // `kept` counts the files a deletion keeps because other torrents use
    // them: 0 without a deletion, and nothing while names are not ready.
    void Remove(std::vector<std::string> const& ids,
        std::function<void(Outcome, std::optional<std::size_t> kept)> completion,
        std::optional<DeletionMode> mode, std::optional<DeletionMode> torrentFiles);
    std::list<Deletion>::iterator PrepareDeletion(std::vector<std::string> const& ids,
        std::optional<DeletionMode> mode, Scope scope);
    void RemoveHandles(std::vector<std::string> const& ids, std::list<Deletion>::iterator deletion);
    bool CanRemove(Torrent const& torrent, std::optional<DeletionMode> mode) const;
    // Takes a removed torrent out of the list into `removed`, where it stays
    // until RemoveHandles gives its handle to libtorrent.
    void Extract(std::string const& id, std::optional<DeletionMode> mode);
    void RemoveDeferred();
    static std::filesystem::path FullPath(std::filesystem::path const& path);
    static bool PathBefore(std::filesystem::path const& left, std::filesystem::path const& right);
    static bool SamePath(std::filesystem::path const& left, std::filesystem::path const& right);
    // Sorts the paths by PathBefore and keeps one of each path that SamePath
    // finds equal.
    static void SortUnique(std::vector<std::filesystem::path>& paths);
    // Whether anything has the path's name, also a link whose target is gone,
    // which std::filesystem::exists reports as missing. Throws when Windows
    // cannot tell.
    static bool Present(std::filesystem::path const& path);
    static bool SameFolder(std::string const& left, std::string const& right);
    // Whether one folder is the other or lies inside it.
    static bool FoldersOverlap(std::string const& left, std::string const& right);
    // A move, a part of a deletion or a rename uses the root, a RootOf key,
    // which holds the renames and restores there.
    bool FilesBusy(std::string const& root) const;
    // A part of a deletion or a rename uses the root, a RootOf key, which
    // holds the name choices there too.
    bool DeletingOrRenaming(std::string const& root) const;
    // An addition saves under the root, a RootOf key.
    bool Adding(std::string const& root) const;
    // A rename runs on the root: its key in `renames`, which names its
    // worker, or the root its file is on now, which a lookup since it started
    // can have changed.
    bool RenamesOn(std::string const& root) const;
    static std::vector<std::filesystem::path> FilePaths(lt::torrent_info const& metadata,
        std::string const& folder, Layout layout = Layout::Keep);
    // The torrent's files at `folder`, or without one at its save folder and
    // its recovery marker's destination.
    std::vector<std::filesystem::path> FilePaths(Torrent const& torrent,
        std::optional<std::string> const& folder = std::nullopt, bool logical = true) const;
    // Every path the torrent's files can have, logical and physical, at its
    // save folder and at its recovery marker's destination, sorted, each once.
    std::vector<std::filesystem::path> Footprint(Torrent const& torrent) const;
    Scope FileScope(std::vector<std::string> const& ids) const;
    Json Describe(std::vector<std::string> const& ids, Scope const& scope) const;
    // Whether every torrent whose files can lie under `folder` knows its file
    // names: each one whose save folder or marker's destination overlaps it.
    bool NamesReady(std::string const& folder) const;
    // NamesReady for every folder of the torrents `ids`: their save folders
    // and their markers' destinations.
    bool NamesReadyFor(std::vector<std::string> const& ids) const;
    // Whether the files of the torrents `ids` can move to `destination` now.
    Outcome FilesReady(std::vector<std::string> const& ids, std::string const& destination,
        MoveMode mode = MoveMode::Files) const;
    static Outcome CheckDestination(std::string const& destination);
    void CheckDestination(std::string const& destination, std::function<void(Outcome)> completion);
    void ContinueDestinationChecks();
    void StartMove(std::vector<std::string> const& ids, std::string const& destination, MoveStart start,
        std::function<void(Outcome)> accepted, MoveMode mode = MoveMode::Files);
    // Busy files and another torrent's missing metadata only delay a move,
    // because they clear by themselves; the second shows on the torrents.
    static bool DelaysMove(Outcome const& outcome);
    // Starts the waiting move of `ids`, which the drive pass gave its drives.
    void StartWaitingMove(std::vector<std::string> const& ids, std::string const& destination);
    void RefuseMove(Torrent& torrent, Outcome const& outcome);
    void ContinueMove(Move& moving);
    // Continues every move, so the members removed meanwhile leave them.
    void ContinueMoves();
    // `failure` is libtorrent's reason when it reports that the move failed.
    void FinishMove(lt::torrent_handle const& handle, std::string failure);
    void RecoverMoves();
    // The share of the torrent's bytes that its move has placed: 0 while it
    // waits for its turn, and nothing when no move holds it.
    std::optional<double> MoveProgress(Torrent const& torrent) const;
    // Samples each move's copy rate over the time since the last sample.
    void SampleMoves(std::chrono::steady_clock::duration elapsed);
    // Starts each waiting check and move, in its order, whose drives no
    // running job uses, and holds the checks that libtorrent runs on a busy
    // drive. A give-back's turn keeps its drives from later jobs, and
    // ContinueReturns starts it. Part of the maintenance pass.
    void AssignDrives();
    // Stops the running checks, move copies and give-backs that made no
    // progress for too long. A copy or give-back whose root's probe has not
    // returned waits for that root and is not stopped. Part of the
    // maintenance pass.
    void StopStalledJobs();
    // The drives that running jobs use, and that stopped checks still read.
    Claims DrivesInUse();
    // Whether the give-back gets its drives in its turn among the waiting
    // jobs.
    bool GetsDrives(FileWork::Job const& job);
    // Whether a listed torrent's give-back can start once it has its drives:
    // the torrent's storage and names are idle, and the torrents whose files
    // can lie at the destination know their names. A give-back that cannot
    // start reserves no drive.
    bool GiveBackReady(Torrent const& torrent) const;
    // Gives drives to `jobs` in their order: a job starts when its drives are
    // known, no claim in `claims` has them and, for a move, its files are
    // ready. A job that starts adds its claims. Returns for each job nothing
    // when it starts, and otherwise why it waits.
    std::vector<Outcome> ShareDrives(std::vector<Job> const& jobs, Claims& claims);
    // The drives of the folders together, or nothing while a lookup runs.
    // Starts the lookup of a folder it has not seen.
    std::optional<Drives> FindDrives(std::vector<std::string> const& folders);
    // Download claims only its destination, so an unavailable source cannot
    // hold recovery behind its drive lookup.
    std::vector<std::string> Folders(std::vector<std::string> const& ids,
        std::optional<std::string> const& destination, MoveMode mode = MoveMode::Files) const;
    // The waiting jobs in their order: forced checks first, then by turn.
    std::vector<Job> WaitingJobs() const;
    // The moves that wait for their turn; the torrents of one request move
    // together, in one job.
    std::vector<Job> WaitingMoves() const;
    // Whether a move gets its drives now: after the jobs that wait, or, for a
    // move that `waited` for its turn, in that turn.
    bool DrivesFree(std::vector<std::string> const& ids, std::string const& destination, bool waited, MoveMode mode);
    // What the job of a row with `status` waits for, from the drives in use.
    DriveWait WaitOf(Torrent const& torrent, Status status, Claims const& inUse) const;
    // The checks that stalled while their reads remain, keyed by the RootOf
    // key of their save folder, the first on each. libtorrent hashes the checks
    // of each drive or server on threads of their own, so no other check on
    // that root progresses until those reads return.
    std::map<std::string, Torrent const*> StalledChecks() const;
    // Samples the bytes per second libtorrent checks across every torrent
    // whose files it checks, over the time since the last sample.
    void SampleChecks(std::chrono::steady_clock::duration elapsed);
    // Starts each part of a deletion whose files nothing holds any more, and
    // ends the parts and deletions that are done.
    void ContinueDeletion();
    // Whether other work still holds the files of the deletion's part on
    // `root`: another removed handle that can flush writes to a shared file,
    // or the give-back of a cut move whose files go back there first.
    bool Held(Deletion const& deletion, std::string const& root) const;
    // Gives each root of `files` and `uses` its part of the deletion, with
    // the uses and files there.
    void Split(Deletion& deletion, std::vector<std::filesystem::path> files, std::vector<FileWork::Use> uses);
    // Adds the deletion of a task's files that waits for nothing but its
    // turn: one saved at the last end, a moved torrent's old files, or a
    // .torrent file.
    void AddDeletion(Task::Deletion const& task);
    // Deletes the files in the mode, then the folders that leaves empty up to
    // the nearest of `roots` or folder link, even after a failure, and throws
    // the first failure. A file that its volume's Recycle Bin cannot take
    // stays in the Recycle mode, without a failure, and is deleted permanently
    // in the RecycleOrPermanent mode. A file that is already gone counts as
    // deleted. Once `stop` is requested, it deletes no further file.
    static void Erase(std::vector<std::filesystem::path> const& files, DeletionMode mode,
        std::vector<std::filesystem::path> const& roots, std::stop_token stop = {});
    // Deletes the files of the deletion's part on `root`, on that root's
    // worker. A part whose root does not answer keeps its files and waits for
    // the root.
    void Delete(std::list<Deletion>::iterator deletion, std::string const& root);
    void ReportDeletion(StorageOutcome const& outcome, std::string names, std::filesystem::path const& folder);
    // What a Recycle Bin deletion of the downloaded files of the torrents
    // `ids` would do with each file, from memory. The deletion_preview reply.
    Json PreviewDeletion(std::vector<std::string> const& ids) const;
    void On(lt::torrent_deleted_alert const& alert);
    void On(lt::torrent_removed_alert const& alert);
    void On(lt::torrent_delete_failed_alert const& alert);
    void RecoverFiles();
    void RecoverDeletions();
    static bool Retryable(lt::error_code const& error);
    // The failure a status shows: libtorrent's error, or upload mode, which
    // libtorrent enters without an error when a write fails. A conflict's
    // error belongs to the conflict.
    static std::optional<Control::Failed> StatusFailure(Torrent const& torrent, lt::torrent_status const& status);
    // Gives the torrent's storage control one event and carries out its
    // decision: it clears libtorrent's error, applies the torrent's running
    // state once the control changed, and starts a release or reload.
    // Returns the effects, whose probe or minute check RetryStorage runs.
    Control::Effects Steer(Torrent& torrent, Control::Event const& event);
    // Runs one torrent's part of a pass over several torrents. A failure is
    // logged and ends only that part, so the other torrents still get theirs.
    void Isolate(std::string const& id, std::function<void()> const& work);
    // Each second: ends the releases that returned, and gives each torrent
    // with a failure its Due event, then runs the probes and minute checks
    // that the controls asked for, grouped per folder.
    void RetryStorage();
    // A torrent's probe or minute check, which RetryStorage groups per folder.
    struct Attempt
    {
        std::string torrentId;
        lt::torrent_handle handle;
        std::shared_ptr<Control::Job const> job;
    };
    // Gives a job's result to its torrent's control, which ignores the result
    // of a job that is no longer current, as after the handle was replaced.
    void Deliver(Attempt const& attempt, Control::Event const& event);
    void Probe(std::string const& folder, std::vector<Attempt> attempts);
    void CheckStopped(std::string const& folder, std::vector<Attempt> attempts);
    // The failed move's minute check of its final folder.
    void CheckFinalFolder(Attempt const& attempt);
    // Opens once a minute each root that holds a running torrent, each root
    // of the folders of file work that runs, and each root that file work
    // waits for, and keeps the roots whose probe has not returned.
    void ProbeRoots();
    // Visits the folder and torrent of each piece of file work that FileWork
    // does not list but that can hang on its root: a removed torrent's
    // folder, and every torrent a rename renames, at the folder of the file
    // it renames now. The root probes and the location notices read them
    // here, so both cover the same work.
    void EachUnlistedWork(std::function<void(std::string const& folder, std::string const& torrentId)> const& visit)
        const;
    // The reload's first step: the save of the question and of the skipped
    // priorities, which SaveQuestions makes at the end of the engine turn,
    // once for every torrent that reloads in it.
    void Reload(Torrent& torrent, std::shared_ptr<Control::Job const> job);
    void SaveQuestions();
    // Builds the torrent's parameters without the lost files' pieces,
    // releases its files and adds it again. A save that failed ends the
    // reload before this, as a failed reload.
    void Rebuild(Torrent& torrent, std::shared_ptr<Control::Job const> job);
    // The pieces that an add of `params` claims, or nothing when it claims
    // none, so there is nothing to judge.
    static std::optional<lt::typed_bitfield<lt::piece_index_t>> Claimed(lt::add_torrent_params const& params);
    // Starts each wanted look once the torrent's storage control has no job,
    // no reload is wanted and no file work uses the files. Part of the
    // maintenance pass.
    void ContinueLooks();
    // Gives what a look of `folder` found to the storage control, and to the
    // check, the answer and the hold that waited for it. Nothing when its
    // folder did not answer or its worker failed.
    void EndLook(std::string const& id, lt::torrent_handle const& handle, std::string const& folder,
        std::optional<std::vector<lt::file_index_t>> lost);
    // libtorrent judged the pieces that a held add claimed: it kept every
    // one, so the hold ends, or it discarded them and queued a check of
    // every file, which waits for a look judged by the kept pieces. An add
    // that did not claim them, as the restore of a torrent marked for
    // verification, waits for the look too. Part of the maintenance pass.
    void JudgeAdd(Torrent& torrent);
    // The records pass: on the torrent's drive worker, it takes the record of
    // each file that is complete, has its final name and has no record. A
    // pass is wanted after a file finishes, a check or a move ends, and at
    // the start. Part of the maintenance pass.
    void ContinueRecords();
    // Writes the records file of each torrent whose records changed, at most
    // every 30 seconds, and at once with `all`.
    void SaveRecords(bool all);
    std::filesystem::path RecordsFile(std::string const& id) const;
    // The files that hold data: those that `pieces` say hold some, as
    // HeldData counts them, and the files of the question.
    static std::set<lt::file_index_t> Holding(lt::torrent_info const& metadata,
        lt::typed_bitfield<lt::piece_index_t> const& pieces, std::vector<lt::download_priority_t> const& priorities,
        Facts::Question const& asked);
    // Which of `files` are proven at the folder and names of `params`. A
    // follow trusts a file's size and time alone, because its search found
    // exactly one folder that holds all of them.
    static std::set<lt::file_index_t> Prove(lt::add_torrent_params const& params,
        std::set<lt::file_index_t> const& files, Records const& records, bool follows);
    // Starts each wanted search for the files of a torrent's question once
    // its files are free; see Search. Part of the maintenance pass.
    void ContinueSearches();
    // What a search found: files of the question back in their place and
    // proven, or else the one other folder that holds every file that held
    // data, found by the files' IDs. When every such file left its place but
    // their IDs found no folder, `moved` gives their paths in the torrent, so
    // gozler may find the payload on another drive.
    struct Searched
    {
        std::vector<lt::file_index_t> back;
        std::optional<std::string> folder;
        std::map<lt::file_index_t, std::filesystem::path> moved;
    };
    static Searched SearchDrive(lt::torrent_handle const& handle, std::optional<lt::typed_bitfield<lt::piece_index_t>> kept,
        Facts::Question const& asked, Records const& records);
    // Ends the drive's part of a search: it asks gozler next, or settles.
    void EndSearch(std::string const& id, lt::torrent_handle const& handle, std::optional<Searched> searched);
    // Gives what a search found to the reload or to the follow, applies the
    // person's answer that waited for it, and ends the look commands.
    void Settle(Torrent& torrent, std::optional<Searched> const& searched);
    // Asks gozler for the moved files, and checks each folder it names on
    // that folder's drive worker.
    void Seek(Torrent& torrent, std::map<lt::file_index_t, std::filesystem::path> moved);
    // What gozler's part of a search found: the folders that hold every
    // moved file with its record's size and time, whether gozler still
    // builds an index, and the question and folder the search started from.
    struct Sought
    {
        std::uint64_t number = 0;
        std::string origin;
        std::vector<std::string> passed;
        bool building = false;
    };
    // The torrent follows when exactly one folder passed. A question or
    // folder that changed since the search started discards the result.
    void EndSeek(std::string const& id, Sought const& sought);
    // Ends a torrent's search for the look commands that wait for it, with
    // the folder it follows its files to.
    void EndLookouts(std::string const& id, std::optional<std::string> const& folder);
    // Answers the look commands that wait for the torrent as soon as its
    // files' IDs find the folder that its payload moved to on its drive. Open
    // waits only briefly for that answer, and the follow's own look, reload
    // and search take a maintenance pass each.
    void FindMoved(Torrent const& torrent);
    // Drops the pieces of `files` from the resume data, so the torrent
    // downloads those files again without checking the others.
    static void DropPieces(lt::add_torrent_params& params, std::vector<lt::file_index_t> const& files);
    static void DropPieces(lt::typed_bitfield<lt::piece_index_t>& pieces, lt::torrent_info const& metadata,
        std::vector<lt::file_index_t> const& files);
    // A torrent's new handle with its status, or, when libtorrent did not
    // add it, the parameters to add it from and the add's error.
    struct Replacement
    {
        lt::add_torrent_params params;
        lt::torrent_handle handle;
        lt::torrent_status status;
        lt::time_point statusAt{};
        lt::error_code error;
    };
    // On the torrent's worker: the parameters to add the torrent again from
    // its resume data, paused and outside libtorrent's queue, read before its
    // files are released. Throws once Exit has begun.
    lt::add_torrent_params PrepareReload(lt::torrent_handle const& handle, std::stop_token stop);
    // Removes the torrent from libtorrent and adds it again from
    // `replacement.params`. Runs on the engine thread, which owns the
    // handle, so no engine call sees the removed one.
    void ReloadStorage(lt::torrent_handle const& handle, Replacement& replacement);
    // The one handle swap: forgets the old handle and the state bound to it
    // (its status queries, its checkpoint, its check reads, release and turn,
    // and its cache write), installs the new handle or the parameters to add
    // it from, and only then ends the jobs on the old handle. Keeps
    // `replacement.params` when the add succeeded.
    void SwapHandle(Torrent& torrent, Replacement& replacement);
    // The worker of `kind` on `root`, a RootOf key.
    Store& Worker(WorkerKind kind, std::string const& root);
    Store& VolumeWorker(std::string const& folder);
    // The worker that chooses an addition's names on the folder's root, so
    // an addition never waits behind another torrent's work there, and a
    // root that does not answer holds only its own additions.
    Store& AdditionWorker(std::string const& folder);
    // The key of the drive or server that `folder` really is on, in
    // libtorrent's form (lt::storage_root_key of its RealPath). The volume
    // workers and the gates of file work use one per key, because a server
    // that hangs usually hangs all its shares, and libtorrent gets the key,
    // so a key here is the root whose disk threads serve the folder's
    // torrents.
    std::string RootOf(std::string const& folder) const;
    // The drive root or UNC share that holds `folder`, such as D:\ or
    // \\nas\media; empty for a relative path.
    static std::filesystem::path ShareRoot(std::filesystem::path const& folder);
    // The drive root or UNC share that `location` really is on, which a
    // notice about it names.
    std::optional<std::string> NoticeRoot(std::string const& location) const;
    // The storage root that libtorrent gets as `key` for `folder`.
    Torrent::StorageRoot StorageRootOf(std::string const& folder, std::string key) const;
    // The root that the torrent's location notice and root probe name: the
    // one its storage runs on, or, while it waits to be added, its folder's.
    std::string NoticeRootOf(Torrent const& torrent) const;
    std::string ProbeFolder(Torrent const& torrent) const;
    // A NoticeRoot in upper case, so one root has one key however it is
    // written.
    static std::string RootKey(std::filesystem::path const& root);
    // The key of the root probe and the location notice for `location`.
    std::string NoticeKey(std::string const& location) const;
    // The probe of the location's root has not returned, so whether the
    // root answers is not known yet.
    bool ProbePending(std::string const& location) const;
    // The probe of the location's root has not returned after noticeDelay,
    // so the root does not answer and its location notice shows.
    bool RootHangs(std::string const& location, std::chrono::steady_clock::time_point now) const;
    // `path` with the real path of the deepest folder in it that
    // `locations` knows, or `path` itself while none is known, so a folder
    // that is not looked up yet keeps the root its path names.
    std::string RealPath(std::string const& path) const;
    // Whether `locations` knows where `folder` really is. Queues its lookup
    // when it has none; ContinueLookups, which the maintenance pass runs,
    // sends it.
    bool Locate(std::string const& folder);
    // Looks up where each folder that the engine uses really is: the
    // torrents' folders, their moves' destinations, the folders of file work
    // and additions, and the settings' download folders. Each is looked up
    // again once a minute, so a link that now points elsewhere moves its
    // work. Part of the maintenance pass.
    void LocateFolders();
    // Gives libtorrent the RootOf key of each listed torrent's folder when it
    // differs from the storageRoot it last got, once the old root has
    // answered a probe since the change. Part of the maintenance pass.
    void Rekey();
    // Follows `walk` on the root of its path: each symbolic link, junction
    // and volume mount point on the way is replaced by its target, and a
    // subst or mapped drive letter by its folder or share. It reads each link
    // from the volume that holds it and never opens a link's target. It
    // returns when the path reaches another root, which that root's worker
    // follows further, so a volume that hangs holds only the lookups that
    // need it. A walk that returns on its own root has ended: at a network
    // path, at an entry it cannot read, or after the last link.
    static Location::Walk FollowLinks(Location::Walk walk);
    // Whether a folder's location answers, by libtorrent's rule, as file work
    // tests it on the folder's worker. The root probes judge a root by how
    // long its probe takes instead.
    static bool Reachable(std::filesystem::path const& folder);
    // The one rule for whether file work in `folders` waits for a root: runs
    // `work` unless a folder does not answer, and asks every folder again
    // after it, failed or not, because Windows reports the files of a root
    // that went away as files that are not there. Returns the folder that did
    // not answer, before or after the work, and otherwise rethrows the work's
    // failure. Blocks on the drives.
    static std::optional<std::string> Reach(std::vector<std::string> const& folders,
        std::function<void()> const& work);
    // The files that held downloaded data but are gone or shorter than that
    // data, as when they were deleted while their share was away, judged by
    // the handle's pieces or the `kept` ones. Blocks on the drive and on
    // libtorrent, so it runs on the drive's worker.
    static std::vector<lt::file_index_t> LostData(lt::torrent_handle const& handle,
        std::optional<lt::typed_bitfield<lt::piece_index_t>> const& kept = std::nullopt);
    // LostData from what `status` holds: its metadata, folder, names and
    // pieces. Blocks on the drive.
    static std::vector<lt::file_index_t> LostData(lt::torrent_status const& status,
        std::vector<lt::download_priority_t> const& priorities);
    // Whether storage work in `folder`, whose location answers, can succeed
    // now, tested without writing data: `file`, when it exists, opens with
    // the access the work needs, the folder otherwise accepts a new file, and
    // its drive has `needed` bytes free. Blocks on the drive.
    static bool Usable(std::filesystem::path const& folder, std::filesystem::path const& file, bool write,
        std::uint64_t needed);
    // The cause of work that failed because its folder's drive or share does
    // not answer: ERROR_DEV_NOT_EXIST, as TinyTorrent's libtorrent fork
    // reports it too.
    static lt::error_code Unreachable();
    // Throws Unreachable() when the folder's drive or share does not answer.
    static void CheckReachable(std::filesystem::path const& folder);
    std::future<void> ReleaseStorage(lt::torrent_handle const& handle);
    void ReleaseFiles(std::vector<lt::torrent_handle> const& handles);
    std::optional<std::vector<std::byte>> ReadPiece(lt::torrent_handle handle, lt::piece_index_t piece);
    static void SyncCall(lt::session& session, std::function<void()> work);
    // The names a worker chose for a torrent's files in `params`, and the names
    // the files had when it chose them.
    struct NameChoice
    {
        lt::add_torrent_params params;
        // The files whose name on disk differs from the prepared one, with
        // that name.
        std::vector<std::pair<lt::file_index_t, std::string>> renames;
        // What the preparation found as LostData does.
        std::vector<lt::file_index_t> lost;
    };
    // On the worker of the torrent's folder: releases its files, reads the
    // names libtorrent holds, and chooses the names `params` asks for, with the
    // renames that give them; the `kept` files keep their names, as
    // PrepareNames says. Blocks on the drive and on libtorrent.
    NameChoice ChooseNames(lt::torrent_handle const& handle, lt::add_torrent_params params, bool appendsSuffix,
        Layout layout, std::vector<lt::file_index_t> const& kept = {});
    // Whether a file named `actual` still carries the suffix of an unfinished
    // download of the file `name`.
    static bool IsUnfinished(std::string const& actual, std::string const& name);
    // Gives each file that is not found the unfinished name, apart from the
    // `kept` ones, sorted: lost files and files of the question keep theirs.
    static void PrepareNames(lt::add_torrent_params& params, bool appendsSuffix, Layout layout,
        std::vector<lt::file_index_t> const& kept = {});
    // The renames that give each file its prepared name. A worker finds
    // them, because comparing every path of a large torrent is slow.
    static std::vector<std::pair<lt::file_index_t, std::string>> Renames(lt::add_torrent_params const& prepared,
        lt::renamed_files const& current);
    // Returns whether any rename was requested.
    static bool ApplyNames(lt::torrent_handle const& handle,
        std::vector<std::pair<lt::file_index_t, std::string>> const& renames, std::set<lt::file_index_t>& pending);
    void ContinueNames();
    // Applies the names a worker chose for a torrent still preparing them.
    void ReceiveNames(std::string const& id, std::expected<NameChoice, StorageOutcome> choice);
    // Name preparation failed: it runs again after renameRetry, or when
    // storage recovery finds the folder answering.
    void FailNames(Torrent& torrent, StorageOutcome const& failure);
    void FinishNames(Torrent& torrent);
    void RecoverNames(Torrent& torrent);
    void QueryFiles();
    // The files that hold all their bytes under their unfinished name, or
    // nothing when `progress` misses files. The names worker finds them,
    // because comparing every path of a large torrent is slow.
    static std::optional<std::set<lt::file_index_t>> Completed(FileNames const& names,
        std::vector<std::int64_t> const& progress, Layout layout);
    void FinishFiles(Torrent& torrent, std::optional<lt::file_index_t> after = {});
    // Marks the torrent's finished file as downloaded from the internet, on
    // its drive's worker.
    void Mark(Torrent& torrent, lt::file_index_t index);
    // Marks the files in `waitingMarks` once the torrent can take the marks.
    // A file the torrent does not have is dropped.
    void MarkWaiting(Torrent& torrent);
    // The finished files of each listed torrent whose mark is not written
    // yet.
    std::map<std::string, std::set<lt::file_index_t>> UnwrittenMarks() const;
    void FinishDownload(Torrent& torrent);
    void ContinueRename(std::string const& root);
    void EndRename(std::string const& root);
    // The root of the rename that waits for libtorrent to rename the
    // torrent's file `index`, its current file.
    std::optional<std::string> Renaming(Torrent const& torrent, lt::file_index_t index) const;
    void On(lt::file_completed_alert const& alert);
    void On(lt::file_renamed_alert const& alert);
    void On(lt::file_rename_failed_alert const& alert);
    std::vector<std::string> Holders(std::shared_ptr<lt::torrent_info const> const& metadata,
        std::string const& destination) const;
    void SetIntent(std::vector<std::string> const& ids, Intent intent, std::function<void(Outcome)> completion,
        Requester requester);
    // Saves `change` to each listed torrent's facts, then applies them.
    void ChangeFacts(std::vector<std::string> const& ids, std::function<void(Facts&)> const& change,
        std::function<void(Outcome)> completion);
    // Makes skipped files Normal and keeps the others' priorities.
    struct Want
    {
    };
    using FileAction = std::variant<lt::download_priority_t, Want>;
    // A person's choice for the files its target names.
    struct FileChoice
    {
        Tree::Target target;
        FileAction action;
    };
    // A choice with the files its target covers, as the tree worker found
    // them.
    struct ResolvedChoice
    {
        std::vector<lt::file_index_t> files;
        FileAction action;

        lt::download_priority_t Apply(lt::download_priority_t current) const;
    };
    // An edit's changes: its file choices, in the order they apply, and its
    // tracker list.
    struct EditChoices
    {
        std::vector<FileChoice> files;
        std::optional<std::vector<lt::announce_entry>> trackers;
    };
    // Reads an edit's `changes`, or returns why they are refused.
    static std::expected<EditChoices, ErrorCode> ReadChoices(Json const& changes);
    // Finds the files of the file choices on the tree worker, then saves and
    // applies them. A file choice completes with the totals and the values of
    // the `loaded` folders that exist.
    void Edit(std::string const& torrentId, EditChoices choices, std::vector<std::string> loaded,
        std::function<void(Outcome, Json)> completion);
    void Edit(Preview& preview, EditChoices choices, std::vector<std::string> loaded,
        std::function<void(Outcome, Json)> completion);
    // Finds the files each choice covers on the tree worker.
    void Resolve(Listing listing, std::vector<FileChoice> choices,
        std::function<void(std::expected<std::vector<ResolvedChoice>, Outcome>)> completion);
    // `priorities` with `choices` applied in order, as Priorities checks
    // them.
    static std::optional<std::vector<lt::download_priority_t>> ApplyChoices(
        std::vector<ResolvedChoice> const& choices,
        std::vector<lt::download_priority_t> priorities, std::shared_ptr<lt::torrent_info const> const& metadata);
    // The totals and the values of the `loaded` folders, from the tree worker.
    void DescribeChoices(Listing listing, std::vector<std::string> loaded,
        std::function<void(Outcome, Json)> completion);
    void QueryPriorities(Torrent& torrent);

    static bool IsQueued(lt::queue_position_t position);
    void AwaitQueueStatus(Torrent& torrent);
    std::vector<std::string> CurrentQueue() const;
    void ApplyQueue();
    void Queue(std::vector<std::string> const& ids, QueueMove move, std::string const& before,
        std::function<void(Outcome)> completion);
    static std::vector<std::string> Reorder(std::vector<std::string> order,
        std::vector<std::string> const& ids, QueueMove move, std::string const& before);

    void WriteResume(std::string const& id, lt::add_torrent_params params,
        std::function<void(StorageOutcome)> completion);
    void CheckpointUnsaved();
    void SaveCheckpoint(Torrent& torrent, lt::add_torrent_params params);
    void FinishCheckpoint(Torrent& torrent);
    void QueryCompletions();
    void ObserveCompletion(Torrent& torrent, lt::torrent_status latest, lt::time_point at);
    void FailCheckpoint(Torrent& torrent, Problem problem);
    void On(lt::save_resume_data_alert& alert);
    void On(lt::save_resume_data_failed_alert const& alert);

    // Replaces the connection's subscription with display reads of `ids`,
    // whose observations `push` sends keyed by torrent.
    void Subscribe(std::string const& connectionId, std::int64_t context, TorrentView view,
        std::string const& section, std::vector<std::string> const& ids, std::optional<Loaded> const& loaded,
        Push const& push);
    // Display reads answer immediately and receive their missing detail later;
    // complete reads wait for the complete detail they need.
    void ReadDetail(Reader read);
    void CollectDetail(Reader read);
    // Queues the collection behind the other demanded ones and ahead of every
    // refresh, also when it already waits for its refresh.
    void Demand(std::string const& torrentId, Collection& collection);
    // Why libtorrent cannot answer the torrent's detail queries yet, if it cannot.
    std::optional<Json> Unreadable(Torrent const& torrent) const;
    // Replies `data` to the read. A Files read that names what the browser
    // holds gets those values from the tree worker, in order with its other
    // replies.
    void Respond(Torrent const& torrent, Reader const& read, Detail const& detail, Json data);
    // Asks libtorrent for that part of the torrent's detail, unless a query of
    // that kind is outstanding.
    void Query(Torrent& torrent, DetailKind kind);
    // Starts waiting collections while fewer than collectionLimit collect.
    void Admit();
    // Queries what the collection's reads lack, and answers those that lack nothing.
    void Collect(std::string const& torrentId);
    // Answers the collection's reads from its detail, asks again for what a
    // collecting one still lacks, and ends the collection or its collecting
    // when nothing holds or waits.
    void ContinueCollection(std::string const& torrentId, bool changed);
    // Answers the reads of the collections whose detail the alert batch changed.
    void PublishDetail();
    // Collects every held subscription again, at the window's refresh interval.
    void RefreshSubscriptions();
    // Makes the torrent's detail queried until now obsolete, so the window
    // never sees the torrent as it was before the change.
    void Invalidate(std::string const& torrentId);
    // Consumes the outstanding query and reports whether its answer is current.
    // Only a torrent that a read holds keeps a copy.
    bool Receive(lt::torrent_handle const& handle, DetailKind kind,
        std::function<void(Detail&)> const& store, std::function<void(Torrent&)> const& observe = {});
    // Answers each held read of the torrent, or of every torrent, with the
    // failure, and ends their collections.
    void FailReading(Json const& failure, std::optional<std::string> const& torrentId = std::nullopt);
    // Display release preserves actions awaiting complete detail; disconnect
    // drops both because their replies can no longer reach the client.
    void ReleaseReading(std::string const& connectionId, bool disconnected = false);
    // Ends the collections that no read holds, which makes room for waiting ones.
    void EndIdleCollections();
    void RecoverDetail(lt::alerts_dropped_alert const& alert);
    void On(lt::tracker_list_alert const& alert);
    void On(lt::peer_info_alert& alert);
    void On(lt::file_progress_alert const& alert);
    void On(lt::file_priorities_alert const& alert);
    void On(lt::piece_availability_alert const& alert);
    void On(lt::piece_info_alert const& alert);

    bool IsShuttingDown() const { return shutdownPhase != ShutdownPhase::Idle; }
    bool IsLoading() const { return startup == Startup::Settings || startup == Startup::Transfers; }
    void Shutdown(std::function<void(ShutdownEnd end)> report);
    // Cancels the moves, keeping what they placed, and stops the deletions,
    // so that the tasks Exit saves continue at the next start.
    void CancelFileWork();
    void StartFinalSave();
    // Saves the document as it stands during Exit and calls `saved` once it
    // is written; a failure fails the final save.
    void SaveDocument(std::function<void()> saved = nullptr);
    void FailFinalSave(std::optional<std::string> cause = std::nullopt);
    void ContinueShutdown();
    void Finish();

    // The disk work now, in its order: the work that waits for the person's
    // answer, the running moves, the checks and moves that wait for their
    // turn, and the Verifies that wait for their files, which it derives,
    // then the records of give-backs and deletions, which their owners give
    // it when the work starts and end when it ends.
    std::vector<Task> Tasks() const;
    // Saves the tasks when they changed since the last time, so that a
    // crash loses none. Part of the maintenance pass.
    void RecordTasks();
    // Saves in each move's marker the latest proof of its unfinished copy.
    // Returns whether it queued a save.
    bool RecordCopies();
    // Takes the work that the last end left unfinished, at start, and asks
    // for, continues or abandons it as the setting says. Work that the engine
    // continued without asking and that a crash cut off again is asked for,
    // because continuing it may crash the engine at every start.
    void Unfinished(std::vector<Task> tasks, bool continued);
    // The person's answer about the work that waits for it. Replies once the
    // answer is saved; the work then runs.
    void Answer(TaskAnswer answer, std::function<void(Outcome)> completion);
    // Keeps the tasks for the person's answer, without the torrents that are
    // gone, and holds their torrents until then.
    void Ask(std::vector<Task> tasks);
    // Takes the torrents' tasks of `kind`, or of both kinds, out of the work
    // that waits for the answer, because the person's own Move replaces
    // their moves and the removal replaces both.
    void Unask(std::vector<std::string> const& ids, std::optional<TaskKind> kind = std::nullopt);
    // Takes the torrents' tasks of `kind`, or of both kinds, out of `tasks`.
    static void DropTorrents(std::vector<Task>& tasks, std::vector<std::string> const& ids,
        std::optional<TaskKind> kind = std::nullopt);
    // The ids of the torrents whose move or check the tasks hold.
    static std::set<std::string> Holders(std::vector<Task> const& tasks);
    // Adds `id` to the move to `destination` among `tasks` from `first` on,
    // or adds that move.
    static void AddMove(std::vector<Task>& tasks, std::size_t first, std::string const& id,
        std::string const& destination, MoveMode mode);
    // Gives each move its turn, checks each torrent again, gives back the
    // files of removed torrents' moves and deletes the files, in the tasks'
    // order.
    void ContinueTasks(std::vector<Task> const& tasks);
    // Gives back what the moves placed at their destinations, stops the
    // checks with the check pending, and drops the deletions. Makes the one
    // save of the change it runs in, and calls `done` with its outcome.
    void AbandonTasks(std::vector<Task> const& tasks, std::function<void(Outcome)> done);
    // An abandoned move retains its marker until its files are back.
    void AbandonMove(Torrent& torrent);
    bool Abandoning(std::string const& id) const;
    std::optional<PathWork> PathWorkOf(std::string const& id) const;
    // Admits a queued return only once; Running spans its prerequisite save,
    // disk work and terminal marker save.
    void ContinueReturns();
    // Gives back what an interrupted move placed, and then clears its
    // marker. A give-back past Staged first saves that the torrent checks its
    // files.
    void StartReturn(std::list<Returning>::iterator running);
    // A listed return settles its marker; a removed return retains any
    // unfinished files and its Retry. Completion follows the current target.
    void EndReturn(std::list<Returning>::iterator running, GiveBackTry given);
    // Records in its job how a give-back's try ended, alike for both kinds
    // of give-back. A folder that did not answer waits for its root's probe
    // to open it. A failure while the roots answer gets one automatic retry,
    // which `retried` records, and then waits for the person.
    static GiveBackEnd EndTry(FileWork::Job& job, bool& retried, GiveBackTry const& given);
    // The person's Retry or Move tries the failed give-back of the torrent's
    // abandoned move again.
    void RetryGiveBack(std::string const& id);
    // Retry tries the failed give-backs of removed torrents again.
    void RetryGiveBacks();
    // Whether the give-back of the torrent's abandoned move waits for the
    // person's Retry.
    bool GiveBackFailed(std::string const& id) const;
    // Promotion retains the existing operation and its retry state.
    void AddGiveBack(Task::Return task);
    void RemoveReturn(Torrent const& torrent, std::optional<Task::Return> task);
    // The give-back of the torrent's move as its record holds it: the
    // torrent's own files at its marker's destination, paired with their
    // sources in the save folder, without the files that the move found
    // there, which are the person's own. Nothing for a staged move.
    std::optional<Task::Return> GiveBackOf(Torrent const& torrent) const;
    // `files` without the ones whose destination another listed torrent
    // uses, which the give-back leaves where they are.
    std::vector<Payload::File> Unshared(std::vector<Payload::File> files, std::string const& id) const;
    // The files that the torrent's give-back moves or deletes now.
    std::vector<Payload::File> Returned(Torrent const& torrent) const;
    // Gives back what a move placed at the first of `folders`, its
    // destination, into the second, the save folder: deletes each unfinished
    // copy and each complete copy beside its source, and renames back each
    // file whose source is gone. It decides each file from the disk, so it
    // continues where an earlier one stopped. Once `stop` is requested it
    // handles no further file. Counts each file in `done`. Returns the
    // folder that did not answer, by Reach's rule. Blocks on the drives.
    static std::expected<GivenBack, std::string> GiveBack(std::vector<Payload::File> const& files,
        std::vector<std::string> const& folders, std::stop_token stop, std::atomic<std::uint64_t>& done);
    // How many torrents' moves, checks and deletions wait for the answer;
    // null while nothing waits.
    Json AskedCounts() const;
    // The deletion of removed torrents' files that waits until libtorrent
    // can take the torrents. Other torrents' names say the files they keep;
    // while a torrent's names are unknown, it keeps the files under its
    // folders.
    Task::Deletion DeferredDeletion(std::vector<std::string> const& ids, DeletionMode mode) const;

    void Handle(lt::alert* alert);
    void On(lt::session_stats_alert const& alert);
    void On(lt::external_ip_alert const& alert);
    void On(lt::state_changed_alert const& alert);
    void On(lt::file_prio_alert const& alert);
    void On(lt::torrent_checked_alert const& alert);
    void On(lt::torrent_paused_alert const& alert);
    // Ends the torrent's check reads once a release of its files returns,
    // which waits for those reads, when the alert that ends them was lost.
    // RetryStorage polls the release.
    void AwaitCheckReads(Torrent& torrent);
    void On(lt::state_update_alert const& alert);
    void On(lt::cache_flushed_alert const& alert);
    void On(lt::torrent_conflict_alert const& alert);
    void On(lt::metadata_received_alert const& alert);
    void On(lt::torrent_error_alert const& alert);
    void On(lt::file_error_alert const& alert);
    void On(lt::alerts_dropped_alert const&);

private:
    // Starts the lookup of the location `key` from its folder;
    // ContinueLookups sends it to a worker.
    void LookUp(std::filesystem::path const& key);
    // Sends each lookup that waits to the lookup worker of its path's root,
    // as one batch per worker, and only to a worker without a batch, so no
    // worker's queue fills however many folders there are.
    void ContinueLookups();
    void PrepareMove(Move& moving);
    // The torrent's physical files whose path changes at `destination`.
    static std::vector<Payload::File> Relocated(std::string const& destination, Torrent const& torrent);
    void ReloadMove(Move& moving);
    void SaveMove(Move& moving);
    void FailMove(Move& moving, Problem problem);
    // A failed move to the final folder that left the files complete where
    // they were runs again by itself. A failed follow leaves the question,
    // which the person answers, so it shows no move error.
    void EndMove(Torrent& torrent, std::optional<Problem> problem, MoveCause cause);
    // Forced torrents' checks go first, each group by turn. A job takes its
    // turn when it joins the jobs, and a waiting check takes a new one when
    // the person forces it.
    static bool Before(Job const& left, Job const& right);
    // Gives `claim` each of `drives` that no earlier claim has.
    static void Reserve(Claims& claims, Drives const& drives, Claim const& claim);
    // The claim of another job on the first of `needed` that it uses. The
    // checks of the job's own torrents `ids` do not count, because a move
    // pauses them.
    static Claim const* Blocked(Drives const& needed, Claims const& claims, std::vector<std::string> const& ids);
    // Adds the storage root of each of the torrents `ids` to a check's
    // drives. libtorrent hashes the checks of one root on the same threads,
    // also when its folders lie on different disks, such as a volume mounted
    // in a folder, so two checks on one root never run together.
    void AddRoots(Drives& drives, std::vector<std::string> const& ids) const;

    SpeedHistory history;

    // Saves the resolved file choices and the trackers, and applies them: at
    // once, once the torrent's files are free, or at the add of a torrent
    // that waits for it.
    void CommitEdit(std::string const& id, std::vector<ResolvedChoice> const& choices,
        std::optional<std::vector<lt::announce_entry>> const& trackers, std::function<void(Outcome)> completion);
};
}
