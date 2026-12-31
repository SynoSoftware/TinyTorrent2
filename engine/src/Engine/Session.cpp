#include "Engine/State.h"
#include <objbase.h>
#include <libtorrent/hex.hpp>
#include <libtorrent/read_resume_data.hpp>
#include <libtorrent/session_params.hpp>
#include <libtorrent/settings_pack.hpp>
#include <libtorrent/fingerprint.hpp>
#include <algorithm>
#include <limits>
#include <stdexcept>
#include <tuple>
#include <utility>

namespace tt
{
namespace
{
constexpr auto statusInterval = std::chrono::seconds(1);
constexpr auto checkpointInterval = std::chrono::seconds(30);

constexpr std::pair<std::string_view, PauseReason> pauseReasons[] = {
    {"manual", PauseReason::Manual},
    {"schedule", PauseReason::Schedule},
    {"adapter", PauseReason::Adapter},
    {"connection_test", PauseReason::ConnectionTest}};

// Torrent::Hashes lists the torrent's own hashes first, so the first saved
// hash of each version is its own.
lt::info_hash_t SavedHashes(std::vector<std::string> const& hashes)
{
    lt::info_hash_t result;
    for (auto const& hash : hashes)
    {
        if (hash.size() == 40 && !result.has_v1())
        {
            lt::aux::from_hex(hash, result.v1.data());
        }
        else if (hash.size() == 64 && !result.has_v2())
        {
            lt::aux::from_hex(hash, result.v2.data());
        }
    }
    return result;
}
}

Engine::State::State(std::filesystem::path path, std::function<void()> wake) :
    directory(std::move(path)), store(wake), sources(wake), checks(wake), trees(wake), watching(wake),
    finder(wake, StoreQueue::Unlimited), wake(std::move(wake)), language(settings.language)
{
    // Without a saved document the engine starts from the default settings.
    Document defaults;
    defaults.settings = settings;
    store.Run([this, saved = std::move(defaults)]() mutable
    {
        std::filesystem::create_directories(directory);
        auto file = directory / L"settings.json";
        if (std::filesystem::exists(file))
        {
            saved.Read(Json::parse(Store::Read(file, Changes::fileLimit)));
        }
        return std::move(saved);
    }, [this](std::expected<Document, StorageOutcome> saved)
    {
        if (!saved)
        {
            startupError = saved.error().detail;
            startup = Startup::Failed;
            log.Write("startup", "", "storage_failed");
            PublishSnapshot();
            return;
        }
        settings = saved->settings;
        language = settings.language;
        startup = Startup::Transfers;
        PublishSnapshot();
        std::vector<std::string> ids;
        for (auto const& [id, facts] : saved->torrents)
            ids.push_back(id);
        // Queued only now, so the settings completion drains alone and the
        // desktop shows the splash before Start loads the transfers on the
        // same thread.
        struct Loaded
        {
            Resumes resumes;
            std::map<std::string, SavedRecords> records;
        };
        store.Run([this, ids = std::move(ids)]
        {
            Loaded loaded;
            for (auto const& id : ids)
            {
                try
                {
                    auto bytes = Store::Read(ResumeFile(id), resumeLimit);
                    lt::load_torrent_limits limits;
                    limits.max_decode_tokens = 2 * metadataTokens;
                    loaded.resumes[id] = lt::read_resume_data(lt::span<char const>(bytes.data(), bytes.size()), limits);
                }
                catch (std::exception const&)
                {
                    // Start adds this torrent again from its saved hashes.
                }
                try
                {
                    if (std::filesystem::exists(RecordsFile(id)))
                        loaded.records[id] = ReadRecords(Json::parse(Store::Read(RecordsFile(id), resumeLimit)));
                }
                catch (std::exception const&)
                {
                    // The records pass takes the finished files' records
                    // again; until then those files are checked, not proven.
                }
            }
            return loaded;
        }, [this, document = std::move(*saved)](std::expected<Loaded, StorageOutcome> loaded)
        {
            if (!loaded)
            {
                startupError = loaded.error().detail;
                startup = Startup::Failed;
                log.Write("startup", "", "storage_failed");
                PublishSnapshot();
                return;
            }
            Start(document, loaded->resumes, loaded->records);
        });
    });
}

std::string Engine::State::NewId()
{
    GUID guid;
    if (FAILED(CoCreateGuid(&guid)))
    {
        throw std::runtime_error("Cannot create identity");
    }
    wchar_t text[40];
    if (!StringFromGUID2(guid, text, static_cast<int>(std::size(text))))
    {
        throw std::runtime_error("Cannot create identity");
    }
    return Utf8(text);
}

bool Engine::State::Contains(std::vector<std::string> const& values, std::string const& value)
{
    return std::find(values.begin(), values.end(), value) != values.end();
}

void Engine::State::Start(Document const& saved, Resumes& resumes, std::map<std::string, SavedRecords>& records)
{
    launchPaused = settings.startsPaused;
    watchedSources = saved.watchedSources;
    previousTransfers = saved.transfers;
    savedTransfers = saved.transfers;
    lt::settings_pack pack;
    pack.set_str(lt::settings_pack::listen_interfaces, "");
    pack.set_bool(lt::settings_pack::enable_upnp, false);
    pack.set_bool(lt::settings_pack::enable_natpmp, false);
    pack.set_str(lt::settings_pack::user_agent, "TinyTorrent/" TT_VERSION);
    // The teardown at Exit waits this long for trackers to acknowledge the
    // stop, within Exit's 10 seconds.
    pack.set_int(lt::settings_pack::stop_tracker_timeout, 1);
    pack.set_str(lt::settings_pack::peer_fingerprint,
        lt::generate_fingerprint("TY", TT_VERSION_MAJOR, TT_VERSION_MINOR, TT_VERSION_BUILD));
    pack.set_str(lt::settings_pack::dht_bootstrap_nodes,
        "dht.libtorrent.org:25401,dht.transmissionbt.com:6881,router.bittorrent.com:6881");
    // Metadata from peers is read with the preview's limit, so a torrent that
    // the next start re-adds from its hashes is not refused for its size.
    pack.set_int(lt::settings_pack::metadata_token_limit, metadataTokens);
    pack.set_int(lt::settings_pack::alert_mask,
        lt::alert_category::error | lt::alert_category::storage | lt::alert_category::status |
        lt::alert_category::file_progress);
    session = std::make_unique<lt::session>(lt::session_params(pack));
    // ABI 100 leaves filter changes to us; retain libtorrent's initial class
    // assignments without reading them back during policy changes.
    peerClasses = session->get_peer_class_type_filter();
    if (wake)
    {
        session->set_alert_notify(wake);
    }
    RefreshPolicy();
    for (auto [id, facts] : saved.torrents)
    {
        lt::add_torrent_params params;
        std::optional<lt::typed_bitfield<lt::piece_index_t>> kept;
        auto found = resumes.find(id);
        // A record that lost its folder takes the one its resume file holds.
        if (facts.savePath.empty())
        {
            facts.savePath = found != resumes.end() && !found->second.save_path.empty() ?
                found->second.save_path : saved.settings.destination;
        }
        if (found != resumes.end())
        {
            params = std::move(found->second);
            // Version 0.9.9.4 and earlier saved the list of an unfinished
            // check without WriteResume's cut, so its last 8 pieces can hold
            // some that the check never read.
            if (params.ti && params.have_pieces.size() < params.ti->num_pieces())
                params.have_pieces.resize(std::max(params.have_pieces.size() - 8, 0));
            bool here = SameFolder(params.save_path, facts.savePath);
            if (facts.verifyFiles || !here)
            {
                // The look before the check judges by the pieces it clears,
                // which belong to this folder only.
                if (here)
                    kept = Claimed(params);
                params.have_pieces.clear();
                params.verified_pieces.clear();
                params.unfinished_pieces.clear();
                params.flags &= ~(lt::torrent_flags::seed_mode | lt::torrent_flags::no_verify_files);
            }
        }
        else
        {
            // Like a magnet link, the torrent fetches its metadata from peers
            // and then checks the files already on disk. Without saved hashes
            // it cannot come back, and only this log line keeps its identity.
            log.Write("startup", id, "resume_unreadable");
            params.info_hashes = SavedHashes(facts.hashes);
            if (!params.info_hashes.has_v1() && !params.info_hashes.has_v2())
            {
                continue;
            }
        }
        params.save_path = facts.savePath;
        if (!facts.Priorities().empty())
        {
            params.file_priorities = facts.Priorities();
        }
        // Piece priorities follow from the saved file priorities and
        // firstLast, so a resume file older than those choices cannot keep
        // first and last pieces raised.
        params.piece_priorities.clear();
        params.flags &= ~lt::torrent_flags::auto_managed;
        params.flags |= lt::torrent_flags::paused;
        params.flags |= lt::torrent_flags::duplicate_is_error;
        params.flags |= lt::torrent_flags::default_dont_download;
        if (!params.ti)
            std::fill(params.file_priorities.begin(), params.file_priorities.end(), lt::dont_download);
        Restore(id, facts, std::move(params));
        auto& torrent = torrents.at(id);
        torrent.kept = std::move(kept);
        // A torrent without records gets one pass for the files that finished
        // before the engine kept them, and so does one whose pass was due at
        // its last save; a pass opens every file without a record, so the
        // others skip it. The search looks for the question's files.
        auto known = records.find(id);
        if (known != records.end())
            torrent.records = std::move(known->second.records);
        if (torrent.records.empty() || known->second.pass)
            torrent.recording = PassPhase::Wanted;
        if (!torrent.facts.Asked().files.empty())
            torrent.search = PassPhase::Wanted;
    }
    // Sends the lookups of the folders that Restore asked for, once for all.
    locations.ContinueLookups();
    waitingMarks = saved.unmarked;
    for (auto& [id, torrent] : torrents)
    {
        MarkWaiting(torrent);
    }
    ContinueNames();
    queueOrder = saved.queueOrder;
    ApplyQueue();
    Unfinished(saved.tasks, saved.tasksContinued);
    // The saved document already holds these tasks, so an unchanged start
    // writes nothing. A start that continued them without asking must still
    // save that, so the next start asks instead.
    if (!tasksContinued)
    {
        recordedTasks = saved.tasks;
    }
    for (auto& [id, torrent] : torrents)
    {
        torrent.ApplyIntent();
    }
    startup = Startup::Ready;
    log.Write("startup", "", "ready");
    PublishSnapshot();
}

void Engine::State::Restore(std::string const& id, Facts facts, lt::add_torrent_params params)
{
    auto& torrent = torrents.try_emplace(id, id, [this](auto const& id) { return PathWorkOf(id); }).first->second;
    torrent.facts = std::move(facts);
    // An earlier version saved a magnet link's name as the link held it.
    NormaliseName(params.name);
    torrent.status.name = params.ti ? params.ti->name() : params.name;
    torrent.status.info_hashes = params.ti ? params.ti->info_hashes() : params.info_hashes;
    torrent.status.has_metadata = bool(params.ti);
    torrent.savedProgress = SavedProgress::Of(params);
    torrent.unsaved = false;
    torrent.WaitForAdd(std::move(params));
    // Asks for the folder's lookup, which Start sends with the others.
    locations.Locate(torrent.facts.savePath);
}

void Engine::State::RestorePending()
{
    // How many torrents have each hash, counted once a torrent needs it.
    // SharesIdentity reads every torrent, so only a torrent with a hash that
    // another one has asks it.
    std::map<std::string, int> holders;
    for (auto& [id, torrent] : torrents)
    {
        if (!torrent.waiting || torrent.waiting->refusal || Removing(torrent.status.info_hashes) ||
            !locations.Locate(torrent.facts.savePath))
        {
            continue;
        }
        if (holders.empty())
        {
            for (auto const& [otherId, other] : torrents)
            {
                for (auto const& hash : other.Hashes())
                    ++holders[hash];
            }
        }
        auto hashes = torrent.Hashes();
        bool shared = std::any_of(hashes.begin(), hashes.end(),
            [&holders](auto const& hash) { return holders.at(hash) > 1; });
        // It waits until the other torrent is removed.
        if (shared && SharesIdentity(torrent, true))
        {
            MarkConflict(torrent);
            continue;
        }
        // A give-back that runs moves the torrent's files, which libtorrent's
        // check at the add would read meanwhile.
        bool givingBack = std::any_of(returning.begin(), returning.end(), [&id](Returning const& running)
            { return running.TorrentId() == id && running.job->Phase() == JobPhase::Running; });
        // File work and additions hold the restores on their own roots.
        auto root = locations.RootOf(torrent.facts.savePath);
        if (givingBack || FilesBusy(root) || Adding(root))
        {
            continue;
        }
        AddRestored(id, torrent);
        torrent.ApplyIntent();
        MarkWaiting(torrent);
        queuePending = true;
    }
}

void Engine::State::AddRestored(std::string const& id, Torrent& torrent)
{
    auto& params = torrent.waiting->params;
    params.root_key = locations.RootOf(torrent.facts.savePath);
    lt::error_code error;
    auto handle = session->add_torrent(params, error);
    if (error == lt::errors::duplicate_torrent)
    {
        MarkConflict(torrent);
        return;
    }
    if (error)
    {
        // The torrent keeps its parameters and shows why libtorrent did not
        // add it, and the person's Retry adds it again.
        torrent.waiting->refusal = Problem::From(error);
        log.Write("startup", id, torrent.waiting->refusal->Code());
        return;
    }
    auto added = std::move(params);
    // The engine keeps the pieces the add claims and holds the torrent until
    // libtorrent has judged them; a restore that cleared them keeps those.
    if (auto claimed = Claimed(added))
        torrent.kept = std::move(claimed);
    Install(id, handle, torrent.facts, added);
    if (torrent.facts.trackers)
    {
        handle.replace_trackers(*torrent.facts.trackers);
    }
}

bool Engine::State::SharesIdentity(Torrent const& torrent, bool ahead) const
{
    auto values = torrent.Hashes();
    return std::any_of(torrents.begin(), torrents.end(), [&torrent, &values, ahead](auto const& entry)
    {
        auto const& [id, other] = entry;
        bool later = std::tie(other.facts.added, id) > std::tie(torrent.facts.added, torrent.torrentId);
        if (id == torrent.torrentId || (other.waiting && other.waiting->refusal) || (ahead && other.waiting && later))
            return false;
        return Overlaps(values, other.Hashes());
    });
}

void Engine::State::MarkConflict(Torrent& torrent)
{
    auto values = torrent.Hashes();
    for (auto& [id, other] : torrents)
    {
        if ((&other != &torrent && other.waiting) || !other.conflict.empty() || !Overlaps(values, other.Hashes()))
            continue;
        other.conflict = lt::errors::make_error_code(lt::errors::duplicate_torrent).message();
        other.ApplyIntent();
        log.Write("startup", id, "alias_conflict");
    }
}

std::filesystem::path Engine::State::ResumeFile(std::string const& id) const
{
    return directory / Wide(id + ".resume");
}

Json Engine::State::TransferTotals::ToJson() const
{
    return {{"downloaded", downloaded}, {"uploaded", uploaded}};
}

Engine::State::TransferTotals Engine::State::TotalTransfers() const
{
    auto maximum = (std::numeric_limits<std::int64_t>::max)();
    return {previousTransfers.downloaded + std::min(transferred.downloaded, maximum - previousTransfers.downloaded),
        previousTransfers.uploaded + std::min(transferred.uploaded, maximum - previousTransfers.uploaded)};
}

void Engine::State::SaveTransfers()
{
    if (transfersPending || TotalTransfers() == savedTransfers)
        return;
    transfersPending = true;
    if (!changes.Queue([this]
    {
        auto document = Saved();
        auto totals = document.transfers;
        changes.Commit(std::move(document), [this, totals](Outcome outcome)
        {
            transfersPending = false;
            if (!outcome.error)
                savedTransfers = totals;
            else
                FailFinalSave(outcome.detail);
        });
    }))
    {
        transfersPending = false;
        log.Write("checkpoint", "", "storage_overloaded");
        FailFinalSave();
    }
}

Json Engine::State::Document::ToJson() const
{
    Json list = Json::array();
    for (auto const& [id, facts] : torrents)
    {
        auto entry = facts.ToJson();
        entry["torrent_id"] = id;
        list.push_back(std::move(entry));
    }
    Json marks = Json::object();
    for (auto const& [id, files] : unmarked)
    {
        Json indices = Json::array();
        for (auto file : files)
        {
            indices.push_back(static_cast<int>(file));
        }
        marks[id] = std::move(indices);
    }
    return {{"format", format}, {"settings", settings.ToFile()}, {"torrents", std::move(list)},
        {"queue_order", queueOrder}, {"watched_sources", watchedSources}, {"transfers", transfers.ToJson()},
        {"tasks", SavedTasks()}, {"tasks_continued", tasksContinued}, {"unmarked_files", std::move(marks)}};
}

// Refuses a document of another format, which a save must not rewrite, or
// without a readable list of torrents, which a save would drop. Every other
// damaged value is repaired.
void Engine::State::Document::Read(Json const& saved)
{
    if (saved.at("format") != format)
    {
        throw std::runtime_error("Unsupported store format");
    }
    if (!saved.at("torrents").is_array())
    {
        throw std::runtime_error("Unreadable torrent list");
    }
    if (auto found = saved.find("settings"); found != saved.end())
    {
        settings.Read(*found);
    }
    if (auto found = saved.find("transfers"); found != saved.end() && found->is_object())
    {
        transfers.downloaded = ReadSaved(*found, "downloaded", std::int64_t(0));
        transfers.uploaded = ReadSaved(*found, "uploaded", std::int64_t(0));
    }
    if (auto found = saved.find("watched_sources"); found != saved.end() && found->is_object())
        for (auto const& [source, stamp] : found->items())
            if (watchedSources.size() < torrentLimit && IsAbsolute(source) && stamp.is_string())
                watchedSources.emplace(source, stamp.get<std::string>());
    for (auto const& entry : saved.at("torrents"))
    {
        // Without its identity a record cannot find its resume file, so it
        // comes back from its saved hashes under a new one.
        auto id = ReadSaved(entry, "torrent_id", std::string());
        torrents.emplace(id.empty() ? NewId() : id, Facts::Read(entry));
    }
    if (auto found = saved.find("queue_order"); found != saved.end() && found->is_array())
    {
        for (auto const& id : *found)
        {
            if (id.is_string())
            {
                queueOrder.push_back(id.get<std::string>());
            }
        }
    }
    tasksContinued = ReadSaved(saved, "tasks_continued", false);
    if (auto found = saved.find("tasks"); found != saved.end() && found->is_array())
    {
        for (auto const& entry : *found)
        {
            if (auto task = Task::Read(entry))
                tasks.push_back(std::move(*task));
        }
    }
    if (auto found = saved.find("unmarked_files"); found != saved.end() && found->is_object())
    {
        for (auto const& [id, files] : found->items())
        {
            if (!torrents.contains(id) || !files.is_array())
            {
                continue;
            }
            // A damaged index is dropped here, and one beyond the torrent's
            // files when its metadata is known.
            for (auto const& file : files)
            {
                if (auto index = Whole<int>(file))
                {
                    unmarked[id].insert(lt::file_index_t(*index));
                }
            }
        }
    }
}

// Choices change only after their commit succeeds; cumulative transfers also
// include the latest observed payload so a later settings save cannot erase it.
Engine::State::Document Engine::State::Saved() const
{
    return Saved(Tasks());
}

Engine::State::Document Engine::State::Saved(std::vector<Task> tasks) const
{
    Document document;
    document.settings = settings;
    document.transfers = TotalTransfers();
    document.watchedSources = watchedSources;
    for (auto const& [id, torrent] : torrents)
    {
        document.torrents.emplace(id, torrent.facts);
    }
    document.unmarked = UnwrittenMarks();
    document.queueOrder = queueOrder;
    std::erase_if(document.queueOrder, [&document](auto const& id) { return !document.torrents.contains(id); });
    document.tasks = std::move(tasks);
    // The save at Exit records that Exit, not a crash, cut the work off.
    document.tasksContinued = tasksContinued && !IsShuttingDown();
    return document;
}

void Engine::State::CommitFacts(std::vector<std::string> const& ids,
    std::function<void(std::string const& id, Facts& facts)> edit,
    std::function<void(Outcome outcome, std::vector<std::string> const& changed)> done,
    CommitScope scope)
{
    auto document = Saved();
    std::vector<std::string> changed;
    for (auto const& id : ids)
    {
        auto& facts = document.torrents.at(id);
        edit(id, facts);
        if (facts.ToJson() != torrents.at(id).facts.ToJson())
        {
            changed.push_back(id);
        }
    }
    if (changed.empty() && scope == CommitScope::Facts)
    {
        done({}, changed);
        return;
    }
    changes.Commit(std::move(document),
        [this, changed, edit = std::move(edit), done = std::move(done)](Outcome outcome)
    {
        if (!outcome.error)
        {
            for (auto const& id : changed)
            {
                edit(id, torrents.at(id).facts);
            }
        }
        done(std::move(outcome), changed);
    });
}

std::optional<std::string> Engine::State::FindDuplicate(lt::info_hash_t const& hashes, std::string const& excluded) const
{
    auto values = Hashes(hashes);
    for (auto const& [id, torrent] : torrents)
    {
        if (id != excluded && Overlaps(values, torrent.Hashes()))
        {
            return id;
        }
    }
    return std::nullopt;
}

bool Engine::State::Overlaps(std::vector<std::string> const& hashes, std::vector<std::string> const& others)
{
    return std::any_of(hashes.begin(), hashes.end(),
        [&others](std::string const& hash) { return Contains(others, hash); });
}

tt::Activity Engine::State::Activity() const
{
    tt::Activity activity;
    auto paused = Paused();
    for (auto const& [id, torrent] : torrents)
    {
        ++activity.torrentCount;
        activity.downloadRate += torrent.status.download_payload_rate;
        activity.uploadRate += torrent.status.upload_payload_rate;
        activity.hasIncoming |= torrent.status.has_incoming;
        if (torrent.Diagnose())
        {
            ++activity.errorCount;
        }
        auto status = torrent.Classify(paused.has_value());
        // A torrent whose move waits transfers until the move starts and the
        // engine holds it.
        if ((status == Status::Moving || status == Status::WaitingMove) &&
            !torrent.IsHeld(torrent.status.has_metadata))
        {
            status = torrent.ClassifyTransfer(paused.has_value());
        }
        switch (status)
        {
        case Status::Downloading:
            activity.downloading = true;
            ++activity.activeCount;
            break;
        case Status::Seeding:
        case Status::FilesMissing:
            activity.seeding = true;
            ++activity.activeCount;
            break;
        case Status::Metadata:
        case Status::Checking:
            ++activity.activeCount;
            break;
        case Status::Queued:
        case Status::WaitingCheck:
            ++activity.queuedCount;
            break;
        case Status::Error:
        case Status::Paused:
        case Status::Stopped:
        case Status::AllPaused:
        case Status::Moving:
        case Status::WaitingMove:
            break;
        }
    }
    activity.downloading = activity.downloading && !IsShuttingDown();
    activity.seeding = activity.seeding && !IsShuttingDown();
    activity.paused = paused.has_value();
    activity.pausedByChoice = paused == PauseReason::Manual || paused == PauseReason::Schedule;
    if (IsAdapterMissing())
        activity.missingAdapter = settings.networkAdapter;
    for (auto const& entry : Settings::Switches())
    {
        if (entry.word && settings.*entry.field)
        {
            activity.toasts.insert(entry.setting);
        }
    }
    activity.preventsSleep = settings.preventsSleep;
    activity.preventsSleepSeeding = settings.preventsSleepSeeding;
    activity.reportedPrograms = settings.reportedPrograms;
    activity.confirmsExit = settings.confirmsExit;
    activity.theme = settings.theme;
    return activity;
}

Json Engine::State::Snapshot()
{
    // The accepted order, because libtorrent's status reports a queue move
    // only after its next update, and the list would show the old order.
    std::map<std::string, int> queue;
    int position = 0;
    for (auto const& id : CurrentQueue())
    {
        queue[id] = position++;
    }
    auto paused = Paused();
    Waits waits{.inUse = DrivesInUse()};
    bool waiting = false;
    Json rows = Json::array();
    for (auto const& [id, torrent] : torrents)
    {
        auto queued = queue.find(id);
        auto status = torrent.Classify(paused.has_value());
        DriveWait wait;
        if (status == Status::WaitingCheck || status == Status::WaitingMove)
        {
            if (!std::exchange(waiting, true))
            {
                waits.stalled = StalledChecks();
                for (auto& job : WaitingMoves())
                    waits.moves.emplace(job.turn, std::move(job.ids));
            }
            wait = WaitOf(torrent, status, waits);
        }
        rows.push_back(torrent.Row(status, queued == queue.end() ? -1 : queued->second,
            MoveProgress(torrent), wait, OffersRetry(torrent)));
    }
    auto current = settings.ToJson();
    current["language"] = language;
    auto activity = Activity();
    auto mode = CurrentLimits();
    auto caps = settings.Caps(mode);
    auto origin = !settings.scheduleEnabled ? "manual" : limitOverride ? "override" : "schedule";
    // Paused puts a pause that Resume all lifts first, so "adapter" means that
    // only the missing adapter pauses transfers and the window offers Settings
    // instead.
    auto pause = paused ? Word(pauseReasons, *paused) : std::string_view();
    std::optional<double> moveRate;
    std::optional<double> moveCheckRate;
    for (auto const& moving : moves)
    {
        moveRate = moveRate.value_or(0) + moving.rate;
        moveCheckRate = moveCheckRate.value_or(0) + moving.checkRate;
    }
    return {{"session_id", sessionId}, {"sequence", ++snapshotSequence},
        {"torrents", std::move(rows)}, {"settings", std::move(current)},
        {"language_saved", language == settings.language},
        {"download_rate", activity.downloadRate}, {"upload_rate", activity.uploadRate},
        {"move_rate", moveRate ? Json(*moveRate) : Json()},
        {"move_check_rate", moveCheckRate ? Json(*moveCheckRate) : Json()},
        {"check_rate", checkRate ? Json(*checkRate) : Json()},
        {"transfers", {{"session", transferred.ToJson()}, {"all_time", TotalTransfers().ToJson()}}},
        {"session_paused", paused.has_value()},
        {"connection_test", ConnectionTestSnapshot()},
        {"limits", {{"origin", origin}, {"mode", Settings::Name(mode)},
            {"download", caps.download}, {"upload", caps.upload}, {"pause", pause}}},
        {"missing_adapter", activity.missingAdapter.value_or("")},
        {"has_incoming", activity.hasIncoming},
        {"external_ipv4", IsAdapterMissing() ? "" : externalIpv4},
        {"external_ipv6", IsAdapterMissing() ? "" : externalIpv6},
        {"proxy", proxyOutcome ? Json(std::string(Name(*proxyOutcome))) : Json()},
        {"proxy_check", !requestedCheck ? Json() : Json{{"check_id", requestedCheck->checkId},
            {"outcome", requestedCheck->result ? Json(std::string(Name(requestedCheck->result->outcome))) : Json()},
            {"milliseconds", requestedCheck->result ? Json(requestedCheck->result->elapsed.count()) : Json()}}},
        {"shutting_down", IsShuttingDown()}, {"loading", IsLoading()}, {"storage_failed", startup == Startup::Failed},
        {"startup_error", startupError}, {"unfinished_tasks", AskedCounts()}};
}

Torrent* Engine::State::Find(lt::torrent_handle const& handle)
{
    auto found = handles.find(handle);
    return found == handles.end() ? nullptr : found->second;
}

Torrent& Engine::State::Working(std::string const& id)
{
    return const_cast<Torrent&>(std::as_const(*this).Working(id));
}

Torrent const& Engine::State::Working(std::string const& id) const
{
    if (auto torrent = FindWorking(id))
        return *torrent;
    throw std::out_of_range("No torrent " + id);
}

Torrent* Engine::State::FindWorking(std::string const& id)
{
    return const_cast<Torrent*>(std::as_const(*this).FindWorking(id));
}

Torrent const* Engine::State::FindWorking(std::string const& id) const
{
    if (auto found = torrents.find(id); found != torrents.end())
        return &found->second;
    auto removal = removed.find(id);
    return removal == removed.end() ? nullptr : &removal->second.torrent;
}

Torrent* Engine::State::FindWorking(lt::torrent_handle const& handle)
{
    if (auto torrent = Find(handle))
        return torrent;
    for (auto& [id, removal] : removed)
    {
        if (removal.torrent.handle == handle)
            return &removal.torrent;
    }
    return nullptr;
}

Torrent& Engine::State::Install(std::string const& id, lt::torrent_handle handle, Facts facts,
    lt::add_torrent_params const& params)
{
    ApplyPolicy(handle);
    // A torrent that waited to be added again keeps the engine's own state
    // about it, such as its storage control, its speed history and its last
    // move's failure. What described the add that failed goes: the add
    // succeeded, so no alias identity conflicts with it.
    auto& torrent = torrents.try_emplace(id, id, [this](auto const& id) { return PathWorkOf(id); }).first->second;
    torrent.Attach(handle, StorageRootOf(params.save_path, params.root_key));
    torrent.facts = std::move(facts);
    torrent.conflict.clear();
    torrent.status = {};
    torrent.statusAt = {};
    torrent.diskError.clear();
    torrent.unsaved = true;
    torrent.history.Configure(settings.recentInterval, settings.historyInterval);
    torrent.comment = params.comment;
    torrent.creator = params.created_by;
    torrent.created = params.creation_date;
    if (params.ti)
    {
        torrent.names = FileNames{params.ti, {}};
        torrent.names->mappings.import_filenames(params.ti->layout(), params.renamed_files);
    }
    std::uint8_t tier = 0;
    auto nextTier = params.tracker_tiers.begin();
    for (auto const& url : params.trackers)
    {
        if (url.empty())
            continue;
        if (nextTier != params.tracker_tiers.end())
            tier = static_cast<std::uint8_t>(*nextTier++);
        if (std::any_of(torrent.sourceTrackers.begin(), torrent.sourceTrackers.end(),
            [&url](auto const& tracker) { return tracker.url == url; }))
            continue;
        torrent.sourceTrackers.emplace_back(url);
        torrent.sourceTrackers.back().tier = tier;
    }
    torrent.status.handle = handle;
    torrent.status.name = params.ti ? params.ti->name() : params.name;
    torrent.status.info_hashes = params.ti ? params.ti->info_hashes() : params.info_hashes;
    torrent.status.has_metadata = bool(params.ti);
    torrent.status.state = params.ti ? lt::torrent_status::checking_resume_data : lt::torrent_status::downloading_metadata;
    torrent.status.flags = params.flags;
    torrent.status.queue_position = lt::queue_position_t{-1};
    torrent.status.all_time_download = params.total_downloaded;
    torrent.status.all_time_upload = params.total_uploaded;
    torrent.namePhase = NamePhase::Pending;
    torrent.savedUploaded = params.total_uploaded;
    torrent.savedProgress = SavedProgress::Of(params);
    torrent.filesPending = true;
    handles.emplace(handle, &torrent);
    statusPending = true;
    return torrent;
}

void Engine::State::Notify(ToastKind kind, Torrent const& torrent, std::string detail, std::string code)
{
    Notify(kind, torrent.Name(), std::move(detail), torrent.torrentId, std::move(code));
}

void Engine::State::Notify(ToastKind kind, std::string name, std::string detail, std::string torrentId,
    std::string code, std::string folder)
{
    Notify({.kind = kind, .name = std::move(name), .detail = std::move(detail), .code = std::move(code),
        .torrentId = std::move(torrentId), .folder = std::move(folder)});
}

void Engine::State::Notify(Toast toast)
{
    log.Write("notification", toast.torrentId, ToString(toast.kind));
    if (toast.condition)
    {
        auto key = toast.condition->key;
        auto pending = problemChanges.find(key);
        if (pending != problemChanges.end() && pending->second.condition->change == ProblemChange::Raised)
        {
            if (toast.condition->change == ProblemChange::Resolved)
            {
                problemChanges.erase(pending);
                return;
            }
            toast.condition->change = ProblemChange::Raised;
        }
        problemChanges.insert_or_assign(key, std::move(toast));
        return;
    }
    if (toasts.size() == Toast::limit)
    {
        toasts.erase(toasts.begin());
    }
    toasts.push_back(std::move(toast));
}

void Engine::State::RecordHashes(Torrent& torrent, lt::info_hash_t const& hashes)
{
    torrent.status.info_hashes = hashes;
    RecordHashes(torrent);
}

// Saves every hash the torrent is known by, so that a later addition of
// the same content is found as a duplicate.
void Engine::State::RecordHashes(Torrent& torrent)
{
    auto id = torrent.torrentId;
    auto hashes = torrent.Hashes();
    if (torrent.facts.hashes == hashes)
    {
        torrent.hashError.reset();
        return;
    }
    if (!changes.Queue([this, id, hashes = std::move(hashes)]
    {
        if (!torrents.contains(id))
        {
            return;
        }
        CommitFacts({id}, [hashes](std::string const&, Facts& facts) { facts.hashes = hashes; },
            [this, id](Outcome outcome, auto const&)
        {
            auto& torrent = torrents.at(id);
            if (!outcome.error)
            {
                torrent.hashError.reset();
            }
            else
            {
                if (outcome.error == ErrorCode::Overloaded)
                    log.Write("busy", id, "hashes");
                torrent.hashError = Problem::From(outcome, ProblemKind::StorageFailed);
                FailFinalSave(outcome.detail);
            }
        });
    }))
    {
        log.Write("busy", id, "hashes");
        torrent.hashError = Problem{ProblemKind::StorageOverloaded};
        FailFinalSave();
    }
}

Engine::State::~State()
{
    sources.Abandon();
    locations.Abandon();
    {
        std::lock_guard lock(checkGate);
        checkStop.request_stop();
    }
    if (connectionTest)
        connectionTest->stop.request_stop();
    checks.Abandon();
    trees.Abandon();
    watching.Abandon();
    finder.Abandon();
}

void Engine::State::Tick()
{
    // One completion or alert that throws ends only its own step; the rest
    // of the batch still runs.
    auto failed = [this](std::exception const& error) { log.Write("engine", "", error.what()); };
    store.Drain(failed);
    // A completion can end its job, which releases the job's worker, so the
    // drain keeps every worker until it has finished.
    std::vector<std::shared_ptr<Store>> workers;
    fileWork.Each([&workers](FileWork::Job const& job)
    {
        if (job.worker)
            workers.push_back(job.worker);
    });
    for (auto const& worker : workers)
        worker->Drain(failed);
    locations.Drain(failed);
    sources.Drain(failed);
    checks.Drain(failed);
    trees.Drain(failed);
    watching.Drain(failed);
    finder.Drain(failed);
    if (session)
    {
        std::vector<lt::alert*> alerts;
        session->pop_alerts(&alerts);
        for (auto* alert : alerts)
        {
            try
            {
                Handle(alert);
            }
            catch (std::exception const& error)
            {
                failed(error);
            }
        }
        if (!alerts.empty())
            PublishDetail();
        std::vector<std::string> renaming;
        for (auto const& [root, rename] : renames)
            renaming.push_back(root);
        for (auto const& root : renaming)
            ContinueRename(root);
        ContinueDeletion();
        RemoveDeferred();
        if (!IsShuttingDown())
        {
            Maintain();
        }
        QueryCompletions();
        QueryFiles();
        SaveQuestions();
        UpdateProblems();
        if (queuePending)
            ApplyQueue();
        if (statusPending)
            RequestStatus();
    }
    if (IsShuttingDown())
    {
        ContinueShutdown();
    }
    log.Flush();
}

void Engine::State::SampleChecks(std::chrono::steady_clock::duration elapsed)
{
    // While libtorrent checks the files, a torrent's progress is the share of
    // its bytes checked. A check counts from its second sample, so a torrent
    // that starts checking does not add the bytes it checked before. A paused
    // torrent keeps the checking state but checks nothing: it is stopped,
    // waits for its drive, or every transfer is paused. A check that continues
    // after a start reports 0 until it has read a piece, so 0 is no sample.
    std::optional<double> rate;
    auto seconds = std::chrono::duration<double>(elapsed).count();
    bool sessionPaused = Paused().has_value();
    for (auto& [id, torrent] : torrents)
    {
        if (sessionPaused || torrent.status.state != lt::torrent_status::checking_files ||
            (torrent.status.flags & lt::torrent_flags::paused))
        {
            torrent.checked.reset();
            continue;
        }
        auto checked = static_cast<std::uint64_t>(torrent.status.total) *
            static_cast<std::uint64_t>(torrent.status.progress_ppm) / 1'000'000;
        auto previous = std::exchange(torrent.checked, checked ? std::optional(checked) : std::nullopt);
        auto bytes = previous && checked > *previous ? checked - *previous : 0;
        rate = rate.value_or(0) + double(bytes) / seconds;
    }
    checkRate = rate;
}

void Engine::State::Maintain()
{
    auto now = std::chrono::steady_clock::now();
    if (now - statusAt >= statusInterval)
    {
        SampleMoves(now - statusAt);
        SampleChecks(now - statusAt);
        statusAt = now;
        session->post_session_stats();
        if (SuspendsForConnectionTest() ||
            (connectionTest && connectionTest->phase == ConnectionPhase::Restoring))
            snapshotPending = true;
        MaintainConnectionTest();
        LocateFolders();
        Rekey();
        RestorePending();
        ContinueAdditions();
        ContinueDestinationChecks();
        WatchFolder();
        RefreshPolicy();
        RetryStorage();
        ContinueLooks();
        ContinueSearches();
        ContinueRecords();
        ProbeRoots();
        LimitSeeds();
        auto time = std::chrono::system_clock::to_time_t(std::chrono::system_clock::now());
        ContinueNames();
        ContinueReturns();
        StopStalledJobs();
        AssignDrives();
        std::int64_t downloadRate = 0;
        std::int64_t uploadRate = 0;
        for (auto& [id, torrent] : torrents)
        {
            downloadRate += torrent.status.download_payload_rate;
            uploadRate += torrent.status.upload_payload_rate;
            torrent.history.Sample(time, double(torrent.status.download_payload_rate),
                double(torrent.status.upload_payload_rate));
            Isolate(id, [this, &torrent]
            {
                QueryPriorities(torrent);
                JudgeAdd(torrent);
                ApplyWaiting(torrent);
                FinishFiles(torrent);
                FinishDownload(torrent);
            });
        }
        history.Sample(time, double(downloadRate), double(uploadRate));
        RecordCopies();
        RecordTasks();
        RequestStatus(false);
    }
    ContinueWatching();
    if (now - checkpointAt >= checkpointInterval)
    {
        checkpointAt = now;
        SaveTransfers();
        SaveRecords(false);
        for (auto& [id, torrent] : torrents)
        {
            torrent.unsaved |= torrent.IsChanged();
            if (torrent.hashError)
            {
                RecordHashes(torrent);
            }
        }
    }
    CheckpointUnsaved();
}

void Engine::State::PublishSnapshot()
{
    if (snapshotSubscribers.empty())
        return;
    auto message = Success(Snapshot());
    message["type"] = "snapshot";
    // The last subscriber, usually the only one, takes the message itself
    // instead of a copy of every torrent's row.
    for (auto subscriber = snapshotSubscribers.begin(); subscriber != snapshotSubscribers.end(); ++subscriber)
    {
        auto const& push = subscriber->second;
        if (std::next(subscriber) == snapshotSubscribers.end())
            push.replace("snapshot", std::move(message));
        else
            push.replace("snapshot", message);
    }
}

void Engine::State::RequestStatus(bool immediate)
{
    snapshotPending |= immediate || statusPending;
    if (immediate)
        // An outstanding answer may predate this command, so query once more.
        statusPending = true;
    if (!session || statusOutstanding)
        return;
    statusOutstanding = true;
    statusPending = false;
    session->post_torrent_updates(routineQuery);
}
}
