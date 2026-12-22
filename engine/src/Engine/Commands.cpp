#include "Engine/State.h"
#include <algorithm>

namespace tt
{
namespace
{
struct CommandEntry
{
    std::string_view name;
    Command command;
    Publication publication;
};

constexpr CommandEntry commands[] = {
    {"snapshot", Command::Snapshot, Publication::None},
    {"settings", Command::Settings, Publication::Operation},
    {"reset_settings", Command::ResetSettings, Publication::Operation},
    {"session_pause", Command::SessionPause, Publication::Operation},
    {"preview", Command::Preview, Publication::None},
    {"preview_detail", Command::PreviewDetail, Publication::None},
    {"cancel_preview", Command::CancelPreview, Publication::None},
    {"add", Command::Add, Publication::Execute},
    {"merge_trackers", Command::MergeTrackers, Publication::Execute},
    {"torrent", Command::Torrent, Publication::None},
    {"subscribe", Command::Subscribe, Publication::None},
    {"files", Command::Files, Publication::None},
    {"tree", Command::Tree, Publication::None},
    {"edit", Command::Edit, Publication::Execute},
    {"reannounce", Command::Reannounce, Publication::Execute},
    {"history", Command::History, Publication::None},
    {"pause", Command::Pause, Publication::Execute},
    {"resume", Command::Resume, Publication::Execute},
    {"force", Command::Force, Publication::Execute},
    {"verify", Command::Verify, Publication::Execute},
    {"retry", Command::Retry, Publication::Execute},
    {"remove", Command::Remove, Publication::Execute},
    {"file_scope", Command::FileScope, Publication::None},
    {"deletion_preview", Command::DeletionPreview, Publication::None},
    {"check_destination", Command::CheckDestination, Publication::None},
    {"move", Command::Move, Publication::Execute},
    {"redownload", Command::Redownload, Publication::Execute},
    {"delete_files", Command::DeleteFiles, Publication::Execute},
    {"queue", Command::Queue, Publication::Execute},
    {"piece_order", Command::PieceOrder, Publication::Execute},
    {"speed_limit", Command::SpeedLimit, Publication::Execute},
    {"check_proxy", Command::CheckProxy, Publication::Execute},
    {"connection_test", Command::ConnectionTest, Publication::Execute},
    {"turn_off", Command::TurnOff, Publication::Operation},
    {"unfinished_tasks", Command::UnfinishedTasks, Publication::Execute},
    {"answer_missing", Command::AnswerMissing, Publication::Execute},
    {"postpone_missing", Command::PostponeMissing, Publication::None},
    {"look", Command::Look, Publication::None}};

constexpr std::pair<std::string_view, MissingAnswer> missingAnswers[] = {
    {"redownload", MissingAnswer::Redownload},
    {"skip", MissingAnswer::Skip}};

constexpr std::pair<std::string_view, QueueMove> queueMoves[] = {
    {"up", QueueMove::Up},
    {"down", QueueMove::Down},
    {"top", QueueMove::Top},
    {"bottom", QueueMove::Bottom}};

constexpr std::pair<std::string_view, DeletionMode> deletionModes[] = {
    {"recycle", DeletionMode::Recycle},
    {"permanent", DeletionMode::Permanent},
    {"recycle_or_permanent", DeletionMode::RecycleOrPermanent}};

constexpr std::pair<std::string_view, TorrentView> views[] = {
    {"general", TorrentView::General},
    {"files", TorrentView::Files},
    {"peers", TorrentView::Peers},
    {"trackers", TorrentView::Trackers},
    {"pieces", TorrentView::Pieces}};

std::vector<std::string> TorrentIds(Json const& request)
{
    return request.at("torrent_ids").get<std::vector<std::string>>();
}

// What a `tree` request reads: exactly one of a folder, a query or a file
// index. Throws for anything else.
Tree::Target ReadTarget(Json const& request)
{
    if (request.contains("folder") + request.contains("query") + request.contains("index") != 1)
    {
        throw std::invalid_argument("A tree request reads one folder, query or file.");
    }
    if (request.contains("folder"))
    {
        return Tree::Folder{request.at("folder").get<std::string>()};
    }
    if (request.contains("index"))
    {
        return lt::file_index_t(request.at("index").get<int>());
    }
    return Search(request.at("query").get<std::string>());
}

// The folder paths a request names, at most as many as the browser holds.
std::vector<std::string> ReadPaths(Json const& request, char const* key)
{
    auto paths = request.value(key, std::vector<std::string>());
    if (paths.size() > fileWindow)
    {
        throw std::invalid_argument("A request names more folders than a browser holds.");
    }
    return paths;
}

// The completion of a command whose reply carries no data.
std::function<void(Outcome)> Acknowledge(Reply reply)
{
    return [reply = std::move(reply)](Outcome outcome)
    {
        reply(Response(outcome));
    };
}
}

// Why the engine refuses commands now: it is shutting down or starting, or
// startup failed.
std::optional<ErrorCode> Engine::State::Refusal() const
{
    if (IsShuttingDown())
    {
        return ErrorCode::ShuttingDown;
    }
    if (IsLoading())
    {
        return ErrorCode::Starting;
    }
    if (startup == Startup::Failed)
    {
        return ErrorCode::StorageFailed;
    }
    return std::nullopt;
}

// Reads each request into typed values; the operations it calls never see
// the request.
void Engine::State::Execute(Json const& request, std::string const& connectionId, Reply reply, Push push)
{
    auto name = request.at("command").get<std::string>();
    auto entry = std::ranges::find(commands, std::string_view(name), &CommandEntry::name);
    auto command = entry == std::end(commands) ? std::nullopt : std::optional(entry->command);
    if (command == Command::Snapshot)
    {
        if (request.value("subscribe", false))
            snapshotSubscribers[connectionId] = push;
        reply(Success(Snapshot()));
        RequestStatus();
        return;
    }
    if (auto refusal = Refusal())
    {
        reply(Failure(*refusal));
        return;
    }
    if (!command)
    {
        reply(Failure(ErrorCode::UnknownCommand));
        return;
    }
    if (entry->publication != Publication::None)
    {
        reply = [this, publication = entry->publication, reply = std::move(reply)](Json response)
        {
            if (response.at("ok").get<bool>())
            {
                if (publication == Publication::Execute)
                {
                    PublishSnapshot();
                    RequestStatus();
                }
                if (!snapshotSubscribers.empty())
                    response["data"]["snapshot_sequence"] = snapshotSequence;
            }
            reply(std::move(response));
        };
    }
    switch (*command)
    {
    case Command::Snapshot:
        // Answered above, even while shutting down or loading.
        break;
    case Command::Settings:
        Configure(request.at("changes"), [this, reply](Outcome outcome)
        {
            reply(Response(outcome, settings.ToJson()));
        });
        break;
    case Command::ResetSettings:
        ResetSettings([this, reply](Outcome outcome)
        {
            reply(Response(outcome, settings.ToJson()));
        });
        break;
    case Command::ConnectionTest:
    {
        auto action = request.at("action").get<std::string>();
        if (action == "start")
        {
            auto profile = request.value("profile", std::string("quick"));
            if ((profile != "quick" && profile != "longer") || !StartConnectionTest(connectionId, profile == "longer"))
            {
                reply(Failure(ErrorCode::InvalidRequest));
                break;
            }
        }
        else if (action == "cancel" || action == "release")
            ReleaseConnectionTest(connectionId, action == "cancel" ? ConnectionPhase::Cancelled : ConnectionPhase::Completed);
        else
        {
            reply(Failure(ErrorCode::InvalidRequest));
            break;
        }
        ++snapshotSequence;
        reply(Success(ConnectionTestSnapshot()));
        break;
    }
    case Command::CheckProxy:
    {
        // The proxy is read as the settings command reads it, so a proxy the
        // engine would refuse to save is refused here too.
        auto checked = settings.With(request.at("proxy"));
        if (!checked || checked->proxy.type == ProxyType::None || !checked->proxy.IsComplete())
        {
            reply(Failure(ErrorCode::InvalidRequest));
            return;
        }
        auto checkId = NewId();
        requestedCheck = RequestedCheck{checkId};
        CheckProxy(checked->proxy, [this, checkId](std::optional<ProxyCheck> check)
        {
            if (!requestedCheck || requestedCheck->checkId != checkId)
            {
                return;
            }
            if (check)
            {
                requestedCheck->result = check;
            }
            else
            {
                requestedCheck.reset();
            }
        });
        reply(Success({{"check_id", checkId}}));
        break;
    }
    case Command::SessionPause:
        PauseSession(request.at("paused").get<bool>(), Acknowledge(reply));
        break;
    case Command::UnfinishedTasks:
    {
        auto action = request.at("action").get<std::string>();
        if (action != "continue" && action != "abandon")
        {
            reply(Failure(ErrorCode::InvalidRequest));
            break;
        }
        Answer(action == "continue" ? TaskAnswer::Continue : TaskAnswer::Abandon, Acknowledge(reply));
        break;
    }
    case Command::AnswerMissing:
    {
        auto answer = Parse(missingAnswers, request.at("answer").get<std::string>());
        auto const& listed = request.at("torrents");
        if (!answer || !listed.is_array() || listed.size() > torrentLimit)
        {
            reply(Failure(ErrorCode::InvalidRequest));
            break;
        }
        // Each torrent carries the number of the question its dialog showed,
        // so the answer acts only on what the person saw; a count is no
        // identity. A torrent removed since then has nothing to answer.
        for (auto const& entry : listed)
        {
            auto found = torrents.find(entry.at("torrent_id").get<std::string>());
            if (found == torrents.end())
                continue;
            auto& torrent = found->second;
            auto const& asked = torrent.facts.Asked();
            if (asked.files.empty() || asked.number != entry.at("question").get<std::uint64_t>())
                continue;
            Torrent::Answer pending{*answer};
            for (auto const& [file, priority] : asked.files)
                pending.files.insert(file);
            torrent.answer = std::move(pending);
            // The person's answer does not wait for the minute that a search
            // waits for gozler's index.
            torrent.searchAt = {};
            Request(torrent.search);
            Invalidate(torrent.torrentId);
        }
        reply(Success());
        break;
    }
    case Command::PostponeMissing:
    {
        auto const& listed = request.at("torrents");
        if (!listed.is_array() || listed.size() > torrentLimit)
        {
            reply(Failure(ErrorCode::InvalidRequest));
            break;
        }
        std::map<std::string, std::uint64_t> shown;
        for (auto const& entry : listed)
            shown.emplace(entry.at("torrent_id").get<std::string>(), entry.at("question").get<std::uint64_t>());
        PostponeMissing(std::move(shown), Acknowledge(reply));
        break;
    }
    case Command::Look:
    {
        auto ids = TorrentIds(request);
        if (ids.empty() || ids.size() > torrentLimit)
        {
            reply(Failure(ErrorCode::InvalidTorrents));
            break;
        }
        // The reply waits for each torrent's look and the search after it,
        // or for FindMoved, and names the folder each torrent's files moved
        // to.
        auto lookout = std::make_shared<Lookout>(Lookout{.reply = reply});
        for (auto const& id : ids)
        {
            lookout->folders.emplace(id, std::nullopt);
            auto found = torrents.find(id);
            if (found == torrents.end())
                continue;
            auto& torrent = found->second;
            if (torrent.look == LookPhase::Idle || torrent.look == LookPhase::Looked)
                torrent.look = LookPhase::Wanted;
            torrent.lookAt = {};
            torrent.searchAt = {};
            Request(torrent.search);
            lookouts[id].push_back(lookout);
            ++lookout->pending;
            FindMoved(torrent);
        }
        if (lookout->pending == 0)
            lookout->Answer();
        break;
    }
    case Command::TurnOff:
    {
        auto word = request.at("switch").get<std::string>();
        std::vector<Setting> switches;
        if (word == "all")
        {
            switches = NotificationSettings();
        }
        else if (auto setting = FindSwitch(word))
        {
            switches.push_back(*setting);
        }
        else
        {
            reply(Failure(ErrorCode::InvalidRequest));
            break;
        }
        TurnOff(switches, Acknowledge(reply));
        break;
    }
    case Command::Preview:
        Inspect(request.at("source").get<std::string>(), connectionId,
            [this, destination = request.value("destination", ""), reply](Outcome outcome, Preview* preview)
        {
            if (outcome.error)
                reply(Response(outcome));
            else
                reply(Success(Describe(*preview, destination)));
        });
        break;
    case Command::PreviewDetail:
    {
        auto preview = FindPreview(request.at("preview_id").get<std::string>(), connectionId);
        if (!preview)
        {
            reply(Failure(ErrorCode::PreviewExpired));
            return;
        }
        UpdatePreview(*preview);
        reply(Success(Describe(*preview, request.value("destination", ""))));
        break;
    }
    case Command::CancelPreview:
    {
        auto id = request.at("preview_id").get<std::string>();
        Discard([&](Preview const& preview)
        {
            return preview.previewId == id && preview.connectionId == connectionId;
        });
        reply(Success());
        break;
    }
    case Command::Add:
    {
        auto preview = FindPreview(request.at("preview_id").get<std::string>(), connectionId);
        if (!preview)
        {
            reply(Failure(ErrorCode::PreviewExpired));
            return;
        }
        Addition::Choices choices;
        choices.destination = request.at("destination").get<std::string>();
        choices.intent = request.value("paused", !settings.startsDownload) ? Intent::Paused : Intent::Resumed;
        choices.sequential = request.value("sequential", false);
        choices.firstLast = request.value("first_last", false);
        choices.queueTop = request.value("queue_top", settings.queueTop);
        Add(*preview, std::move(choices), [reply](Outcome outcome, Added added)
        {
            reply(Response(outcome,
                {{"torrent_id", added.torrentId}, {"duplicate", added.kind == AdditionKind::Duplicate}}));
        });
        break;
    }
    case Command::MergeTrackers:
    {
        auto preview = FindPreview(request.at("preview_id").get<std::string>(), connectionId);
        if (!preview)
        {
            reply(Failure(ErrorCode::PreviewExpired));
            return;
        }
        MergeTrackers(*preview, request.at("torrent_id").get<std::string>(), Acknowledge(reply));
        break;
    }
    case Command::Torrent:
    {
        std::optional<TorrentView> view;
        if (request.contains("view"))
        {
            view = Parse(views, request.at("view").get<std::string>());
            if (!view)
            {
                reply(Failure(ErrorCode::InvalidRequest));
                return;
            }
        }
        Reader read{connectionId, request.at("torrent_id").get<std::string>(), view, reply};
        if (request.contains("folders") || request.contains("files"))
        {
            auto files = request.value("files", std::vector<int>());
            if (view != TorrentView::Files || files.size() > fileWindow)
            {
                reply(Failure(ErrorCode::InvalidRequest));
                return;
            }
            read.loaded = Loaded{ReadPaths(request, "folders"), {files.begin(), files.end()}};
        }
        ReadDetail(std::move(read));
        break;
    }
    case Command::Subscribe:
    {
        auto ids = TorrentIds(request);
        if (ids.empty())
        {
            ReleaseReading(connectionId);
            reply(Success());
            break;
        }
        auto section = request.at("section").get<std::string>();
        auto view = Parse(views, section);
        if (!view || !request.at("context").is_number_integer())
        {
            reply(Failure(ErrorCode::InvalidRequest));
            return;
        }
        std::optional<Loaded> loaded;
        if (request.contains("folders") || request.contains("files"))
        {
            auto files = request.value("files", std::vector<int>());
            if (view != TorrentView::Files || ids.size() != 1 || files.size() > fileWindow)
            {
                reply(Failure(ErrorCode::InvalidRequest));
                return;
            }
            loaded = Loaded{ReadPaths(request, "folders"), {files.begin(), files.end()}};
        }
        Subscribe(connectionId, request.at("context").get<std::int64_t>(), *view, section, ids, loaded, push);
        reply(Success());
        break;
    }
    case Command::Files:
    {
        auto offset = request.value("offset", 0);
        auto paths = request.value("paths", true);
        if (offset < 0)
        {
            reply(Failure(ErrorCode::InvalidRequest));
            return;
        }
        auto found = torrents.find(request.at("torrent_id").get<std::string>());
        if (found == torrents.end())
        {
            reply(Failure(ErrorCode::TorrentRemoved));
            return;
        }
        auto const& torrent = found->second;
        if (torrent.HeldByAlias())
        {
            reply(Failure(ErrorCode::AliasConflict, torrent.conflict));
            return;
        }
        if (auto page = torrent.DescribeFilePage(torrent.Metadata(), offset, paths))
        {
            reply(Success(std::move(*page)));
            break;
        }
        // libtorrent answers a query for the pieces on its own thread, which
        // the engine thread does not wait for.
        trees.Run([handle = torrent.handle] { return handle.status(lt::torrent_handle::query_pieces).pieces; },
            [this, id = torrent.torrentId, offset, paths, reply](
                std::expected<lt::typed_bitfield<lt::piece_index_t>, StorageOutcome> pieces)
        {
            auto found = torrents.find(id);
            if (found == torrents.end())
            {
                reply(Failure(ErrorCode::TorrentRemoved));
                return;
            }
            if (!pieces)
            {
                reply(Response(pieces.error().ToOutcome(ErrorCode::Overloaded)));
                return;
            }
            auto const& torrent = found->second;
            reply(Success(*torrent.DescribeFilePage(torrent.Metadata(), offset, paths, *pieces)));
        });
        break;
    }
    case Command::Tree:
    {
        if (request.contains("preview_id") == request.contains("torrent_id"))
        {
            reply(Failure(ErrorCode::InvalidRequest));
            return;
        }
        auto target = ReadTarget(request);
        // A read of files whose edit is in flight lists that edit's choices.
        auto read = [this, request, connectionId, target = std::move(target), reply]
        {
            AnswerTree(request, connectionId, target, reply);
        };
        if (auto found = editing.find(EditedId(request)); found != editing.end())
        {
            found->second.reads.push_back(std::move(read));
            break;
        }
        read();
        break;
    }
    case Command::Edit:
    {
        if (request.contains("preview_id") == request.contains("torrent_id"))
        {
            reply(Failure(ErrorCode::InvalidRequest));
            return;
        }
        auto choices = ReadChoices(request.at("changes"));
        if (!choices)
        {
            reply(Failure(choices.error()));
            return;
        }
        auto loaded = ReadPaths(request, "loaded");
        auto id = EditedId(request);
        ++editing[id].edits;
        auto finish = [this, reply, id](Outcome outcome, Json data)
        {
            reply(Response(outcome, std::move(data)));
            EndEdit(id);
        };
        if (request.contains("preview_id"))
        {
            auto preview = FindPreview(request.at("preview_id").get<std::string>(), connectionId);
            if (!preview)
            {
                finish({ErrorCode::PreviewExpired}, {});
                return;
            }
            Edit(*preview, std::move(*choices), std::move(loaded), finish);
            break;
        }
        Edit(request.at("torrent_id").get<std::string>(), std::move(*choices), std::move(loaded), finish);
        break;
    }
    case Command::Reannounce:
        Act({request.at("torrent_id").get<std::string>()}, Acknowledge(reply), [this](auto const& ids, auto done)
        {
            auto const& torrent = torrents.at(ids.front());
            if (torrent.HeldByAlias())
            {
                done({ErrorCode::AliasConflict, torrent.conflict});
                return;
            }
            // libtorrent announces a torrent that it adds, so one that waits
            // for its add announces then.
            if (torrent.waiting)
            {
                done({});
                return;
            }
            torrent.handle.force_reannounce();
            done({});
        });
        break;
    case Command::History:
    {
        auto range = request.at("range").get<std::string>();
        if ((range != "five_minutes" && range != "day") ||
            (request.contains("torrent_id") && request.contains("torrent_ids")))
        {
            reply(Failure(ErrorCode::InvalidRequest));
            return;
        }
        auto const* history = &this->history;
        Json data{{"session_id", sessionId}};
        if (request.contains("torrent_id"))
        {
            auto id = request.at("torrent_id").get<std::string>();
            auto found = torrents.find(id);
            if (found == torrents.end())
            {
                reply(Failure(ErrorCode::TorrentRemoved));
                return;
            }
            history = &found->second.history;
            data["torrent_id"] = id;
        }
        if (request.contains("torrent_ids"))
        {
            auto ids = request.at("torrent_ids").get<std::vector<std::string>>();
            if (ids.empty())
            {
                reply(Failure(ErrorCode::InvalidRequest));
                return;
            }
            std::sort(ids.begin(), ids.end());
            ids.erase(std::unique(ids.begin(), ids.end()), ids.end());
            std::vector<SpeedHistory const*> sources;
            for (auto const& id : ids)
            {
                auto found = torrents.find(id);
                if (found == torrents.end())
                {
                    reply(Failure(ErrorCode::TorrentRemoved));
                    return;
                }
                sources.push_back(&found->second.history);
            }
            data["torrent_ids"] = ids;
            data["samples"] = this->history.Sum(range == "day", sources);
        }
        else
            data["samples"] = history->Read(range == "day");
        reply(Success(std::move(data)));
        break;
    }
    case Command::Pause:
        Act(TorrentIds(request), Acknowledge(reply), [this](auto const& ids, auto done)
        {
            SetIntent(ids, Intent::Paused, done, Requester::Person);
        });
        break;
    case Command::Resume:
        Act(TorrentIds(request), Acknowledge(reply), [this](auto const& ids, auto done)
        {
            SetIntent(ids, Intent::Resumed, done, Requester::Person);
        });
        break;
    case Command::Force:
        Act(TorrentIds(request), Acknowledge(reply), [this](auto const& ids, auto done)
        {
            SetIntent(ids, Intent::Forced, done, Requester::Person);
        });
        break;
    case Command::Verify:
        Act(TorrentIds(request), Acknowledge(reply), [this](auto const& ids, auto done)
        {
            Verify(ids, done, Requester::Person);
        });
        break;
    case Command::Retry:
    {
        // A Retry without torrents still reaches the removed torrents' failed
        // give-backs, which have no row to send.
        auto ids = TorrentIds(request);
        if (ids.empty())
        {
            Retry({}, Acknowledge(reply));
            break;
        }
        Act(std::move(ids), Acknowledge(reply), [this](auto const& ids, auto done)
        {
            Retry(ids, done);
        });
        break;
    }
    case Command::Remove:
    case Command::DeleteFiles:
    {
        // One deletion mode serves the downloaded files and the .torrent files,
        // except that RecycleOrPermanent covers only the downloaded files that
        // the dialog counted as deleted permanently. The dialog told the person
        // that the .torrent files go to the Recycle Bin, so one that cannot
        // stays.
        auto mode = Parse(deletionModes, request.value("deletion", std::string("recycle")));
        if (!mode)
        {
            reply(Failure(ErrorCode::InvalidRequest));
            return;
        }
        auto files = *command == Command::DeleteFiles ? mode : std::nullopt;
        auto torrentFiles = !request.value("torrent_files", false) ? std::nullopt
            : *mode == DeletionMode::RecycleOrPermanent ? std::optional(DeletionMode::Recycle)
            : mode;
        auto kept = std::make_shared<std::optional<std::size_t>>();
        Act(TorrentIds(request), [reply, kept](Outcome outcome)
        {
            reply(Response(outcome, {{"kept_files", *kept ? Json(**kept) : Json()}}));
        }, [this, files, torrentFiles, kept](auto const& ids, auto done)
        {
            Remove(ids, [kept, done](Outcome outcome, std::optional<std::size_t> count)
            {
                *kept = count;
                done(std::move(outcome));
            }, files, torrentFiles);
        });
        break;
    }
    case Command::FileScope:
    {
        auto ids = TorrentIds(request);
        Act(ids, [this, ids, reply](Outcome outcome)
        {
            if (outcome.error)
            {
                reply(Response(outcome));
                return;
            }
            auto scope = Describe(ids, FileScope(ids));
            if (!NamesReadyFor(ids))
                scope["kept_files"] = nullptr;
            reply(Success(std::move(scope)));
        }, [](auto const&, auto done) { done({}); });
        break;
    }
    case Command::DeletionPreview:
    {
        auto ids = TorrentIds(request);
        Act(ids, [this, ids, reply](Outcome outcome)
        {
            if (outcome.error)
            {
                reply(Response(outcome));
                return;
            }
            reply(Success(PreviewDeletion(ids)));
        }, [](auto const&, auto done) { done({}); });
        break;
    }
    case Command::CheckDestination:
        CheckDestination(request.at("destination").get<std::string>(), Acknowledge(reply));
        break;
    case Command::Move:
    case Command::Redownload:
        Act(TorrentIds(request), Acknowledge(reply), [this, destination = request.at("destination").get<std::string>(),
            mode = command == Command::Redownload ? MoveMode::Download : MoveMode::Files](auto const& ids, auto done)
        {
            StartMove(ids, destination, MoveStart::Requested, [this, ids, destination, done, mode](Outcome outcome)
            {
                // The move waits its turn and replaces an earlier problem.
                if (DelaysMove(outcome))
                {
                    // The person's Move replaces the asked move, so a later
                    // Continue leaves it as it is.
                    Unask(ids, TaskKind::Move);
                    auto turn = ++turns;
                    for (auto const& id : ids)
                    {
                        auto& torrent = torrents.at(id);
                        torrent.waitingMove = WaitingMove{.destination = destination, .turn = turn, .mode = mode};
                        Answer(torrent, FailureAnswer::Move);
                        if (outcome.error == ErrorCode::MetadataUnavailable)
                            RefuseMove(torrent, outcome);
                    }
                    done({});
                    return;
                }
                done(std::move(outcome));
            }, mode);
        });
        break;
    case Command::Queue:
    {
        // A queue command names either a direction or the torrent to move
        // before; a null torrent moves them to the end.
        auto target = request.value("before_torrent_id", Json());
        auto move = !request.contains("before_torrent_id") ? Parse(queueMoves, request.value("direction", "")) :
            std::optional(target.is_null() ? QueueMove::Bottom : QueueMove::Before);
        if (!move)
        {
            reply(Failure(ErrorCode::InvalidRequest));
            return;
        }
        auto before = *move == QueueMove::Before ? target.get<std::string>() : std::string();
        Act(TorrentIds(request), Acknowledge(reply), [this, move = *move, before](auto const& ids, auto done)
        {
            Queue(ids, move, before, done);
        });
        break;
    }
    case Command::PieceOrder:
    {
        auto choice = [&request](char const* key)
        {
            return request.contains(key) ? std::optional(request.at(key).get<bool>()) : std::nullopt;
        };
        auto sequential = choice("sequential");
        auto firstLast = choice("first_last");
        if (!sequential && !firstLast)
        {
            reply(Failure(ErrorCode::InvalidRequest));
            return;
        }
        Act(TorrentIds(request), Acknowledge(reply), [this, sequential, firstLast](auto const& ids, auto done)
        {
            ChangeFacts(ids, [sequential, firstLast](Facts& facts)
            {
                facts.sequential = sequential.value_or(facts.sequential);
                facts.firstLast = firstLast.value_or(facts.firstLast);
            }, done);
        });
        break;
    }
    case Command::SpeedLimit:
    {
        auto limit = [&request](char const* key) -> std::optional<int>
        {
            if (!request.contains(key))
            {
                return std::nullopt;
            }
            auto value = Whole<int>(request.at(key));
            if (!value)
            {
                throw std::invalid_argument("A speed limit is not a whole number of bytes a second.");
            }
            return value;
        };
        auto download = limit("download_limit");
        auto upload = limit("upload_limit");
        if (!download && !upload)
        {
            reply(Failure(ErrorCode::InvalidRequest));
            return;
        }
        Act(TorrentIds(request), Acknowledge(reply), [this, download, upload](auto const& ids, auto done)
        {
            ChangeFacts(ids, [download, upload](Facts& facts)
            {
                facts.downloadLimit = download.value_or(facts.downloadLimit);
                facts.uploadLimit = upload.value_or(facts.uploadLimit);
            }, done);
        });
        break;
    }
    }
}

void Engine::State::MergeTrackers(Preview& preview, std::string const& torrentId,
    std::function<void(Outcome)> completion)
{
    UpdatePreview(preview);
    if (FindDuplicate(preview.InfoHashes()) != torrentId)
    {
        completion({ErrorCode::TorrentRemoved});
        return;
    }
    Act({torrentId}, completion, [this, urls = preview.params.trackers](auto const& ids, auto done)
    {
        auto trackers = torrents.at(ids.front()).Trackers();
        for (auto const& url : Missing(urls, Urls(trackers)))
        {
            trackers.emplace_back(url);
        }
        CommitEdit(ids.front(), {}, trackers, done);
    });
}

void Engine::State::AnswerTree(Json const& request, std::string const& connectionId, Tree::Target target, Reply reply)
{
    if (request.contains("preview_id"))
    {
        auto preview = FindPreview(request.at("preview_id").get<std::string>(), connectionId);
        if (!preview)
        {
            reply(Failure(ErrorCode::PreviewExpired));
            return;
        }
        auto listing = Listed(*preview);
        if (!listing)
        {
            reply(Response(listing.error()));
            return;
        }
        ReadTree(std::move(*listing), std::move(target),
            [reply, previewId = preview->previewId](std::expected<Json, Outcome> tree)
        {
            if (!tree)
            {
                reply(Response(tree.error()));
                return;
            }
            (*tree)["preview_id"] = previewId;
            reply(Success(std::move(*tree)));
        });
        return;
    }
    auto torrentId = request.at("torrent_id").get<std::string>();
    auto found = torrents.find(torrentId);
    if (found == torrents.end())
    {
        reply(Failure(ErrorCode::TorrentRemoved));
        return;
    }
    auto listing = Listed(found->second);
    if (!listing)
    {
        reply(Response(listing.error()));
        return;
    }
    ReadTree(std::move(*listing), std::move(target), [this, reply, torrentId](std::expected<Json, Outcome> tree)
    {
        if (!tree)
        {
            reply(Response(tree.error()));
            return;
        }
        // Names on disk change, so they are read when the reply is sent.
        auto found = torrents.find(torrentId);
        if (found == torrents.end())
        {
            reply(Failure(ErrorCode::TorrentRemoved));
            return;
        }
        (*tree)["torrent_id"] = torrentId;
        NameFiles(found->second, (*tree)["folder"]);
        reply(Success(std::move(*tree)));
    });
}

std::string Engine::State::EditedId(Json const& request)
{
    return request.at(request.contains("preview_id") ? "preview_id" : "torrent_id").get<std::string>();
}

void Engine::State::EndEdit(std::string const& id)
{
    auto found = editing.find(id);
    if (--found->second.edits > 0)
        return;
    auto reads = std::move(found->second.reads);
    editing.erase(found);
    for (auto const& read : reads)
        read();
}

// Runs the action after the changes queued before it, once every listed
// torrent still exists. Its completion first invalidates their detail. Busy
// files never refuse an action: one that changes files waits for them after
// its completion, because the person should not have to try again.
void Engine::State::Act(std::vector<std::string> ids, std::function<void(Outcome)> completion, Action action)
{
    completion = [this, ids, finish = std::move(completion)](Outcome outcome)
    {
        for (auto const& id : ids)
        {
            Invalidate(id);
        }
        finish(std::move(outcome));
    };
    if (ids.empty() || ids.size() > torrentLimit ||
        std::set<std::string>(ids.begin(), ids.end()).size() != ids.size())
    {
        completion({ErrorCode::InvalidTorrents});
        return;
    }
    if (!changes.Queue([this, ids, completion, action]
    {
        for (auto const& id : ids)
        {
            auto found = torrents.find(id);
            if (found == torrents.end())
            {
                completion({ErrorCode::TorrentRemoved});
                return;
            }
        }
        action(ids, completion);
    }))
    {
        completion({ErrorCode::Overloaded});
    }
}

void Engine::State::Verify(std::vector<std::string> const& ids, std::function<void(Outcome)> completion,
    Requester requester)
{
    Outcome refusal;
    for (auto const& id : Acting(ids, FailureAnswer::Verify, refusal))
    {
        auto& torrent = torrents.at(id);
        // The recheck reads the files again, so the disk error that stopped
        // the torrent clears. While a release or reload uses the files, the
        // recheck waits for it.
        if (requester == Requester::Person)
            Answer(torrent, FailureAnswer::Verify);
        // A recheck queues behind the reads of a stalled check, so it waits
        // until they return; meanwhile the stalled check continues and can
        // stall again.
        if (torrent.WorkWaits() || torrent.checkReads == CheckReads::Stalled)
            torrent.needsRecheck = true;
        else
            Recheck(torrent);
    }
    statusPending = true;
    ApplyQueue();
    completion(std::move(refusal));
}

void Engine::State::Retry(std::vector<std::string> const& ids, std::function<void(Outcome)> completion)
{
    RetryGiveBacks();
    Outcome refusal;
    for (auto const& id : Acting(ids, FailureAnswer::Retry, refusal))
    {
        Answer(torrents.at(id), FailureAnswer::Retry);
    }
    statusPending = true;
    completion(std::move(refusal));
}

void Engine::State::PostponeMissing(std::map<std::string, std::uint64_t> shown, std::function<void(Outcome)> completion)
{
    if (!changes.Queue([this, shown = std::move(shown), completion]
    {
        std::vector<std::string> ids;
        for (auto const& [id, number] : shown)
        {
            if (torrents.contains(id))
                ids.push_back(id);
        }
        CommitFacts(ids, [shown](std::string const& id, Facts& facts)
        {
            facts.Revise(Facts::Postponed{shown.at(id)});
        }, [completion](Outcome outcome, auto const&) { completion(std::move(outcome)); });
    }))
    {
        completion({ErrorCode::Overloaded});
    }
}

std::optional<ErrorCode> Engine::State::Refuses(Torrent const& torrent, FailureAnswer answer) const
{
    bool metadata = !torrent.HeldByAlias() && torrent.Metadata();
    if (answer == FailureAnswer::Verify && !metadata)
    {
        return ErrorCode::MetadataUnavailable;
    }
    // While the other identity is listed, the conflict comes straight back.
    if (answer == FailureAnswer::Retry && (torrent.waiting || !torrent.conflict.empty()) &&
        SharesIdentity(torrent, false))
    {
        return ErrorCode::AliasConflict;
    }
    return std::nullopt;
}

bool Engine::State::OffersRetry(Torrent const& torrent) const
{
    return (torrent.NeedsPerson() || GiveBackFailed(torrent.torrentId)) && !Refuses(torrent, FailureAnswer::Retry);
}

std::vector<std::string> Engine::State::Acting(std::vector<std::string> const& ids, FailureAnswer answer,
    Outcome& refusal) const
{
    std::vector<std::string> acting;
    for (auto const& id : ids)
    {
        auto const& torrent = torrents.at(id);
        auto error = Refuses(torrent, answer);
        if (!error)
        {
            acting.push_back(id);
            continue;
        }
        if (!refusal.error)
        {
            refusal.error = error;
        }
        refusal.detail += (refusal.detail.empty() ? "" : ", ") + torrent.Name();
    }
    return acting;
}

void Engine::State::Answer(Torrent& torrent, FailureAnswer answer)
{
    if (answer == FailureAnswer::Retry)
        torrent.Retry();
    // The check reads the files once libtorrent holds the torrent, so Verify
    // adds a refused torrent again too.
    else if (answer == FailureAnswer::Verify && torrent.waiting)
        torrent.waiting->refusal.reset();
    if (answer == FailureAnswer::Retry || answer == FailureAnswer::Move)
        RetryGiveBack(torrent.torrentId);
    // The person's new move replaces the problem of the last one, also an
    // interrupted one.
    if (answer == FailureAnswer::Move)
        torrent.moveError.reset();
    else
        torrent.AnswerMoveProblem();
    // The end of a storage failure clears libtorrent's error, and the fork
    // then checks every file of a seed whose write failed, so the answer
    // waits for a look that puts the lost files in the question first. A
    // wanted reload saves the question before anything can check, and the
    // look would wait for that reload, which waits for this answer.
    if ((answer == FailureAnswer::Retry || answer == FailureAnswer::Verify) && torrent.control.Storage() &&
        !torrent.waiting && torrent.handle.torrent_file() && !torrent.control.AwaitsReload())
    {
        torrent.answering = answer;
        if (torrent.look != LookPhase::Running)
            torrent.look = LookPhase::Wanted;
        torrent.lookAt = {};
        torrent.ApplyIntent();
        return;
    }
    Steer(torrent, Control::Answered{answer});
    torrent.ApplyIntent();
}

void Engine::State::Recheck(Torrent& torrent)
{
    // libtorrent ignores a recheck while it checks resume data, such as one
    // that runs again when its disk answers, so it waits for that check.
    if (torrent.status.state == lt::torrent_status::checking_resume_data)
    {
        torrent.needsRecheck = true;
        return;
    }
    // The check discards the pieces that show which files held data, so a
    // look comes first, and the reload of what it found.
    if (torrent.look != LookPhase::Looked || torrent.control.AwaitsReload())
    {
        torrent.needsRecheck = true;
        if (torrent.look == LookPhase::Idle)
            torrent.look = LookPhase::Wanted;
        return;
    }
    torrent.look = LookPhase::Idle;
    // libtorrent restarts a recheck from its start, so a recheck that waited
    // ends with the one sent now.
    torrent.needsRecheck = false;
    torrent.completion.Rechecked();
    torrent.completedFiles.clear();
    torrent.handle.force_recheck();
    Invalidate(torrent.torrentId);
}

void Engine::State::ApplyWaiting(Torrent& torrent)
{
    if (torrent.WorkWaits() || torrent.namePhase != NamePhase::Ready)
        return;
    if (torrent.prioritiesPending)
    {
        torrent.prioritiesPending = false;
        torrent.ApplyPriorities();
        Invalidate(torrent.torrentId);
    }
    if (torrent.needsRecheck && !torrent.CheckAwaitsResume() && torrent.checkReads == CheckReads::None)
    {
        Recheck(torrent);
        statusPending = true;
        queuePending = true;
    }
}

void Engine::State::SetIntent(std::vector<std::string> const& all, Intent intent,
    std::function<void(Outcome)> completion, Requester requester)
{
    Outcome refusal;
    auto ids = intent == Intent::Paused ? all : Acting(all, FailureAnswer::Retry, refusal);
    if (ids.empty())
    {
        completion(std::move(refusal));
        return;
    }
    // A finished torrent that starts again ignores its seed limits. Whether it
    // is finished is read now, because the edit runs again after the write.
    std::vector<std::string> finished;
    for (auto const& id : ids)
    {
        if (intent != Intent::Paused && torrents.at(id).status.is_finished)
        {
            finished.push_back(id);
        }
    }
    CommitFacts(ids, [intent, finished](std::string const& id, Facts& facts)
    {
        facts.intent = intent;
        if (Contains(finished, id))
        {
            facts.ignoresSeedLimits = true;
        }
    }, [this, ids, intent, completion, requester, refusal](Outcome outcome, auto const&)
    {
        if (outcome.error)
        {
            completion(std::move(outcome));
            return;
        }
        for (auto const& id : ids)
        {
            auto& torrent = torrents.at(id);
            if (requester == Requester::Person)
                Answer(torrent, intent == Intent::Paused ? FailureAnswer::Stop : FailureAnswer::Retry);
            // A later force goes after the checks forced before it.
            if (intent == Intent::Forced && torrent.CheckWaits())
                torrent.checkTurn->turn = ++turns;
            torrent.ApplyIntent();
        }
        statusPending = true;
        completion(refusal);
    });
}

void Engine::State::ChangeFacts(std::vector<std::string> const& ids,
    std::function<void(Facts&)> const& change, std::function<void(Outcome)> completion)
{
    std::map<std::string, bool> firstLast;
    for (auto const& id : ids)
    {
        firstLast.emplace(id, torrents.at(id).facts.firstLast);
    }
    CommitFacts(ids, [change](std::string const&, Facts& facts) { change(facts); },
        [this, firstLast, completion](Outcome outcome, std::vector<std::string> const& changed)
    {
        if (outcome.error)
        {
            completion(std::move(outcome));
            return;
        }
        for (auto const& id : changed)
        {
            auto& torrent = torrents.at(id);
            torrent.ApplyIntent();
            // The file_prio_alert after ApplyIntent raises the end pieces only
            // while firstLast is on, so turning it off lowers them here.
            if (firstLast.at(id) && !torrent.facts.firstLast)
            {
                torrent.piecesPending = true;
                Invalidate(id);
                QueryPriorities(torrent);
            }
        }
        completion({});
    });
}
}
