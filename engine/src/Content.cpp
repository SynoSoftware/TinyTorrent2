#include "Content.h"
#include <libtorrent/hex.hpp>
#include <algorithm>
#include <iterator>
#include <sstream>
#include <utility>

namespace tt
{
namespace
{
// The priorities a person can choose for a file, which IsChoice and
// NearestChoice share.
constexpr lt::download_priority_t choices[] = {lt::dont_download, lt::low_priority, lt::default_priority,
    lt::top_priority};
}

std::vector<std::string> Hashes(lt::info_hash_t const& hashes)
{
    std::vector<std::string> values;
    if (hashes.has_v1())
    {
        values.push_back(lt::aux::to_hex(hashes.v1.to_string()));
    }
    if (hashes.has_v2())
    {
        values.push_back(lt::aux::to_hex(hashes.v2.to_string()));
    }
    return values;
}

// Content without a name yet, such as a magnet link before its metadata,
// shows its first hash.
std::string Name(std::string name, std::vector<std::string> const& hashes)
{
    if (name.empty() && !hashes.empty())
    {
        name = hashes.front();
    }
    return name;
}

std::vector<std::wstring> SkipMasks(std::string const& patterns)
{
    std::vector<std::wstring> masks;
    // The window's text box separates lines with a carriage return, and saved
    // settings and torrents can hold it.
    auto text = Wide(patterns);
    std::replace(text.begin(), text.end(), L'\r', L'\n');
    std::wistringstream lines{text};
    for (std::wstring line; std::getline(lines, line);)
    {
        auto first = line.find_first_not_of(L" \t");
        if (first != std::wstring::npos)
            masks.push_back(line.substr(first, line.find_last_not_of(L" \t") - first + 1));
    }
    return masks;
}

// Padding files only align pieces, so they never download.
lt::download_priority_t DefaultPriority(lt::file_storage const& files, lt::file_index_t index,
    std::vector<std::wstring> const& masks)
{
    if (files.pad_file_at(index))
        return lt::dont_download;
    if (masks.empty())
        return lt::default_priority;
    auto matches = [](std::wstring const& name, std::wstring const& mask)
    {
        std::size_t file = 0, pattern = 0, star = std::wstring::npos, retry = 0;
        while (file < name.size())
        {
            if (pattern < mask.size() && (mask[pattern] == L'?' ||
                SameName({&name[file], 1}, {&mask[pattern], 1})))
            {
                ++file;
                ++pattern;
            }
            else if (pattern < mask.size() && mask[pattern] == L'*')
            {
                star = pattern++;
                retry = file;
            }
            else if (star != std::wstring::npos)
            {
                pattern = star + 1;
                file = ++retry;
            }
            else
                return false;
        }
        while (pattern < mask.size() && mask[pattern] == L'*')
            ++pattern;
        return pattern == mask.size();
    };
    auto name = Wide(std::string(files.file_name(index)));
    bool skipped = std::any_of(masks.begin(), masks.end(), [&](auto const& mask) { return matches(name, mask); });
    return skipped ? lt::dont_download : lt::default_priority;
}

// The file browser builds this path for every file of a torrent, so it stays
// in UTF-8 rather than converting each one through std::filesystem::path.
std::string ContentPath(lt::file_storage const& files, lt::file_index_t index, Layout layout)
{
    auto path = files.file_path(index);
    std::replace(path.begin(), path.end(), '\\', '/');
    auto const& name = files.name();
    bool hasFolder = path.size() > name.size() && path[name.size()] == '/' && path.starts_with(name);
    if (layout == Layout::Strip && hasFolder)
        path.erase(0, name.size() + 1);
    else if (layout == Layout::Create && !hasFolder)
        path = name + '/' + path;
    return path;
}

std::vector<lt::download_priority_t> DefaultPriorities(lt::file_storage const& files, std::string const& patterns)
{
    auto masks = SkipMasks(patterns);
    std::vector<lt::download_priority_t> priorities;
    for (auto index : files.file_range())
        priorities.push_back(DefaultPriority(files, index, masks));
    return priorities;
}

bool IsChoice(lt::download_priority_t priority)
{
    return std::ranges::find(choices, priority) != std::end(choices);
}

lt::download_priority_t NearestChoice(std::uint8_t saved)
{
    auto distance = [saved](lt::download_priority_t choice)
    {
        auto value = static_cast<std::uint8_t>(choice);
        return value > saved ? value - saved : saved - value;
    };
    return std::ranges::min(choices, {}, distance);
}

std::vector<std::string> Tops(std::function<void(std::function<void(std::string)> const&)> const& visitPaths)
{
    auto separator = [](char character) { return character == '/' || character == '\\'; };
    std::vector<std::string> tops;
    visitPaths([&tops, &separator](std::string top)
    {
        bool full = top.size() > 1 && (top[1] == ':' || (separator(top[0]) && separator(top[1])));
        if (!full)
            top.resize(std::min(top.size(), top.find_first_of("/\\")));
        // Files of one folder follow each other, so most repeats end here.
        if (tops.empty() || tops.back() != top)
            tops.push_back(std::move(top));
    });
    std::sort(tops.begin(), tops.end());
    tops.erase(std::unique(tops.begin(), tops.end()), tops.end());
    return tops;
}

PieceRange Pieces(lt::torrent_info const& metadata, lt::file_index_t index)
{
    auto const& storage = metadata.layout();
    std::int64_t const length = metadata.piece_length();
    auto start = storage.file_offset(index);
    auto size = storage.file_size(index);
    return {start / length, size == 0 ? start / length : (start + size + length - 1) / length};
}

bool Complete(lt::torrent_info const& metadata, lt::file_index_t index,
    lt::typed_bitfield<lt::piece_index_t> const& pieces)
{
    auto range = Pieces(metadata, index);
    if (range.first == range.end || range.end > pieces.size())
        return false;
    for (auto piece = range.first; piece < range.end; ++piece)
    {
        if (!pieces.get_bit(lt::piece_index_t(static_cast<int>(piece))))
            return false;
    }
    return true;
}

std::int64_t HeldData(lt::file_storage const& layout, lt::file_index_t index,
    lt::typed_bitfield<lt::piece_index_t> const& pieces, bool skipped)
{
    auto const pieceLength = std::int64_t(layout.piece_length());
    auto const start = layout.file_offset(index);
    auto const end = start + layout.file_size(index);
    auto have = [&pieces](std::int64_t piece)
    {
        return piece < pieces.size() && pieces.get_bit(lt::piece_index_t(static_cast<int>(piece)));
    };
    if (skipped)
    {
        // From the file's start to the end of the last piece wholly inside it.
        auto first = (start + pieceLength - 1) / pieceLength;
        // The torrent's last piece is shorter, so it ends inside the last file.
        auto last = end == layout.total_size() ? std::int64_t(layout.num_pieces()) : end / pieceLength;
        for (auto piece = last - 1; piece >= first; --piece)
        {
            if (have(piece))
                return std::min(end, (piece + 1) * pieceLength) - start;
        }
        return 0;
    }
    // The bytes the pieces cover, as libtorrent's file progress at piece
    // granularity counts them.
    std::int64_t covered = 0;
    for (auto piece = start / pieceLength; piece * pieceLength < end; ++piece)
    {
        if (have(piece))
            covered += std::min(end, (piece + 1) * pieceLength) - std::max(start, piece * pieceLength);
    }
    return covered;
}

std::int64_t HeldReach(lt::file_storage const& layout, lt::file_index_t index,
    lt::typed_bitfield<lt::piece_index_t> const& pieces)
{
    auto const pieceLength = std::int64_t(layout.piece_length());
    auto const start = layout.file_offset(index);
    auto const end = start + layout.file_size(index);
    for (auto piece = (end + pieceLength - 1) / pieceLength - 1; piece >= 0 && piece * pieceLength < end &&
        (piece + 1) * pieceLength > start; --piece)
    {
        if (piece < pieces.size() && pieces.get_bit(lt::piece_index_t(static_cast<int>(piece))))
            return std::min(end, (piece + 1) * pieceLength) - start;
    }
    return 0;
}

lt::typed_bitfield<lt::piece_index_t> Counted(lt::torrent_info const& metadata,
    std::set<lt::file_index_t> const& proven)
{
    auto const& layout = metadata.layout();
    lt::typed_bitfield<lt::piece_index_t> counted(metadata.num_pieces(), false);
    auto mark = [&metadata, &counted](lt::file_index_t index, bool proof)
    {
        auto range = Pieces(metadata, index);
        for (auto piece = range.first; piece < range.end; ++piece)
        {
            if (proof)
                counted.set_bit(lt::piece_index_t(static_cast<int>(piece)));
            else
                counted.clear_bit(lt::piece_index_t(static_cast<int>(piece)));
        }
    };
    for (auto index : proven)
        mark(index, true);
    for (auto index : layout.file_range())
    {
        if (!layout.pad_file_at(index) && layout.file_size(index) > 0 && !proven.contains(index))
            mark(index, false);
    }
    return counted;
}

std::vector<std::string> Urls(std::vector<lt::announce_entry> const& trackers)
{
    std::vector<std::string> urls;
    for (auto const& tracker : trackers)
    {
        urls.push_back(tracker.url);
    }
    return urls;
}
}
