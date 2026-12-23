#pragma once

#include "Drives.h"
#include "Enums.h"
#include "Paths.h"
#include "RecycleBin.h"
#include "Store.h"
#include <chrono>
#include <exception>
#include <filesystem>
#include <functional>
#include <map>
#include <memory>
#include <optional>
#include <string>
#include <utility>
#include <vector>

namespace tt
{
// Where each folder that the engine uses really is, the physical drives and
// the Recycle Bin there, the workers for the disk work there, and whether its
// root answers. Work in a folder belongs to the drive or server the folder
// really is on, not to the letter in its path: C:\Media that links to
// \\nas\media belongs to the server nas. Everything that keys a folder by its
// root asks here, so a share that hangs holds up only its own work and its
// location notice names it.
//
// Only the engine thread calls it. Its workers get copies of what they need,
// and their completions run in Drain.
class Locations
{
public:
    // Folders as first written, keyed by their full path.
    using Folders = std::map<std::filesystem::path, std::string, FullPathLess>;
    // Roots to probe, by RootKey. A probe that started before the time given
    // is too old for the root, whatever its age; `{}` accepts any.
    using Roots = std::map<std::string, std::chrono::steady_clock::time_point>;

    // How long a background storage condition lasts before it shows, and so
    // how long a root may take to answer its probe, because most absent
    // shares, such as a NAS waking up or Wi-Fi reconnecting, return sooner and
    // the engine continues their torrents by itself.
    static constexpr auto noticeDelay = std::chrono::minutes(2);
    // How often a probe opens each root in use.
    static constexpr auto probeInterval = std::chrono::minutes(1);

    explicit Locations(std::function<void()> wake);

    // `path` with the real path of the deepest folder in it that a lookup
    // found, or `path` itself while none is known, so a folder that is not
    // looked up yet keeps the root its path names.
    std::string RealPath(std::string const& path) const;
    // The key of the drive or server that `folder` really is on, in
    // libtorrent's form (lt::storage_root_key of its RealPath). The volume
    // workers and the gates of file work use one per key, because a server
    // that hangs usually hangs all its shares, and libtorrent gets the key,
    // so a key here is the root whose disk threads serve the folder's
    // torrents.
    std::string RootOf(std::string const& folder) const;
    // The drive root or UNC share that `location` really is on, which a
    // notice about it names, or `location` itself when it has none, as a
    // relative path.
    std::string NoticeRoot(std::string const& location) const;
    // The RootKey of the NoticeRoot, which keys the root's probe and its
    // location notice.
    std::string NoticeKey(std::string const& location) const;

    // Whether a lookup found where `folder` really is. Queues one when there
    // was none; ContinueLookups sends it.
    bool Locate(std::string const& folder);
    // Looks up each of `used` that is new, and each again once a minute, so a
    // link that now points elsewhere moves its work. Forgets the others.
    void Refresh(Folders const& used);
    // Sends each lookup that waits to the lookup worker of its path's root,
    // as one batch per worker, and only to a worker without a batch, so no
    // worker's queue fills however many folders there are.
    void ContinueLookups();

    // The worker of the folder's root for all work that waits on its drive or
    // share: finding drives, reading names, storage probes and checks,
    // reloads and renames. It refuses no work, so a busy drive never fails
    // what the person asked for, a reload or a look. The torrents bound its
    // jobs, because each has at most one of a kind there, and the passes that
    // start many of them wait until it has room.
    Store& VolumeWorker(std::string const& folder);
    // The worker that chooses an addition's names on the folder's root, so an
    // addition never waits behind another torrent's work there, and a root
    // that does not answer holds only its own additions.
    Store& AdditionWorker(std::string const& folder);

    // The drives of the folders together, or nothing while a lookup runs.
    // Starts the lookup of a folder it has not seen.
    std::optional<Drives> FindDrives(std::vector<std::string> const& folders);
    // The drives of the folder that a lookup found, or null; starts none.
    Drives const* KnownDrives(std::string const& folder) const;
    // The folder answers again. A lookup made while it did not could name no
    // drive, so the next FindDrives looks it up again.
    void ForgetDrives(std::string const& folder);
    // The Recycle Bin of the folder's root as its last lookup read it, which
    // is nothing for a root without one, or null while it is not known. Only
    // a preview reads it: a deletion reads the Recycle Bin again where it
    // deletes.
    std::optional<RecycleBin> const* RecycleBinOf(std::string const& folder) const;

    // Opens each of `wanted` every probeInterval, and sooner one whose last
    // probe is too old for it, and calls `opened` with the RootKey of each
    // root that opened. Keeps the roots whose probe has not returned.
    void Probe(Roots const& wanted, std::function<void(std::string const& root)> const& opened);
    // The probe of the location's root has not returned, so whether the root
    // answers is not known yet.
    bool ProbePending(std::string const& location) const;
    // The probe of the location's root has not returned after noticeDelay, so
    // the root does not answer and its location notice shows.
    bool RootHangs(std::string const& location, std::chrono::steady_clock::time_point now) const;
    // The roots that hang, by RootKey, each with when its probe started.
    std::map<std::string, std::chrono::steady_clock::time_point> Hung(
        std::chrono::steady_clock::time_point now) const;
    // Whether `root`, a NoticeRoot, answered a probe that started at `since`
    // or later.
    bool Answered(std::string const& root, std::chrono::steady_clock::time_point since) const;

    // These reach every worker and probe, as the Store members of their name.
    void Drain(std::function<void(std::exception const&)> const& failed);
    bool IsIdle() const;
    void Abandon();

private:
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
    // A probe opens a drive root or share on a thread of its own, so a long
    // job on the root's volume worker never delays it.
    struct RootProbe
    {
        std::unique_ptr<Store> worker;
        // When the last probe started; nothing before the first.
        std::optional<std::chrono::steady_clock::time_point> at;
        bool pending = false;

        bool Hangs(std::chrono::steady_clock::time_point now) const;
    };

    // Starts the lookup of the location from its folder; ContinueLookups
    // sends it to a worker.
    static void LookUp(Location& location);
    // Follows `walk` on the root of its path: each symbolic link, junction
    // and volume mount point on the way is replaced by its target, and a
    // subst or mapped drive letter by its folder or share. It reads each link
    // from the volume that holds it and never opens a link's target. It
    // returns when the path reaches another root, which that root's worker
    // follows further, so a volume that hangs holds only the lookups that
    // need it. A walk that returns on its own root has ended: at a network
    // path, at an entry it cannot read, or after the last link.
    static Location::Walk FollowLinks(Location::Walk walk);
    // The worker of `kind` on `root`, a RootOf key.
    Store& Worker(WorkerKind kind, std::string const& root);
    RootProbe const* ProbeOf(std::string const& key) const;

    std::function<void()> wake_;
    // The drives of the real path of each folder a job used, so a folder that
    // a lookup finds elsewhere reads the drives of where it is now. Kept until
    // the engine exits, ForgetDrives, or their lookup fails; nothing while it
    // runs.
    std::map<std::string, std::optional<Drives>, PathLess> drives_;
    // Keyed by RootOf. The root's lookup worker reads it with each lookup.
    std::map<std::string, std::optional<RecycleBin>> recycleBins_;
    // Keyed by the folder's full path.
    std::map<std::filesystem::path, Location, FullPathLess> locations_;
    // By root, such as a drive letter or a server, because each can block on
    // a share that does not answer.
    std::map<std::pair<WorkerKind, std::string>, std::unique_ptr<Store>> workers_;
    // Keyed by the RootKey of the NoticeRoot.
    std::map<std::string, RootProbe> probes_;
};
}
