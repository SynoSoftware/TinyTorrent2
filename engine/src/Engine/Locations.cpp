#include "Engine/Locations.h"
#include "Engine.h"
#include "Owned.h"
#include "Payload.h"
#include <Windows.h>
#include <winioctl.h>
#include <libtorrent/aux_/path.hpp>
#include <algorithm>
#include <cstring>
#include <cwchar>
#include <iterator>
#include <set>
#include <variant>

namespace tt
{
namespace
{
// Windows follows at most 63 reparse points in one path, so a loop of links
// ends there too.
constexpr int linkLimit = 63;
// A folder in use is looked up again this often, so a link that now points
// elsewhere moves its work.
constexpr auto lookupInterval = std::chrono::minutes(1);
// REPARSE_DATA_BUFFER, which only the driver kit's ntifs.h declares: the tag,
// the data length and a reserved word, then the substitute name's offset and
// length in bytes from the names. A symbolic link has a flags word before its
// names; a mount point, which is also a junction, has none.
constexpr std::size_t reparseNames = 8;
constexpr std::size_t linkNames = 20;
constexpr std::size_t mountNames = 16;
constexpr ULONG relativeLink = 1;

// A link that the walk cannot follow, such as one it cannot read, or a volume
// mounted in a folder without a drive letter. The walk ends at it, because
// reading past it would open its target.
struct Opaque
{
};
// What the walk finds at one part of a path: an ordinary entry, a link it
// cannot follow, or the target of a link.
using Entry = std::variant<std::monostate, Opaque, std::filesystem::path>;

// The folder or share that a subst or mapped drive letter, such as T:, stands
// for. Nothing for the letter of a local volume, or a letter not defined.
// QueryDosDevice reads the letter's definition, so it touches no drive.
std::optional<std::filesystem::path> DriveTarget(std::wstring const& letter)
{
    std::wstring device(MAX_PATH, L'\0');
    if (!QueryDosDeviceW(letter.c_str(), device.data(), static_cast<DWORD>(device.size())))
        return std::nullopt;
    device.resize(std::wcslen(device.c_str()));
    if (device.starts_with(LR"(\??\)"))
        return Win32Path(device);
    // A mapped letter names its network redirector, such as
    // \Device\Mup\;LanmanRedirector\;Z:0000000000012345\nas\media: what follows
    // the last part that starts with ; is the server and share.
    std::wstring share;
    if (auto last = device.rfind(LR"(\;)"); last != std::wstring::npos)
    {
        auto next = device.find(L'\\', last + 2);
        if (next == std::wstring::npos)
            return std::nullopt;
        share = device.substr(next + 1);
    }
    else if (constexpr std::wstring_view mup = LR"(\Device\Mup\)"; device.starts_with(mup))
        share = device.substr(mup.size());
    else
        return std::nullopt;
    return std::filesystem::path(LR"(\\)" + share);
}

// Reads `path` itself, never what it links to: its attributes, and for a
// symbolic link, junction or mount point the target from its reparse data,
// which the volume that holds the link keeps.
Entry Read(std::filesystem::path const& path)
{
    auto extended = Payload::Extended(path);
    auto attributes = GetFileAttributesW(extended.c_str());
    // A missing entry has nothing below it to follow.
    if (attributes == INVALID_FILE_ATTRIBUTES)
        return Opaque{};
    if (!(attributes & FILE_ATTRIBUTE_REPARSE_POINT))
        return std::monostate{};
    auto handle = CreateFileW(extended.c_str(), FILE_READ_ATTRIBUTES, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
        nullptr, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, nullptr);
    if (handle == INVALID_HANDLE_VALUE)
        return Opaque{};
    OwnedHandle owned(handle);
    std::vector<std::byte> buffer(MAXIMUM_REPARSE_DATA_BUFFER_SIZE);
    DWORD returned = 0;
    if (!DeviceIoControl(handle, FSCTL_GET_REPARSE_POINT, nullptr, 0, buffer.data(), static_cast<DWORD>(buffer.size()),
        &returned, nullptr) || returned < mountNames)
        return Opaque{};
    ULONG tag = 0;
    std::memcpy(&tag, buffer.data(), sizeof(tag));
    // Other reparse points, such as cloud files, are ordinary folders.
    if (!IsReparseTagNameSurrogate(tag))
        return std::monostate{};
    if (tag != IO_REPARSE_TAG_SYMLINK && tag != IO_REPARSE_TAG_MOUNT_POINT)
        return Opaque{};
    auto names = tag == IO_REPARSE_TAG_SYMLINK ? linkNames : mountNames;
    USHORT offset = 0;
    USHORT length = 0;
    std::memcpy(&offset, buffer.data() + reparseNames, sizeof(offset));
    std::memcpy(&length, buffer.data() + reparseNames + sizeof(offset), sizeof(length));
    if (names + offset + length > returned)
        return Opaque{};
    std::wstring target(length / sizeof(wchar_t), L'\0');
    std::memcpy(target.data(), buffer.data() + names + offset, length);
    ULONG flags = 0;
    if (tag == IO_REPARSE_TAG_SYMLINK)
        std::memcpy(&flags, buffer.data() + mountNames, sizeof(flags));
    if (flags & relativeLink)
        return path.parent_path() / target;
    if (auto win32 = Win32Path(std::move(target)))
        return *win32;
    return Opaque{};
}
}

Locations::Locations(std::function<void()> wake) : wake_(std::move(wake))
{
}

Locations::Location::Walk Locations::FollowLinks(Location::Walk walk)
{
    auto root = lt::storage_root_key(Utf8(walk.path.wstring()));
    while (walk.links < linkLimit)
    {
        // The walk stops at a network path, because the engine cannot see
        // behind it, and at any other path without a drive letter.
        auto letter = walk.path.root_name().wstring();
        if (letter.size() != 2 || letter[1] != L':')
            return walk;
        std::optional<std::filesystem::path> followed;
        if (auto target = DriveTarget(letter))
            followed = FullPath(*target / walk.path.relative_path());
        auto walked = walk.path.root_path();
        auto parts = walk.path.relative_path();
        for (auto part = parts.begin(); part != parts.end() && !followed; ++part)
        {
            walked /= *part;
            auto entry = Read(walked);
            if (std::holds_alternative<Opaque>(entry))
                return walk;
            if (auto target = std::get_if<std::filesystem::path>(&entry))
            {
                std::filesystem::path rest;
                for (auto next = std::next(part); next != parts.end(); ++next)
                    rest /= *next;
                followed = FullPath(*target / rest);
            }
        }
        if (!followed)
            return walk;
        walk.path = std::move(*followed);
        ++walk.links;
        // Reading on past here would touch another volume.
        if (lt::storage_root_key(Utf8(walk.path.wstring())) != root)
            return walk;
    }
    return walk;
}

std::string Locations::RealPath(std::string const& path) const
{
    if (locations_.empty())
        return path;
    auto full = FullPath(Wide(path));
    for (auto folder = full;; folder = folder.parent_path())
    {
        auto found = locations_.find(folder);
        if (found != locations_.end() && found->second.real)
        {
            auto rest = full.wstring().substr(folder.wstring().size());
            rest.erase(0, rest.find_first_not_of(L'\\'));
            std::filesystem::path real = Wide(*found->second.real);
            return Utf8((rest.empty() ? real : real / rest).wstring());
        }
        if (folder == folder.parent_path())
            return path;
    }
}

std::string Locations::RootOf(std::string const& folder) const
{
    return lt::storage_root_key(RealPath(folder));
}

std::string Locations::NoticeRoot(std::string const& location) const
{
    auto folder = Wide(RealPath(location));
    auto path = Win32Path(folder).value_or(folder);
    path.make_preferred();
    auto root = ShareRoot(path);
    return root.empty() ? location : Utf8(root.wstring());
}

std::string Locations::NoticeKey(std::string const& location) const
{
    return RootKey(NoticeRoot(location));
}

bool Locations::Locate(std::string const& folder)
{
    auto key = FullPath(Wide(folder));
    auto found = locations_.find(key);
    if (found != locations_.end())
        return found->second.real.has_value();
    LookUp(locations_.emplace(std::move(key), Location{folder}).first->second);
    return false;
}

void Locations::Refresh(Folders const& used)
{
    std::erase_if(locations_, [&used](auto const& entry)
        { return !entry.second.walk && !used.contains(entry.first); });
    auto now = std::chrono::steady_clock::now();
    for (auto const& [key, folder] : used)
    {
        auto found = locations_.find(key);
        if (found == locations_.end())
            LookUp(locations_.emplace(key, Location{folder}).first->second);
        else if (!found->second.walk && now - found->second.at >= lookupInterval)
            LookUp(found->second);
    }
    ContinueLookups();
}

void Locations::LookUp(Location& location)
{
    location.at = std::chrono::steady_clock::now();
    auto folder = Wide(location.folder);
    location.walk = Location::Walk{FullPath(Win32Path(folder).value_or(folder))};
}

void Locations::ContinueLookups()
{
    using Batch = std::vector<std::pair<std::filesystem::path, Location::Walk>>;
    // A batch's walks and the Recycle Bin of the batch's root.
    struct Looked
    {
        Batch walked;
        std::optional<RecycleBin> recycleBin;
    };
    auto rootOf = [](Location::Walk const& walk) { return lt::storage_root_key(Utf8(walk.path.wstring())); };
    std::set<std::string> busy;
    for (auto const& [key, location] : locations_)
    {
        if (location.walk && location.walk->sent)
            busy.insert(rootOf(*location.walk));
    }
    std::map<std::string, Batch> batches;
    for (auto& [key, location] : locations_)
    {
        if (!location.walk || location.walk->sent)
            continue;
        auto root = rootOf(*location.walk);
        if (busy.contains(root))
            continue;
        location.walk->sent = true;
        batches[root].emplace_back(key, *location.walk);
    }
    for (auto& [root, batch] : batches)
    {
        // Kept apart from the root's volume worker, so a lookup never waits
        // behind a copy or a drive lookup there.
        Worker(WorkerKind::Lookup, root).Run([batch]
        {
            auto walked = batch;
            for (auto& [key, walk] : walked)
            {
                // A walk that fails ends where it had got to, and the other
                // folders of the batch go on.
                try
                {
                    walk = FollowLinks(walk);
                }
                catch (std::exception const&)
                {
                }
            }
            // The root itself is no link, so its query stays on this root.
            return Looked{std::move(walked), RecycleBin::Of(batch.front().second.path.root_path())};
        }, [this, root, rootOf, batch](std::expected<Looked, StorageOutcome> looked)
        {
            if (looked)
                recycleBins_[root] = looked->recycleBin;
            for (std::size_t index = 0; index < batch.size(); ++index)
            {
                auto entry = locations_.find(batch[index].first);
                if (entry == locations_.end() || !entry->second.walk)
                    continue;
                auto& location = entry->second;
                // A batch that failed is sent again by the next maintenance
                // pass.
                if (!looked)
                {
                    location.walk->sent = false;
                    continue;
                }
                auto& walk = looked->walked[index].second;
                if (rootOf(walk) != root && walk.links < linkLimit)
                {
                    walk.sent = false;
                    location.walk = std::move(walk);
                    continue;
                }
                location.walk.reset();
                location.real = Utf8(walk.path.wstring());
            }
            if (looked)
                ContinueLookups();
        });
    }
}

Store& Locations::Worker(WorkerKind kind, std::string const& root)
{
    auto& worker = workers_[{kind, root}];
    if (!worker)
        worker = std::make_unique<Store>(wake_, StoreQueue::Unlimited);
    return *worker;
}

Store& Locations::VolumeWorker(std::string const& folder)
{
    return Worker(WorkerKind::Volume, RootOf(folder));
}

Store& Locations::AdditionWorker(std::string const& folder)
{
    return Worker(WorkerKind::Addition, RootOf(folder));
}

std::optional<Drives> Locations::FindDrives(std::vector<std::string> const& folders)
{
    Drives found;
    bool known = true;
    for (auto const& folder : folders)
    {
        // The drives are those of where the folder really is, so their
        // lookup waits for that.
        if (!Locate(folder))
        {
            known = false;
            continue;
        }
        auto real = RealPath(folder);
        auto [entry, added] = drives_.try_emplace(real);
        if (added)
        {
            // Each root has its own worker, so a lookup that hangs on a share
            // that does not answer delays only the folders of that share.
            VolumeWorker(folder).Run([real] { return Drives::Of(Wide(real)); },
                [this, real](std::expected<Drives, StorageOutcome> result)
            {
                // A failed lookup runs again when a job next asks.
                if (result)
                    drives_[real] = std::move(*result);
                else
                    drives_.erase(real);
            });
        }
        if (!entry->second)
        {
            known = false;
            continue;
        }
        found.names.insert(entry->second->names.begin(), entry->second->names.end());
    }
    if (!known)
        return std::nullopt;
    return found;
}

Drives const* Locations::KnownDrives(std::string const& folder) const
{
    auto found = drives_.find(RealPath(folder));
    return found != drives_.end() && found->second ? &*found->second : nullptr;
}

void Locations::ForgetDrives(std::string const& folder)
{
    // An entry without its drives is a lookup that still runs.
    if (auto found = drives_.find(RealPath(folder)); found != drives_.end() && found->second)
        drives_.erase(found);
}

std::optional<RecycleBin> const* Locations::RecycleBinOf(std::string const& folder) const
{
    auto found = recycleBins_.find(RootOf(folder));
    return found != recycleBins_.end() ? &found->second : nullptr;
}

void Locations::Probe(Roots const& wanted, std::function<void(std::string const& root)> const& opened)
{
    auto now = std::chrono::steady_clock::now();
    // A root whose probe has not returned stays, so its notice remains after
    // its torrents are held. A root probed within the last minute stays too,
    // so work that waits for it again soon after waits for the next probe.
    std::erase_if(probes_, [&wanted, now](auto const& entry)
    {
        auto const& probe = entry.second;
        return !probe.pending && !wanted.contains(entry.first) && (!probe.at || now - *probe.at >= probeInterval);
    });
    for (auto const& [key, since] : wanted)
    {
        auto& probe = probes_[key];
        if (!probe.worker)
            probe.worker = std::make_unique<Store>(wake_);
        if (probe.pending || (probe.at && now - *probe.at < probeInterval && *probe.at >= since))
            continue;
        probe.pending = true;
        probe.at = now;
        probe.worker->Run([root = Wide(key)]
        {
            // The root answers once Windows returns, whatever it returns. It
            // is there when it opens.
            auto handle = CreateFileW(root.c_str(), 0, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                nullptr, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, nullptr);
            if (handle == INVALID_HANDLE_VALUE)
                return false;
            CloseHandle(handle);
            return true;
        }, [this, key, opened](std::expected<bool, StorageOutcome> opens)
        {
            if (auto found = probes_.find(key); found != probes_.end())
                found->second.pending = false;
            if (opens && *opens)
                opened(key);
        });
    }
}

bool Locations::RootProbe::Hangs(std::chrono::steady_clock::time_point now) const
{
    return pending && at && now - *at >= noticeDelay;
}

Locations::RootProbe const* Locations::ProbeOf(std::string const& key) const
{
    auto found = probes_.find(key);
    return found != probes_.end() ? &found->second : nullptr;
}

bool Locations::ProbePending(std::string const& location) const
{
    auto probe = ProbeOf(NoticeKey(location));
    return probe && probe->pending;
}

bool Locations::RootHangs(std::string const& location, std::chrono::steady_clock::time_point now) const
{
    auto probe = ProbeOf(NoticeKey(location));
    return probe && probe->Hangs(now);
}

std::map<std::string, std::chrono::steady_clock::time_point> Locations::Hung(
    std::chrono::steady_clock::time_point now) const
{
    std::map<std::string, std::chrono::steady_clock::time_point> hung;
    for (auto const& [key, probe] : probes_)
    {
        if (probe.Hangs(now))
            hung.emplace(key, *probe.at);
    }
    return hung;
}

bool Locations::Answered(std::string const& root, std::chrono::steady_clock::time_point since) const
{
    auto probe = ProbeOf(RootKey(root));
    return probe && !probe->pending && probe->at && *probe->at >= since;
}

void Locations::Drain(std::function<void(std::exception const&)> const& failed)
{
    for (auto const& [root, worker] : workers_)
        worker->Drain(failed);
    for (auto const& [root, probe] : probes_)
        probe.worker->Drain(failed);
}

bool Locations::IsIdle() const
{
    return std::all_of(workers_.begin(), workers_.end(), [](auto const& entry) { return entry.second->IsIdle(); }) &&
        std::all_of(probes_.begin(), probes_.end(), [](auto const& entry) { return entry.second.worker->IsIdle(); });
}

void Locations::Abandon()
{
    for (auto const& [root, worker] : workers_)
        worker->Abandon();
    for (auto const& [root, probe] : probes_)
        probe.worker->Abandon();
}
}
