#pragma once

#include "Engine.h"
#include <libtorrent/announce_entry.hpp>
#include <libtorrent/bitfield.hpp>
#include <libtorrent/download_priority.hpp>
#include <libtorrent/peer_info.hpp>
#include <libtorrent/torrent_info.hpp>
#include <libtorrent/torrent_status.hpp>
#include <libtorrent/units.hpp>
#include <chrono>
#include <cstddef>
#include <cstdint>
#include <map>
#include <memory>
#include <optional>
#include <vector>

namespace tt
{
struct Torrent;

// libtorrent's latest answers to the detail queries for one torrent.
struct Detail
{
    bool Has(DetailKind kind, std::chrono::steady_clock::time_point since = {}) const
    {
        auto found = received.find(kind);
        return found != received.end() && found->second >= since;
    }
    // When each kind's answer arrived; a kind without one has no answer.
    std::map<DetailKind, std::chrono::steady_clock::time_point> received;
    std::vector<lt::announce_entry> trackers;
    std::vector<lt::peer_info> peers;
    std::vector<lt::known_peer> knownPeers;
    std::vector<std::int64_t> progress;
    std::vector<lt::download_priority_t> priorities;
    lt::torrent_status status;
    std::vector<int> availability;
    // The bytes received of each piece being downloaded.
    std::map<lt::piece_index_t, std::int64_t> downloading;
};

// What the inspector shows of the torrent in `view`. A fact that `detail` does
// not hold yet is null, or absent in Pieces.
Json Describe(Torrent const& torrent, TorrentView view, Detail const& detail,
    std::shared_ptr<lt::torrent_info const> const& metadata);
// One `files` reply: the page of files that starts at `offset`, each with
// its index, size, padding, pieces and chosen priority and, with `paths`,
// its path and its current name on disk once its names are read.
// `on_disk` can need libtorrent's pieces, which only a worker may wait
// for: without `pieces`, a page that needs them is nothing.
std::optional<Json> DescribeFilePage(Torrent const& torrent, int offset, bool paths,
    std::optional<lt::typed_bitfield<lt::piece_index_t>> const& pieces = std::nullopt);
// The file's current name on disk, or null until its names are read.
Json DiskPath(Torrent const& torrent, lt::file_index_t index);
// The priorities the Files view shows: libtorrent's, or the saved choice
// while it waits for busy files; nothing until libtorrent reports them.
std::optional<std::vector<lt::download_priority_t>> ShownPriorities(Torrent const& torrent, Detail const& detail);

// A large torrent's file list goes in pages, one `files` reply each, so
// neither side ever holds the whole list as one message. A page ends at
// `filePage` files or once its paths reach `filePageNames` bytes, which keeps
// a reply with a disk path beside each path well under the frame limit.
constexpr std::size_t filePage = 5000;
constexpr std::size_t filePageNames = 2 << 20;
}
