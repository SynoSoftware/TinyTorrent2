#include "Engine/State.h"
#include "Owned.h"
#include <Windows.h>
#include <Shellapi.h>
#include <ShlObj.h>
#include <wrl.h>
#include <algorithm>
#include <system_error>

namespace tt
{
// Removes the torrents from the list once the saved list no longer holds
// them. With a mode it also deletes their files. CanRemove and NamesReadyFor
// decide only when each handle goes to libtorrent: now, or later from
// RemoveDeferred. With a torrentFiles mode it deletes the .torrent files they
// were added from once the list no longer holds them.
void Engine::State::Remove(std::vector<std::string> const& ids,
    std::function<void(Outcome, std::optional<std::size_t> kept)> completion,
    std::optional<DeletionMode> mode, std::optional<DeletionMode> torrentFiles)
{
    auto namesReady = !mode || NamesReadyFor(ids);
    std::vector<std::string> ready;
    std::vector<std::string> later;
    for (auto const& id : ids)
    {
        auto const& torrent = torrents.at(id);
        bool removable = namesReady && CanRemove(torrent, mode);
        (removable ? ready : later).push_back(id);
    }
    std::optional<std::size_t> kept = 0;
    auto scope = mode && !ready.empty() ? FileScope(ready) : Scope{};
    if (mode)
    {
        kept = namesReady ? std::optional(later.empty() ? scope.kept.size() : FileScope(ids).kept.size()) :
            std::nullopt;
    }
    auto deletion = PrepareDeletion(ready, mode, std::move(scope));
    // Each .torrent file is a deletion of its own, bounded by its own folder,
    // so no folder that it leaves empty goes. A recorded file is the add
    // source as it arrived, which can be relative or use forward slashes.
    std::vector<Task::Deletion> sources;
    if (torrentFiles)
    {
        for (auto const& id : ids)
        {
            auto const& torrent = torrents.at(id);
            if (torrent.facts.torrentFile.empty())
                continue;
            auto file = FullPath(Wide(torrent.facts.torrentFile));
            sources.push_back({{id}, *torrentFiles, {file}, {file.parent_path()}, torrent.Name()});
        }
    }
    // The give-backs of the torrents' moves, which run once each torrent's
    // path work has ended.
    std::vector<Task::Return> givesBack;
    for (auto const& id : ids)
    {
        if (auto returned = GiveBackOf(torrents.at(id)))
            givesBack.push_back(std::move(*returned));
    }
    auto selected = [&ids](std::string const& id) { return Contains(ids, id); };
    auto document = Saved();
    // The removal's own commit saves its file work, and no earlier save holds
    // it: the deletion of the torrents that leave libtorrent now, which
    // Saved() holds, and the give-backs and the deletion of the torrents that
    // leave later, whose owners take them only once this commit succeeds.
    for (auto const& returned : givesBack)
        document.tasks.push_back({returned});
    for (auto const& source : sources)
        document.tasks.push_back({source});
    if (mode && !later.empty())
        document.tasks.push_back({DeferredDeletion(later, *mode)});
    std::erase_if(document.torrents, [&selected](auto const& entry) { return selected(entry.first); });
    std::erase_if(document.queueOrder, selected);
    auto order = document.queueOrder;
    changes.Commit(std::move(document),
        [this, ids, ready, order = std::move(order), deletion, kept, completion, mode,
            givesBack = std::move(givesBack), sources = std::move(sources)](Outcome outcome)
    {
        if (outcome.error)
        {
            if (deletion != deletions.end())
            {
                deletions.erase(deletion);
                ContinueDeletion();
            }
            completion(std::move(outcome), kept);
            return;
        }
        queueOrder = order;
        Unask(ids);
        for (auto const& id : ids)
        {
            auto found = std::find_if(givesBack.begin(), givesBack.end(),
                [&id](Task::Return const& task) { return task.torrentId == id; });
            RemoveReturn(torrents.at(id), found == givesBack.end() ? std::nullopt : std::optional(*found));
            Extract(id, mode);
        }
        RemoveHandles(ready, deletion);
        for (auto const& source : sources)
            AddDeletion(source);
        ContinueDeletion();
        ContinueMoves();
        completion({}, kept);
    });
}

std::list<Engine::State::Deletion>::iterator Engine::State::PrepareDeletion(std::vector<std::string> const& ids,
    std::optional<DeletionMode> mode, Scope scope)
{
    if (ids.empty())
    {
        return deletions.end();
    }
    Deletion deleting;
    deleting.ids = ids;
    deleting.mode = mode;
    std::vector<std::filesystem::path> files;
    if (mode)
    {
        deleting.holds = std::move(scope.holds);
        files = scope.Deleted();
    }
    // libtorrent removes each torrent on the root of its save folder, where
    // its files lie too.
    std::vector<FileWork::Use> uses;
    for (auto const& id : ids)
    {
        auto const& torrent = Working(id);
        uses.push_back({torrent.facts.savePath, id});
        if (mode)
            deleting.roots.push_back(FullPath(Wide(torrent.facts.savePath)));
        else
        {
            auto held = Footprint(torrent);
            deleting.holds.insert(deleting.holds.end(), held.begin(), held.end());
        }
        if (!deleting.names.empty())
        {
            deleting.names += ", ";
        }
        deleting.names += torrent.Name();
    }
    SortUnique(deleting.holds);
    Split(deleting, std::move(files), std::move(uses));
    return deletions.insert(deletions.end(), std::move(deleting));
}

void Engine::State::Split(Deletion& deletion, std::vector<std::filesystem::path> files,
    std::vector<FileWork::Use> uses)
{
    std::map<std::string, std::vector<FileWork::Use>> used;
    for (auto& use : uses)
        used[locations.RootOf(use.folder)].push_back(std::move(use));
    std::map<std::string, std::vector<std::filesystem::path>> held;
    for (auto& file : files)
        held[locations.RootOf(Utf8(file.wstring()))].push_back(std::move(file));
    for (auto const& [root, part] : held)
    {
        // Every torrent's files lie in its own folder. Files elsewhere, which
        // only a damaged task holds, count for each torrent of the deletion.
        if (used.contains(root))
            continue;
        auto folder = Utf8(part.front().parent_path().wstring());
        for (auto const& id : deletion.ids)
            used[root].push_back({folder, id});
        if (deletion.ids.empty())
            used[root].push_back({folder, {}});
    }
    for (auto& [root, rootUses] : used)
    {
        auto& part = deletion.parts[root];
        part.files = std::move(held[root]);
        std::sort(part.files.begin(), part.files.end(), PathBefore);
        part.job = fileWork.Start(WorkKind::Deletion, std::move(rootUses));
    }
}

void Engine::State::AddDeletion(Task::Deletion const& task)
{
    Deletion deletion;
    deletion.ids = task.ids;
    deletion.mode = task.mode;
    deletion.holds = task.files;
    std::sort(deletion.holds.begin(), deletion.holds.end(), PathBefore);
    deletion.roots = task.roots;
    deletion.names = task.names;
    deletion.cleans = task.cleans;
    deletion.phase = DeletionPhase::Waiting;
    std::vector<FileWork::Use> uses;
    for (std::size_t index = 0; index < std::min(task.ids.size(), task.roots.size()); ++index)
        uses.push_back({Utf8(task.roots[index].wstring()), task.ids[index]});
    Split(deletion, task.files, std::move(uses));
    deletions.push_back(std::move(deletion));
}

// Membership has already committed; cleanup failure must not restore it.
void Engine::State::RemoveHandles(std::vector<std::string> const& ids, std::list<Deletion>::iterator deletion)
{
    if (ids.empty())
    {
        return;
    }
    std::vector<std::filesystem::path> files;
    for (auto const& id : ids)
    {
        auto const& torrent = removed.at(id).torrent;
        if (!torrent.waiting)
        {
            if (deletion->mode)
            {
                session->remove_torrent(torrent.handle, lt::session::delete_partfile);
            }
            else
            {
                session->remove_torrent(torrent.handle);
            }
            // libtorrent's disk work runs on the root of the part that uses
            // the torrent's folder until it lets go. The part is found by its
            // use, because a lookup since the split can name another root.
            auto part = std::find_if(deletion->parts.begin(), deletion->parts.end(), [&torrent, &id](auto const& entry)
            {
                auto const& uses = entry.second.job->uses;
                return std::any_of(uses.begin(), uses.end(), [&torrent, &id](FileWork::Use const& use)
                    { return use.torrentId == id && SameFolder(use.folder, torrent.facts.savePath); });
            });
            if (part == deletion->parts.end())
                throw std::runtime_error("A removed torrent's folder has no part in its deletion");
            part->second.waiting.push_back(torrent.handle);
            part->second.job->Run();
        }
        removed.erase(id);
        files.push_back(ResumeFile(id));
        files.push_back(RecordsFile(id));
    }
    deletion->phase = DeletionPhase::Waiting;
    ContinueDeletion();
    store.Run([files]
    {
        std::error_code failure;
        for (auto const& file : files)
        {
            std::error_code error;
            std::filesystem::remove(file, error);
            if (error && !failure)
                failure = error;
        }
        if (failure)
            throw std::system_error(failure);
    }, [this](StorageOutcome cleanup)
    {
        if (cleanup.failure)
        {
            log.Write("remove", "", "metadata_cleanup_failed");
        }
    });
}

// A removed torrent leaves the session once libtorrent has finished its own
// move or rename, which it cannot stop halfway, and once the reads of its
// check have returned, so StopStalledJobs still times a check whose reads
// hang. Deleting its files also waits until no addition runs on its roots,
// because FileScope cannot see the files an addition shares.
bool Engine::State::CanRemove(Torrent const& torrent, std::optional<DeletionMode> mode) const
{
    auto folders = torrent.Folders();
    bool adding = std::any_of(folders.begin(), folders.end(),
        [this](auto const& folder) { return Adding(locations.RootOf(folder)); });
    return !torrent.FilesBusy() && torrent.checkReads == CheckReads::None && (!mode || !adding);
}

// Runs once the removal's document commit has succeeded. The torrent is
// paused, and its edit and detail reading end now, so nothing that answers the
// window waits for its files.
void Engine::State::Extract(std::string const& id, std::optional<DeletionMode> mode)
{
    auto& torrent = torrents.at(id);
    if (torrent.priorityCompletion)
    {
        std::exchange(torrent.priorityCompletion, nullptr)({ErrorCode::TorrentRemoved});
    }
    FailReading(Failure(ErrorCode::TorrentRemoved), id);
    torrent.facts.intent = Intent::Paused;
    // A release or reload that uses its files still ends first.
    Answer(torrent, FailureAnswer::Remove);
    handles.erase(torrent.handle);
    seedQueries.erase(torrent.handle);
    removed.emplace(id, Removal{std::move(torrents.extract(id).mapped()), mode});
}

bool Engine::State::Removing(lt::info_hash_t const& hashes) const
{
    // libtorrent never held one that waited for its add.
    auto values = Hashes(hashes);
    return std::any_of(removed.begin(), removed.end(), [&values](auto const& entry)
        { return !entry.second.torrent.waiting && Overlaps(values, entry.second.torrent.Hashes()); });
}

void Engine::State::RemoveDeferred()
{
    // A pending membership change may have kept files for these handles.
    if (!changes.IsIdle())
    {
        return;
    }
    for (auto mode : {std::optional(DeletionMode::Recycle), std::optional(DeletionMode::Permanent),
        std::optional(DeletionMode::RecycleOrPermanent), std::optional<DeletionMode>()})
    {
        // Only a deletion needs the names of the torrents whose files can lie
        // in its folders, to find the files they keep.
        std::vector<std::string> ready;
        for (auto const& [id, removal] : removed)
        {
            if (removal.mode == mode && CanRemove(removal.torrent, mode) && (!mode || NamesReadyFor({id})))
                ready.push_back(id);
        }
        if (!ready.empty())
            RemoveHandles(ready, PrepareDeletion(ready, mode, mode ? FileScope(ready) : Scope{}));
    }
}

bool Engine::State::Deletion::Part::Release(std::function<bool(lt::torrent_handle const&)> const& released)
{
    if (std::erase_if(waiting, released) == 0)
        return false;
    if (waiting.empty())
        job->Queue();
    return true;
}

void Engine::State::ContinueDeletion()
{
    // libtorrent destroys a removed torrent only after it releases the files.
    // This also releases holds when disk-stop fails without posting an alert.
    for (auto& deletion : deletions)
    {
        if (deletion.phase == DeletionPhase::Unknown ||
            (!deletion.mode && deletion.phase == DeletionPhase::Waiting))
        {
            for (auto& [root, part] : deletion.parts)
                part.Release([](auto const& handle) { return !handle.is_valid(); });
        }
    }
    // An addition or a torrent whose file names are not read yet can use a
    // part's files, and UsedFiles cannot see that, so the part waits for them
    // as CanRemove does. It also waits for the lookup of its own folder, which
    // UsedFiles needs to see another torrent's use of it through a mapped
    // letter or a link. Many parts can wait on one folder.
    std::map<std::string, bool> folders;
    bool locating = false;
    auto usersKnown = [this, &folders, &locating](Deletion::Part const& part)
    {
        auto used = part.job->Folders();
        return std::all_of(used.begin(), used.end(), [this, &folders, &locating](auto const& folder)
        {
            auto [known, added] = folders.try_emplace(folder);
            if (added)
            {
                // Adding leaves out an addition that waits for its folder's
                // lookup, which starts as soon as the lookup returns.
                bool adding = Adding(locations.RootOf(folder)) ||
                    std::any_of(additions.begin(), additions.end(), [&folder](auto const& entry)
                        { return FoldersOverlap(entry.second.facts.savePath, folder); });
                bool located = locations.Locate(folder);
                locating |= !located;
                known->second = located && !adding && NamesReady(folder);
            }
            return known->second;
        });
    };
    std::vector<std::pair<std::list<Deletion>::iterator, std::string>> starting;
    std::vector<std::filesystem::path> files;
    for (auto deletion = deletions.begin(); deletion != deletions.end();)
    {
        // The removal's own commit holds a deletion that it saves.
        if (deletion->phase == DeletionPhase::Saving)
        {
            ++deletion;
            continue;
        }
        for (auto part = deletion->parts.begin(); part != deletion->parts.end();)
        {
            if (part->second.job->Phase() != JobPhase::Queued)
            {
                ++part;
                continue;
            }
            // A part without files, such as a removal's that keeps them, has
            // nothing to delete once libtorrent has released them.
            if (part->second.files.empty())
            {
                part = deletion->parts.erase(part);
                continue;
            }
            // Exit leaves the deletion to the saved task.
            if (!IsShuttingDown() && !Held(*deletion, part->first) && usersKnown(part->second))
            {
                starting.emplace_back(deletion, part->first);
                files.insert(files.end(), part->second.files.begin(), part->second.files.end());
            }
            ++part;
        }
        deletion = deletion->parts.empty() ? deletions.erase(deletion) : std::next(deletion);
    }
    if (locating)
        locations.ContinueLookups();
    // A torrent added since the deletion was prepared can use its files. All
    // parts that start now share one look at the torrents, because each look
    // visits every file of every torrent.
    auto used = UsedFiles(files);
    for (auto const& [deletion, root] : starting)
    {
        auto part = deletion->parts.find(root);
        auto kept = std::erase_if(part->second.files, [&used](auto const& file) { return used.contains(file); });
        if (kept > 0)
            log.Write("delete", "", "used_files_kept");
        if (!part->second.files.empty())
        {
            Delete(deletion, root);
            continue;
        }
        deletion->parts.erase(part);
        if (deletion->parts.empty())
            deletions.erase(deletion);
    }
}

bool Engine::State::Held(Deletion const& deletion, std::string const& root) const
{
    auto const& part = deletion.parts.at(root);
    auto const& files = part.files;
    auto holds = [&files](auto const& held)
    {
        return std::any_of(files.begin(), files.end(), [&held](auto const& file)
            { return std::binary_search(held.begin(), held.end(), file, PathBefore); });
    };
    // The roots that a part's folders are on now, which a lookup since the
    // parts were split can have changed.
    auto rootsOf = [this](Deletion::Part const& of)
    {
        std::set<std::string> roots;
        for (auto const& use : of.job->uses)
            roots.insert(locations.RootOf(use.folder));
        return roots;
    };
    auto mine = rootsOf(part);
    auto sameRoot = [&rootsOf, &mine](Deletion::Part const& other)
    {
        auto roots = rootsOf(other);
        return std::any_of(roots.begin(), roots.end(), [&mine](auto const& root) { return mine.contains(root); });
    };
    // Only a handle on the same root can write these files.
    return std::any_of(deletions.begin(), deletions.end(), [&holds, &sameRoot](Deletion const& other)
    {
        auto writes = [&other, &sameRoot](auto const& entry)
        {
            return (other.phase == DeletionPhase::Saving || !entry.second.waiting.empty()) && sameRoot(entry.second);
        };
        return holds(other.holds) && std::any_of(other.parts.begin(), other.parts.end(), writes);
    }) || std::any_of(returning.begin(), returning.end(), [&files](Returning const& running)
    {
        auto task = std::get_if<Task::Return>(&running.target);
        return task && std::any_of(task->files.begin(), task->files.end(), [&files](auto const& file)
            { return std::binary_search(files.begin(), files.end(), file.source, PathBefore); });
    });
}

namespace
{
// Cancels a Recycle Bin operation before its next file once `stop` is
// requested. Windows then cancels every file still pending and leaves it
// where it was, so each file is either in the Recycle Bin or untouched.
class StopBeforeNext final : public Microsoft::WRL::RuntimeClass<
    Microsoft::WRL::RuntimeClassFlags<Microsoft::WRL::ClassicCom>, IFileOperationProgressSink>
{
public:
    explicit StopBeforeNext(std::stop_token stop) : stop_(std::move(stop)) {}

    HRESULT STDMETHODCALLTYPE PreDeleteItem(DWORD, IShellItem*) override
    {
        return stop_.stop_requested() ? HRESULT_FROM_WIN32(ERROR_CANCELLED) : S_OK;
    }
    HRESULT STDMETHODCALLTYPE StartOperations() override { return S_OK; }
    HRESULT STDMETHODCALLTYPE FinishOperations(HRESULT) override { return S_OK; }
    HRESULT STDMETHODCALLTYPE PreRenameItem(DWORD, IShellItem*, LPCWSTR) override { return S_OK; }
    HRESULT STDMETHODCALLTYPE PostRenameItem(DWORD, IShellItem*, LPCWSTR, HRESULT, IShellItem*) override
    {
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE PreMoveItem(DWORD, IShellItem*, IShellItem*, LPCWSTR) override { return S_OK; }
    HRESULT STDMETHODCALLTYPE PostMoveItem(DWORD, IShellItem*, IShellItem*, LPCWSTR, HRESULT, IShellItem*) override
    {
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE PreCopyItem(DWORD, IShellItem*, IShellItem*, LPCWSTR) override { return S_OK; }
    HRESULT STDMETHODCALLTYPE PostCopyItem(DWORD, IShellItem*, IShellItem*, LPCWSTR, HRESULT, IShellItem*) override
    {
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE PostDeleteItem(DWORD, IShellItem*, HRESULT, IShellItem*) override { return S_OK; }
    HRESULT STDMETHODCALLTYPE PreNewItem(DWORD, IShellItem*, LPCWSTR) override { return S_OK; }
    HRESULT STDMETHODCALLTYPE PostNewItem(DWORD, IShellItem*, LPCWSTR, LPCWSTR, DWORD, HRESULT, IShellItem*) override
    {
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE UpdateProgress(UINT, UINT) override { return S_OK; }
    HRESULT STDMETHODCALLTYPE ResetTimer() override { return S_OK; }
    HRESULT STDMETHODCALLTYPE PauseTimer() override { return S_OK; }
    HRESULT STDMETHODCALLTYPE ResumeTimer() override { return S_OK; }

private:
    std::stop_token stop_;
};

// The files of a Recycle Bin deletion that exist, by where they go.
struct Sorted
{
    std::vector<std::filesystem::path> recycled;
    // The files that their volume's Recycle Bin cannot take, which Windows
    // would destroy without asking.
    std::vector<std::filesystem::path> destroyed;
    // The first path that could not be read or is a folder; it stays.
    std::exception_ptr failure;
};

// Whether the error of a call on a file means that the file is already gone,
// which counts as deleted.
bool IsGone(DWORD error)
{
    return error == ERROR_FILE_NOT_FOUND || error == ERROR_PATH_NOT_FOUND;
}

// Sorts the files by RecycleBin's rule, with the Recycle Bin of each file's
// folder. A path that cannot be read or is a folder stays and sets the
// failure, and the other files are still sorted, as Payload::Delete tries
// every file. A file that is already gone is left out.
Sorted Sort(std::vector<std::filesystem::path> const& files)
{
    Sorted sorted;
    // The files of one folder share its volume.
    std::map<std::filesystem::path, std::optional<RecycleBin>> bins;
    for (auto const& file : files)
    {
        WIN32_FILE_ATTRIBUTE_DATA data{};
        DWORD error = ERROR_SUCCESS;
        if (!GetFileAttributesExW(Payload::Extended(file).c_str(), GetFileExInfoStandard, &data))
        {
            error = GetLastError();
            if (IsGone(error))
                continue;
        }
        else if (data.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)
            error = ERROR_DIRECTORY_NOT_SUPPORTED;
        if (error != ERROR_SUCCESS)
        {
            if (!sorted.failure)
                sorted.failure =
                    std::make_exception_ptr(std::system_error(static_cast<int>(error), std::system_category()));
            continue;
        }
        auto folder = file.parent_path();
        auto bin = bins.find(folder);
        if (bin == bins.end())
            bin = bins.emplace(folder, RecycleBin::Of(folder)).first;
        auto size = (std::uint64_t(data.nFileSizeHigh) << 32) | data.nFileSizeLow;
        (bin->second && bin->second->Takes(size) ? sorted.recycled : sorted.destroyed).push_back(file);
    }
    return sorted;
}

// Sends the files, which Sort found, to the Recycle Bin. A file that Windows
// cannot recycle stays, and the first failure is thrown after every file was
// tried. Once `stop` is requested, it sends no further file and leaves the
// rest without a failure.
void Recycle(std::vector<std::filesystem::path> const& files, std::stop_token stop)
{
    if (files.empty())
        return;
    Apartment apartment;
    IFileOperation* operation = nullptr;
    auto result = FAILED(apartment.Result()) ? apartment.Result() : CoCreateInstance(CLSID_FileOperation, nullptr,
        CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&operation));
    if (SUCCEEDED(result))
        result = operation->SetOperationFlags(FOFX_RECYCLEONDELETE | FOF_NOERRORUI | FOF_SILENT |
            FOF_NOCONFIRMATION | FOF_NO_CONNECTED_ELEMENTS);
    auto sink = Microsoft::WRL::Make<StopBeforeNext>(stop);
    DWORD cookie = 0;
    if (SUCCEEDED(result))
        result = sink ? operation->Advise(sink.Get(), &cookie) : E_OUTOFMEMORY;
    bool queued = false;
    // The first failure to queue a file, apart from the operation's own
    // result, so that the queued files still go.
    HRESULT refusal = S_OK;
    if (SUCCEEDED(result))
    {
        for (auto const& file : files)
        {
            IShellItem* item = nullptr;
            auto added = SHCreateItemFromParsingName(file.c_str(), nullptr, IID_PPV_ARGS(&item));
            if (SUCCEEDED(added))
            {
                added = operation->DeleteItem(item, nullptr);
                item->Release();
            }
            else
            {
                // The shell also fails for a path that is too long for it, so
                // its error does not say that the file is gone.
                WIN32_FILE_ATTRIBUTE_DATA data{};
                if (!GetFileAttributesExW(Payload::Extended(file).c_str(), GetFileExInfoStandard, &data) &&
                    IsGone(GetLastError()))
                    continue;
            }
            if (SUCCEEDED(added))
                queued = true;
            else if (SUCCEEDED(refusal))
                refusal = added;
        }
    }
    BOOL aborted = FALSE;
    if (queued)
    {
        result = operation->PerformOperations();
        if (SUCCEEDED(result))
            result = operation->GetAnyOperationsAborted(&aborted);
    }
    if (operation)
        operation->Release();
    if (stop.stop_requested())
        return;
    if (FAILED(refusal))
        result = refusal;
    if (FAILED(result))
        throw std::system_error(
            HRESULT_FACILITY(result) == FACILITY_WIN32 ? HRESULT_CODE(result) : result,
            std::system_category(), "HRESULT " + std::to_string(result));
    if (aborted)
        throw std::runtime_error("recycle_failed");
}
}

void Engine::State::Erase(std::vector<std::filesystem::path> const& files, DeletionMode mode,
    std::vector<std::filesystem::path> const& roots, std::stop_token stop)
{
    std::exception_ptr failure;
    try
    {
        if (mode == DeletionMode::Permanent)
            Payload::Delete(files, stop);
        else
        {
            auto sorted = Sort(files);
            failure = sorted.failure;
            // The permanent deletion runs after a failed recycle too, as
            // Payload::Delete tries every file.
            try
            {
                Recycle(sorted.recycled, stop);
            }
            catch (...)
            {
                if (!failure)
                    failure = std::current_exception();
            }
            if (mode != DeletionMode::Recycle)
                Payload::Delete(sorted.destroyed, stop);
            // The person was not told that these go permanently, so they
            // stay, and the failure says so.
            else if (!sorted.destroyed.empty() && !failure)
                failure = std::make_exception_ptr(std::runtime_error("unrecyclable_kept"));
        }
    }
    catch (...)
    {
        if (!failure)
            failure = std::current_exception();
    }
    Prune(files, roots);
    if (failure)
    {
        std::rethrow_exception(failure);
    }
}

void Engine::State::Prune(std::vector<std::filesystem::path> const& files,
    std::vector<std::filesystem::path> const& roots)
{
    std::set<std::filesystem::path, decltype(&PathBefore)> parents(PathBefore);
    for (auto const& file : files)
        parents.insert(file.parent_path());
    for (auto const& parent : parents)
    {
        bool inside = std::any_of(roots.begin(), roots.end(), [&parent](auto const& root)
        {
            auto relative = parent.lexically_relative(root);
            return !relative.empty() && *relative.begin() != L"..";
        });
        if (!inside)
        {
            continue;
        }
        // One torrent's save folder can lie inside another's, so the walk stops
        // at whichever it meets first.
        auto chosen = [&roots](std::filesystem::path const& folder)
        {
            return std::any_of(roots.begin(), roots.end(), [&folder](auto const& root) { return SamePath(folder, root); });
        };
        for (auto folder = parent; !chosen(folder); folder = folder.parent_path())
        {
            auto path = Payload::Extended(folder);
            std::error_code error;
            // The person made this link, and Windows deletes a link whatever
            // its target holds.
            auto type = std::filesystem::symlink_status(path, error).type();
            if (type == std::filesystem::file_type::symlink || type == std::filesystem::file_type::junction)
            {
                break;
            }
            // A folder that is already gone is no error, so the folder above
            // it is still tried.
            std::filesystem::remove(path, error);
            if (error)
            {
                break;
            }
        }
    }
}

void Engine::State::Delete(std::list<Deletion>::iterator deletion, std::string const& root)
{
    auto& part = deletion->parts.at(root);
    part.job->Run();
    // A deletion of many files takes long, so it runs on a worker of its own
    // and the short jobs of its root, such as an addition's names, never
    // wait behind it.
    part.job->worker = std::make_shared<Store>(wake);
    auto folders = part.job->Folders();
    part.job->worker->Run([files = part.files, folders, mode = *deletion->mode,
        roots = deletion->roots, stop = exitStop.get_token()]
    {
        return Reach(folders, [&] { Erase(files, mode, roots, stop); });
    }, [this, deletion, root, folder = folders.front()](std::expected<std::optional<std::string>, StorageOutcome> erased)
    {
        // Exit stopped the deletion, and its record continues it at the next
        // start. Files that are already gone count as deleted then.
        if (IsShuttingDown())
            return;
        auto part = deletion->parts.find(root);
        // The part keeps its files and waits for its root's probe to open
        // the root, and the location notice counts its torrents meanwhile.
        if (erased && *erased)
        {
            log.Write("delete", "", "unreachable");
            part->second.job->Await(**erased);
            return;
        }
        // A moved torrent's old files are also at its new folder, so their
        // failure only leaves copies behind.
        if (!erased && deletion->cleans)
            log.Write("move", deletion->ids.empty() ? std::string() : deletion->ids.front(), erased.error().detail);
        else if (!erased)
            ReportDeletion(erased.error(), deletion->names, Wide(folder));
        deletion->parts.erase(part);
        if (deletion->parts.empty())
            deletions.erase(deletion);
    });
}

// The toast offers the folder, where the person deletes the rest in File
// Explorer.
void Engine::State::ReportDeletion(StorageOutcome const& outcome, std::string names,
    std::filesystem::path const& folder)
{
    log.Write("delete", "", outcome.detail);
    Notify(ToastKind::DeleteFailed, std::move(names), outcome.detail, {}, {}, Utf8(folder.wstring()));
}

// Each torrent's files count by their sizes in its metadata and by the
// Recycle Bin of the root where its save folder really is, so the reply reads
// no drive. The deletion reads the Recycle Bin again where it deletes, by the
// same rule, so a setting changed since the last lookup decides there.
Json Engine::State::PreviewDeletion(std::vector<std::string> const& ids) const
{
    struct Tally
    {
        std::uint64_t files = 0;
        std::uint64_t bytes = 0;
    };
    Tally recycled;
    Tally destroyed;
    Tally unknown;
    auto now = std::chrono::steady_clock::now();
    auto deleted = FileScope(ids).Deleted();
    // A file that two of the torrents use counts once.
    std::vector<bool> counted(deleted.size());
    Json withoutBin = Json::array();
    for (auto const& id : ids)
    {
        auto const& torrent = torrents.at(id);
        auto const& folder = torrent.facts.savePath;
        // Null while the root's Recycle Bin is not known: its lookup has not
        // returned, or the root does not answer.
        auto bin = locations.RootHangs(folder, now) ? nullptr : locations.RecycleBinOf(folder);
        if (!bin || !*bin)
            withoutBin.push_back(id);
        std::filesystem::path root = Wide(folder);
        auto masks = torrent.ChoiceMasks();
        torrent.VisitPaths(false, [&](std::string const& path, lt::file_storage const& layout, lt::file_index_t index)
        {
            // Only the files the torrent downloads count, as in its size.
            if (torrent.ChosenPriority(layout, index, masks) == lt::dont_download)
                return;
            auto file = FullPath(root / Wide(path));
            auto found = std::lower_bound(deleted.begin(), deleted.end(), file, PathBefore);
            if (found == deleted.end() || PathBefore(file, *found))
                return;
            auto item = static_cast<std::size_t>(found - deleted.begin());
            if (counted[item])
                return;
            counted[item] = true;
            auto size = static_cast<std::uint64_t>(layout.file_size(index));
            auto& tally = !bin ? unknown : (*bin && (*bin)->Takes(size) ? recycled : destroyed);
            ++tally.files;
            tally.bytes += size;
        });
    }
    auto describe = [](Tally const& tally) { return Json{{"files", tally.files}, {"bytes", tally.bytes}}; };
    return {{"recycle", describe(recycled)}, {"permanent", describe(destroyed)}, {"unknown", describe(unknown)},
        {"torrents_without_bin", std::move(withoutBin)}};
}

void Engine::State::On(lt::torrent_deleted_alert const& alert)
{
    for (auto& deletion : deletions)
    {
        for (auto& [root, part] : deletion.parts)
            part.Release([&alert](auto const& handle) { return handle == alert.handle; });
    }
    ContinueDeletion();
}

void Engine::State::On(lt::torrent_removed_alert const& alert)
{
    for (auto& deletion : deletions)
    {
        // Ordinary Remove keeps the files, but holds their ownership until
        // libtorrent's disk-stop callback has finished all outstanding writes.
        if (deletion.mode)
            continue;
        for (auto& [root, part] : deletion.parts)
            part.Release([&alert](auto const& handle) { return handle == alert.handle; });
    }
    ContinueDeletion();
}

void Engine::State::On(lt::torrent_delete_failed_alert const& alert)
{
    for (auto& deletion : deletions)
    {
        for (auto& [root, part] : deletion.parts)
        {
            // libtorrent also posts it without an error for a torrent that
            // has no storage, such as a magnet without metadata, which has no
            // files.
            if (part.Release([&alert](auto const& handle) { return handle == alert.handle; }) && alert.error)
            {
                log.Write("delete", "", "partfile_delete_failed");
                Notify(ToastKind::DeleteFailed, deletion.names, alert.error.message(), {}, {},
                    part.job->uses.front().folder);
            }
        }
    }
    ContinueDeletion();
}

// After libtorrent dropped alerts, a deletion that waited for an alert waits
// instead for its torrents' handles to become invalid.
void Engine::State::RecoverDeletions()
{
    for (auto& deletion : deletions)
    {
        if (std::any_of(deletion.parts.begin(), deletion.parts.end(),
            [](auto const& entry) { return !entry.second.waiting.empty(); }))
        {
            deletion.phase = DeletionPhase::Unknown;
        }
    }
    ContinueDeletion();
}
}
