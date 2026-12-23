#pragma once

#include "Engine.h"
#include <libtorrent/announce_entry.hpp>
#include <libtorrent/bitfield.hpp>
#include <libtorrent/download_priority.hpp>
#include <libtorrent/file_storage.hpp>
#include <libtorrent/info_hash.hpp>
#include <libtorrent/torrent_info.hpp>
#include <libtorrent/units.hpp>
#include <cstdint>
#include <functional>
#include <set>
#include <string>
#include <type_traits>
#include <vector>

namespace tt
{
// Rules about torrent content that previews share with torrents.
// The hashes as hexadecimal text, v1 first.
std::vector<std::string> Hashes(lt::info_hash_t const& hashes);
std::string Name(std::string name, std::vector<std::string> const& hashes);
// The file-name masks of skip patterns, one pattern per line.
std::vector<std::wstring> SkipMasks(std::string const& patterns);
lt::download_priority_t DefaultPriority(lt::file_storage const& files, lt::file_index_t index,
    std::vector<std::wstring> const& masks);
std::vector<lt::download_priority_t> DefaultPriorities(lt::file_storage const& files, std::string const& patterns = {});
// Whether a person can choose the priority for a file: skip, low, normal or
// high.
bool IsChoice(lt::download_priority_t priority);
// The choice nearest to a saved priority, so a saved value that is not a
// choice never makes a later edit fail.
lt::download_priority_t NearestChoice(std::uint8_t saved);
std::string ContentPath(lt::file_storage const& files, lt::file_index_t index, Layout layout);
// Calls `visit` with the index and the path under `layout` of each file of the
// content, which leaves out padding files, in file order. A `visit` that
// returns bool ends the walk by returning false.
template <typename Visit>
void VisitContent(lt::file_storage const& files, Layout layout, Visit const& visit)
{
    for (auto index : files.file_range())
    {
        if (files.pad_file_at(index))
        {
            continue;
        }
        if constexpr (std::is_same_v<std::invoke_result_t<Visit const&, lt::file_index_t, std::string>, bool>)
        {
            if (!visit(index, ContentPath(files, index, layout)))
            {
                return;
            }
        }
        else
        {
            visit(index, ContentPath(files, index, layout));
        }
    }
}
// The first part of each path `visitPaths` gives, sorted and each once: the
// files and folders at the save folder that hold every file. A path that is
// already full is its own part.
std::vector<std::string> Tops(std::function<void(std::function<void(std::string)> const&)> const& visitPaths);
// The pieces a file covers, end exclusive.
struct PieceRange
{
    std::int64_t first = 0;
    std::int64_t end = 0;
};
PieceRange Pieces(lt::torrent_info const& metadata, lt::file_index_t index);
// `pieces` holds every piece of the file, which holds data.
bool Complete(lt::torrent_info const& metadata, lt::file_index_t index,
    lt::typed_bitfield<lt::piece_index_t> const& pieces);
// The bytes the file must hold for `pieces`. A `skipped` file counts only the
// pieces wholly inside it: while no file has its name, libtorrent keeps a
// skipped file's part of a piece it shares in the part file, and a piece
// wholly inside it was written while the file was wanted, because libtorrent
// keeps writing to a file that exists.
std::int64_t HeldData(lt::file_storage const& layout, lt::file_index_t index,
    lt::typed_bitfield<lt::piece_index_t> const& pieces, bool skipped);
// The length the file needs so that libtorrent can read its part of every
// piece in `pieces`: from its start to the end of the last of those pieces
// that it shares in.
std::int64_t HeldReach(lt::file_storage const& layout, lt::file_index_t index,
    lt::typed_bitfield<lt::piece_index_t> const& pieces);
// The pieces that count without a check: those whose every file that is not
// padding is proven.
lt::typed_bitfield<lt::piece_index_t> Counted(lt::torrent_info const& metadata,
    std::set<lt::file_index_t> const& proven);
std::vector<std::string> Urls(std::vector<lt::announce_entry> const& trackers);
}
