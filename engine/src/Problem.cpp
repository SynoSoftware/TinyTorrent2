#include "Problem.h"
#include "Store.h"
#include <Windows.h>

namespace tt
{
Problem Problem::From(Outcome const& failure, ProblemKind kind)
{
    return failure.error == ErrorCode::Overloaded ? Problem{ProblemKind::StorageOverloaded} : Problem{kind, failure.detail};
}

// ToOutcome reports a refused job as Overloaded; the error code it gives any
// other failure is not read.
Problem Problem::From(StorageOutcome const& failure, ProblemKind kind)
{
    return From(failure.ToOutcome(ErrorCode::StorageFailed), kind);
}

char const* Problem::Code() const
{
    return refusal ? ToString(*refusal) : ToString(kind);
}

Problem Problem::From(lt::error_code const& error)
{
    // libtorrent 2.1.3 reports a piece missing from the part file with its
    // own code, where it reported a missing file before.
    if (error == boost::system::errc::no_such_file_or_directory || error == lt::errors::partfile_missing_piece)
        return {ProblemKind::DownloadPathMissing};
    if (error == boost::system::errc::no_space_on_device)
        return {ProblemKind::DiskFull};
    if (error == boost::system::errc::network_down || error == boost::system::errc::network_unreachable ||
        error == boost::system::errc::host_unreachable || error == boost::system::errc::not_connected)
        return {ProblemKind::DownloadPathUnavailable};
    if (error.category() == lt::system_category())
    {
        switch (error.value())
        {
        case ERROR_INVALID_NAME:
        case ERROR_BAD_PATHNAME:
        case ERROR_DIRECTORY:
        case ERROR_FILENAME_EXCED_RANGE:
            return {ProblemKind::DownloadPathInvalid};
        case ERROR_DISK_FULL:
        case ERROR_HANDLE_DISK_FULL:
            return {ProblemKind::DiskFull};
        case ERROR_NOT_READY:
        case ERROR_BAD_NETPATH:
        case ERROR_NETWORK_BUSY:
        case ERROR_DEV_NOT_EXIST:
        case ERROR_BAD_NET_RESP:
        case ERROR_UNEXP_NET_ERR:
        case ERROR_NETNAME_DELETED:
        case ERROR_NETWORK_ACCESS_DENIED:
        case ERROR_BAD_NET_NAME:
        case ERROR_CONNECTION_UNAVAIL:
        case ERROR_NO_NET_OR_BAD_PATH:
        case ERROR_NO_NETWORK:
        case ERROR_REM_NOT_LIST:
        case ERROR_NETWORK_UNREACHABLE:
        case ERROR_HOST_UNREACHABLE:
        case ERROR_NOT_CONNECTED:
        case ERROR_INVALID_DRIVE:
        case ERROR_DEVICE_NOT_CONNECTED:
        case ERROR_VC_DISCONNECTED:
        case ERROR_FILE_INVALID:
        case ERROR_REQUEST_ABORTED:
            return {ProblemKind::DownloadPathUnavailable};
        }
    }
    return {ProblemKind::TorrentError, error.message()};
}

bool Problem::IsStorage() const
{
    return kind == ProblemKind::TorrentError || kind == ProblemKind::DownloadPathMissing ||
        kind == ProblemKind::DownloadPathInvalid || kind == ProblemKind::DownloadPathUnavailable ||
        kind == ProblemKind::DiskFull || kind == ProblemKind::DriveStalled;
}

char const* ToString(ProblemKind kind)
{
    switch (kind)
    {
    case ProblemKind::MoveInterrupted: return "move_interrupted";
    case ProblemKind::MoveUnfinished: return "move_unfinished";
    case ProblemKind::MoveFailed: return "move_failed";
    case ProblemKind::MoveSourceUnavailable: return "move_source_unavailable";
    case ProblemKind::MoveDestinationUnavailable: return "move_destination_unavailable";
    case ProblemKind::DestinationExists: return "destination_exists";
    case ProblemKind::SameLocation: return "same_location";
    case ProblemKind::AliasConflict: return "alias_conflict";
    case ProblemKind::TorrentError: return "torrent_error";
    case ProblemKind::DownloadPathMissing: return "download_path_missing";
    case ProblemKind::DownloadPathInvalid: return "download_path_invalid";
    case ProblemKind::DownloadPathUnavailable: return "download_path_unavailable";
    case ProblemKind::DiskFull: return "disk_full";
    case ProblemKind::StorageFailed: return "storage_failed";
    case ProblemKind::StorageOverloaded: return "storage_overloaded";
    case ProblemKind::CheckpointFailed: return "checkpoint_failed";
    case ProblemKind::DriveStalled: return "drive_stalled";
    }
    return "";
}
}
