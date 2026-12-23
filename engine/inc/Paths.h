#pragma once

#include <libtorrent/error_code.hpp>
#include <cstdint>
#include <filesystem>
#include <functional>
#include <optional>
#include <string>
#include <vector>

// The engine's rules for paths. The first part compares their text and reads
// no drive. The second part asks Windows, and each of its functions blocks on
// the drive or share, for long on a share that does not answer.
namespace tt
{
// The absolute, normalized path, without a trailing separator unless it is a
// root.
std::filesystem::path FullPath(std::filesystem::path const& path);
// These compare full paths as Windows compares names.
bool PathBefore(std::filesystem::path const& left, std::filesystem::path const& right);
bool SamePath(std::filesystem::path const& left, std::filesystem::path const& right);
// Sorts the paths by PathBefore and keeps one of each path that SamePath
// finds equal.
void SortUnique(std::vector<std::filesystem::path>& paths);
// These compare UTF-8 folders, such as save paths, as full paths.
bool SameFolder(std::string const& left, std::string const& right);
// Whether one folder is the other or lies inside it.
bool FoldersOverlap(std::string const& left, std::string const& right);

struct PathLess
{
    bool operator()(std::string const& left, std::string const& right) const;
};
// PathLess for paths that are full already, so no comparison makes them full
// again.
struct FullPathLess
{
    bool operator()(std::filesystem::path const& left, std::filesystem::path const& right) const;
};

// The drive root or UNC share that holds `folder`, such as D:\ or
// \\nas\media; empty for a relative path.
std::filesystem::path ShareRoot(std::filesystem::path const& folder);
// A drive root or UNC share in upper case, so one root has one key however it
// is written.
std::string RootKey(std::string const& root);

// Whether anything has the name of the full `path`, also a link whose target
// is gone, which std::filesystem::exists reports as missing. Throws when
// Windows cannot tell.
bool Present(std::filesystem::path const& path);
// Whether the folder, or the nearest of its ancestors that exists, answers.
// libtorrent's rule decides, so the engine and libtorrent agree on a link
// whose target does not answer. The root probes judge a root by how long its
// probe takes instead.
bool Reachable(std::filesystem::path const& folder);
// The cause of work that failed because its folder's drive or share does not
// answer: ERROR_DEV_NOT_EXIST, as TinyTorrent's libtorrent fork reports it
// too.
libtorrent::error_code Unreachable();
// Throws Unreachable() when the folder's drive or share does not answer.
void CheckReachable(std::filesystem::path const& folder);
// The one rule for whether file work in `folders` waits for a root: runs
// `work` unless a folder does not answer, and asks every folder again after
// it, failed or not, because Windows reports the files of a root that went
// away as files that are not there. Returns the folder that did not answer,
// before or after the work, and otherwise rethrows the work's failure.
std::optional<std::string> Reach(std::vector<std::string> const& folders, std::function<void()> const& work);
// Whether storage work in `folder`, whose location answers, can succeed now,
// tested without writing data: `file`, when it exists, opens with the access
// the work needs, the folder otherwise accepts a new file, and its drive has
// `needed` bytes free.
bool Usable(std::filesystem::path const& folder, std::filesystem::path const& file, bool write,
    std::uint64_t needed);
}
