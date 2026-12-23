#include "Paths.h"
#include "Engine.h"
#include "Payload.h"
#include <Windows.h>
#include <libtorrent/aux_/path.hpp>
#include <algorithm>

namespace tt
{
std::filesystem::path FullPath(std::filesystem::path const& path)
{
    auto full = std::filesystem::absolute(path).lexically_normal();
    // A folder typed with a trailing separator names the same folder, and
    // comparisons and folder pruning must find it equal. A root keeps its
    // separator.
    return full.has_filename() || !full.has_relative_path() ? full : full.parent_path();
}

bool PathBefore(std::filesystem::path const& left, std::filesystem::path const& right)
{
    return CompareNames(left.native(), right.native()) < 0;
}

bool SamePath(std::filesystem::path const& left, std::filesystem::path const& right)
{
    return SameName(left.native(), right.native());
}

void SortUnique(std::vector<std::filesystem::path>& paths)
{
    std::sort(paths.begin(), paths.end(), PathBefore);
    paths.erase(std::unique(paths.begin(), paths.end(), SamePath), paths.end());
}

bool SameFolder(std::string const& left, std::string const& right)
{
    return SamePath(FullPath(Wide(left)), FullPath(Wide(right)));
}

bool FoldersOverlap(std::string const& left, std::string const& right)
{
    auto inside = [](std::filesystem::path folder, std::filesystem::path const& outer)
    {
        while (true)
        {
            if (SamePath(folder, outer))
                return true;
            if (!folder.has_relative_path())
                return false;
            folder = folder.parent_path();
        }
    };
    auto first = FullPath(Wide(left));
    auto second = FullPath(Wide(right));
    return inside(first, second) || inside(second, first);
}

bool PathLess::operator()(std::string const& left, std::string const& right) const
{
    return PathBefore(FullPath(Wide(left)), FullPath(Wide(right)));
}

bool FullPathLess::operator()(std::filesystem::path const& left, std::filesystem::path const& right) const
{
    return PathBefore(left, right);
}

std::filesystem::path ShareRoot(std::filesystem::path const& folder)
{
    auto root = folder.root_path();
    // A UNC root names only the server; the share is part of the root.
    if (folder.root_name().wstring().starts_with(LR"(\\)") && folder.has_relative_path())
        root /= *folder.relative_path().begin();
    return root;
}

std::string RootKey(std::string const& root)
{
    return Utf8(NameKey(Wide(root)));
}

bool Present(std::filesystem::path const& path)
{
    return std::filesystem::symlink_status(Payload::Extended(path)).type() != std::filesystem::file_type::not_found;
}

bool Reachable(std::filesystem::path const& folder)
{
    auto error = boost::system::errc::make_error_code(boost::system::errc::no_such_file_or_directory);
    lt::check_storage_root(error, Utf8(folder.wstring()));
    return error != Unreachable();
}

lt::error_code Unreachable()
{
    return {ERROR_DEV_NOT_EXIST, lt::system_category()};
}

void CheckReachable(std::filesystem::path const& folder)
{
    if (!Reachable(folder))
        throw lt::system_error(Unreachable(), Utf8(folder.wstring()));
}

std::optional<std::string> Reach(std::vector<std::string> const& folders, std::function<void()> const& work)
{
    auto unanswered = [&folders]() -> std::optional<std::string>
    {
        for (auto const& folder : folders)
        {
            if (!Reachable(Wide(folder)))
                return folder;
        }
        return std::nullopt;
    };
    if (auto folder = unanswered())
        return folder;
    try
    {
        work();
    }
    catch (...)
    {
        if (auto folder = unanswered())
            return folder;
        throw;
    }
    return unanswered();
}

bool Usable(std::filesystem::path const& folder, std::filesystem::path const& file, bool write, std::uint64_t needed)
{
    // libtorrent creates the folders it lacks, so the nearest existing one
    // takes the file. Opening a folder follows a link or junction to its
    // target, which reading its attributes does not. It asks for no access,
    // so a folder that refuses access still answers.
    auto existing = folder;
    auto root = ShareRoot(folder);
    while (true)
    {
        auto opened = CreateFileW(Payload::Extended(FullPath(existing)).c_str(), 0,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS,
            nullptr);
        if (opened != INVALID_HANDLE_VALUE)
        {
            CloseHandle(opened);
            break;
        }
        auto error = GetLastError();
        if (error == ERROR_ACCESS_DENIED)
            break;
        auto parent = existing.parent_path();
        if ((error != ERROR_FILE_NOT_FOUND && error != ERROR_PATH_NOT_FOUND) || existing == root || parent == existing)
            return false;
        existing = std::move(parent);
    }
    // Free space asks for a folder; the trailing separator makes a share's
    // root a folder too.
    auto folderPath = Payload::Extended(FullPath(existing));
    if (!folderPath.ends_with(L'\\'))
        folderPath += L'\\';
    ULARGE_INTEGER available{};
    if (needed > 0 && (!GetDiskFreeSpaceExW(folderPath.c_str(), &available, nullptr, nullptr) ||
        available.QuadPart < needed))
        return false;
    auto extended = file.empty() ? std::wstring() : Payload::Extended(FullPath(file));
    if (!file.empty() && GetFileAttributesW(extended.c_str()) != INVALID_FILE_ATTRIBUTES)
    {
        auto opened = CreateFileW(extended.c_str(), write ? GENERIC_READ | GENERIC_WRITE : GENERIC_READ,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL,
            nullptr);
        if (opened == INVALID_HANDLE_VALUE)
            return false;
        CloseHandle(opened);
        return true;
    }
    if (!write)
        return true;
    // Only creating a file shows that the folder accepts new files; the empty
    // file goes at once. Creating needs no right to delete, so a folder that
    // accepts new files but refuses deletions still counts, and keeps the
    // file. A name another file already has is tried with the next number.
    for (unsigned attempt = 0; attempt < 16; ++attempt)
    {
        auto probe = folderPath + L"tt" + std::to_wstring(GetCurrentProcessId()) + L"-" +
            std::to_wstring(GetTickCount64() + attempt) + L".tmp";
        auto created = CreateFileW(probe.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_TEMPORARY,
            nullptr);
        if (created != INVALID_HANDLE_VALUE)
        {
            CloseHandle(created);
            DeleteFileW(probe.c_str());
            return true;
        }
        if (GetLastError() != ERROR_FILE_EXISTS)
            return false;
    }
    return false;
}
}
