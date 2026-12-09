#pragma once

#include <cstdint>
#include <filesystem>
#include <optional>

namespace tt
{
// The Recycle Bin of a volume. A deletion meant for the Recycle Bin destroys
// a file that the bin cannot take: Windows asks the person first, and the
// engine's deletion, which shows no Windows dialog, answers yes for them. So
// the engine never gives Windows such a file: it keeps it, or deletes it
// permanently itself when the person asked for that.
struct RecycleBin
{
    // The bin's size, in bytes, as Explorer's properties of the bin set it.
    std::uint64_t capacity = 0;

    // Whether Windows sends a file of `size` bytes to the bin; it destroys a
    // larger file.
    bool Takes(std::uint64_t size) const;

    // The Recycle Bin of the volume that `folder` really is on, through any
    // link in its path, or nothing when Windows destroys every file deleted
    // there: a network folder, a volume without a Recycle Bin, such as a USB
    // stick, a bin turned off by its properties or by policy, or a query that
    // fails. `folder` exists and is full. Blocks, for long on a share that
    // does not answer.
    static std::optional<RecycleBin> Of(std::filesystem::path const& folder);
};
}
