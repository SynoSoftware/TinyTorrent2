#include "RecycleBin.h"
#include "Engine.h"
#include "Owned.h"
#include "Payload.h"
#include <Windows.h>
#include <string>

namespace tt
{
namespace
{
// Explorer keeps each fixed volume's Recycle Bin settings under its volume
// GUID here: MaxCapacity in megabytes and NukeOnDelete, which turns the bin
// off. Microsoft does not document these values; Explorer has used them
// since Windows Vista. Explorer may write a volume's key only when its
// Recycle Bin is first used, so a fixed volume without the key still has one;
// a removable volume, such as a USB stick, has none.
constexpr wchar_t volumeSettings[] = LR"(Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\)";
// The documented policy NoRecycleFiles turns the Recycle Bin off on every
// volume.
constexpr wchar_t policies[] = LR"(Software\Microsoft\Windows\CurrentVersion\Policies\Explorer)";

// The DWORD `name` under `key` in HKEY_CURRENT_USER; nothing when it is
// missing or of another type.
std::optional<DWORD> Read(std::wstring const& key, wchar_t const* name)
{
    DWORD value = 0;
    DWORD size = sizeof(value);
    if (RegGetValueW(HKEY_CURRENT_USER, key.c_str(), name, RRF_RT_REG_DWORD, nullptr, &value, &size) !=
        ERROR_SUCCESS)
        return std::nullopt;
    return value;
}

// A UNC path names a share. A volume without a drive letter also starts with
// \\, as \\?\Volume{...}, but is local.
bool IsNetwork(std::filesystem::path const& path)
{
    auto root = Win32Path(path.native()).value_or(path).root_name().native();
    return root.starts_with(LR"(\\)") && !root.starts_with(LR"(\\?\)");
}
}

bool RecycleBin::Takes(std::uint64_t size) const
{
    return size <= capacity;
}

std::optional<RecycleBin> RecycleBin::Of(std::filesystem::path const& folder)
{
    if (Read(policies, L"NoRecycleFiles") == 1u)
        return std::nullopt;
    // A network folder is decided before anything opens it, so a share that
    // does not answer never holds the answer up. A mapped drive letter is
    // known as one without asking its share.
    if (IsNetwork(folder) || GetDriveTypeW(folder.root_path().c_str()) == DRIVE_REMOTE)
        return std::nullopt;
    // Backup semantics opens a folder, and opening follows links, so a link
    // to a share or another volume answers for where the folder really is.
    auto handle = CreateFileW(Payload::Extended(folder).c_str(), FILE_READ_ATTRIBUTES,
        FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS,
        nullptr);
    if (handle == INVALID_HANDLE_VALUE)
        return std::nullopt;
    OwnedHandle owned(handle);
    // A folder on a volume without a drive letter has no DOS path.
    if (auto real = FinalPath(handle, VOLUME_NAME_DOS); real && IsNetwork(*real))
        return std::nullopt;
    // A local folder is \\?\Volume{...}\..., which names its volume.
    auto volume = FinalPath(handle, VOLUME_NAME_GUID);
    if (!volume)
        return std::nullopt;
    auto const& name = volume->native();
    auto start = name.find(L'{');
    auto end = name.find(L'}', start);
    if (start == std::wstring::npos || end == std::wstring::npos)
        return std::nullopt;
    auto key = volumeSettings + name.substr(start, end + 1 - start);
    if (auto nuke = Read(key, L"NukeOnDelete"); nuke && *nuke != 0)
        return std::nullopt;
    if (auto megabytes = Read(key, L"MaxCapacity"))
        return RecycleBin{std::uint64_t(*megabytes) << 20};
    // No size is set yet. Windows' default size has been at least 5% of the
    // volume, so a file up to that size goes to the Recycle Bin.
    auto root = name.substr(0, end + 1) + L"\\";
    ULARGE_INTEGER total{};
    if (GetDriveTypeW(root.c_str()) != DRIVE_FIXED || !GetDiskFreeSpaceExW(root.c_str(), nullptr, &total, nullptr))
        return std::nullopt;
    return RecycleBin{total.QuadPart / 20};
}
}
