#include "View.h"
#include "Torrent.h"
#include <libtorrent/hex.hpp>
#include <libtorrent/magnet_uri.hpp>
#include <algorithm>
#include <charconv>
#include <chrono>
#include <ctime>
#include <initializer_list>
#include <iterator>
#include <set>
#include <string_view>
#include <utility>

namespace tt
{
namespace
{
char const* ToString(PeerState state)
{
    switch (state)
    {
    case PeerState::Connecting: return "connecting";
    case PeerState::Handshake: return "handshake";
    case PeerState::Connected: return "connected";
    }
    return "";
}

char const* ToString(PeerEncryption encryption)
{
    switch (encryption)
    {
    case PeerEncryption::Unknown: return "unknown";
    case PeerEncryption::Plain: return "plain";
    case PeerEncryption::Handshake: return "handshake";
    case PeerEncryption::Rc4: return "rc4";
    case PeerEncryption::Tls: return "tls";
    }
    return "";
}

char const* ToString(TrackerStatus status)
{
    switch (status)
    {
    case TrackerStatus::Disabled: return "disabled";
    case TrackerStatus::Announcing: return "announcing";
    case TrackerStatus::Working: return "working";
    case TrackerStatus::Error: return "error";
    case TrackerStatus::Waiting: return "waiting";
    }
    return "";
}

template <typename Text>
void Append(Text& text, std::string_view part)
{
    text.insert(text.end(), part.begin(), part.end());
}

template <typename Text, typename Number>
void AppendNumber(Text& text, Number value)
{
    char buffer[32];
    auto end = std::to_chars(buffer, std::end(buffer), value).ptr;
    text.insert(text.end(), buffer, end);
}

// "address:port", with an IPv6 address in brackets.
template <typename Text>
void AppendEndpoint(Text& text, lt::tcp::endpoint const& endpoint)
{
    auto v6 = endpoint.address().is_v6();
    if (v6) text.push_back('[');
    Append(text, endpoint.address().to_string());
    if (v6) text.push_back(']');
    text.push_back(':');
    AppendNumber(text, endpoint.port());
}

std::string DescribeEndpoint(lt::tcp::endpoint const& endpoint)
{
    std::string text;
    AppendEndpoint(text, endpoint);
    return text;
}

using Bytes = std::vector<std::uint8_t>;

// A peer names its own client, so the name can hold any bytes. The JSON
// library writes anything but plain ASCII, escaping it and replacing invalid
// UTF-8 as the pipe does.
void AppendString(Bytes& text, std::string_view value)
{
    auto plain = std::all_of(value.begin(), value.end(),
        [](char c) { return c >= ' ' && c <= '~' && c != '"' && c != '\\'; });
    if (!plain)
    {
        Append(text, Json(std::string(value)).dump(-1, ' ', false, Json::error_handler_t::replace));
        return;
    }
    text.push_back('"');
    Append(text, value);
    text.push_back('"');
}

// `"name":`, after a comma unless it starts the object.
void AppendName(Bytes& text, std::string_view name)
{
    if (text.back() != '{') text.push_back(',');
    text.push_back('"');
    Append(text, name);
    Append(text, "\":");
}

void AppendBool(Bytes& text, std::string_view name, bool value)
{
    AppendName(text, name);
    Append(text, value ? "true" : "false");
}

// The names of the flags that are set, as a JSON array.
template <typename Flags>
void AppendFlags(Bytes& text, std::string_view name, Flags flags,
    std::initializer_list<std::pair<Flags, std::string_view>> names)
{
    AppendName(text, name);
    text.push_back('[');
    for (auto const& [flag, word] : names)
    {
        if (!bool(flags & flag)) continue;
        if (text.back() != '[') text.push_back(',');
        AppendString(text, word);
    }
    text.push_back(']');
}

void AppendWait(Bytes& text, std::string_view name, lt::bandwidth_state_flags_t state)
{
    AppendFlags(text, name, state, {{lt::peer_info::bw_limit, "limit"}, {lt::peer_info::bw_network, "network"},
        {lt::peer_info::bw_disk, "disk"}});
}

void AppendSources(Bytes& text, lt::peer_source_flags_t source)
{
    AppendFlags(text, "sources", source, {{lt::peer_info::tracker, "tracker"}, {lt::peer_info::dht, "dht"},
        {lt::peer_info::pex, "pex"}, {lt::peer_info::lsd, "lsd"}, {lt::peer_info::resume_data, "resume"},
        {lt::peer_info::incoming, "incoming"}});
}

// The torrent's connected peers, then the known peers that are not connected,
// written as JSON text: a large swarm needs no JSON object per peer.
Json DescribePeers(Detail const& detail)
{
    Bytes text;
    text.reserve(detail.peers.size() * 512 + detail.knownPeers.size() * 96 + 2);
    text.push_back('[');
    std::vector<lt::tcp::endpoint> connected;
    connected.reserve(detail.peers.size());
    for (auto const& peer : detail.peers)
    {
        if (text.back() != '[') text.push_back(',');
        text.push_back('{');
        AppendName(text, "endpoint");
        std::string_view transport = bool(peer.flags & lt::peer_info::utp_socket) ? "utp" : "tcp";
        if (bool(peer.flags & lt::peer_info::i2p_socket))
        {
            transport = "i2p";
#if TORRENT_USE_I2P
            AppendString(text, lt::aux::to_hex(peer.i2p_destination().to_string()));
#else
            AppendString(text, "");
#endif
        }
        else
        {
            text.push_back('"');
            AppendEndpoint(text, peer.remote_endpoint());
            text.push_back('"');
            connected.push_back(peer.remote_endpoint());
        }
        auto webSeed = bool(peer.connection_type & (lt::peer_info::web_seed | lt::peer_info::http_seed));
        if (webSeed)
        {
            transport = "http";
        }
        auto state = PeerState::Connected;
        if (bool(peer.flags & lt::peer_info::connecting))
        {
            state = PeerState::Connecting;
        }
        else if (!webSeed && bool(peer.flags & lt::peer_info::handshake))
        {
            state = PeerState::Handshake;
        }
        auto encryption = PeerEncryption::Unknown;
        if (!webSeed && state == PeerState::Connected)
        {
            if (bool(peer.flags & lt::peer_info::ssl_socket))
                encryption = PeerEncryption::Tls;
            else if (bool(peer.flags & lt::peer_info::rc4_encrypted))
                encryption = PeerEncryption::Rc4;
            else if (bool(peer.flags & lt::peer_info::plaintext_encrypted))
                encryption = PeerEncryption::Handshake;
            else
                encryption = PeerEncryption::Plain;
        }
        AppendName(text, "client");
        AppendString(text, peer.client);
        AppendName(text, "role");
        AppendString(text, bool(peer.flags & lt::peer_info::seed) ? "seed" :
            state == PeerState::Connected && !webSeed ? "leecher" : "unknown");
        AppendName(text, "transport");
        AppendString(text, transport);
        AppendBool(text, "incoming", !bool(peer.flags & lt::peer_info::outgoing_connection));
        AppendName(text, "state");
        AppendString(text, ToString(state));
        AppendName(text, "encryption");
        AppendString(text, ToString(encryption));
        AppendBool(text, "interested", bool(peer.flags & lt::peer_info::interesting));
        AppendBool(text, "choked", bool(peer.flags & lt::peer_info::choked));
        AppendBool(text, "remote_interested", bool(peer.flags & lt::peer_info::remote_interested));
        AppendBool(text, "remote_choked", bool(peer.flags & lt::peer_info::remote_choked));
        AppendWait(text, "read_wait", peer.read_state);
        AppendWait(text, "write_wait", peer.write_state);
        AppendSources(text, peer.source);
        AppendName(text, "progress");
        AppendNumber(text, peer.progress_ppm / 1'000'000.0);
        AppendName(text, "download_rate");
        AppendNumber(text, peer.payload_down_speed);
        AppendName(text, "upload_rate");
        AppendNumber(text, peer.payload_up_speed);
        AppendName(text, "downloaded");
        AppendNumber(text, peer.total_download);
        AppendName(text, "uploaded");
        AppendNumber(text, peer.total_upload);
        text.push_back('}');
    }
    std::sort(connected.begin(), connected.end());
    for (auto const& peer : detail.knownPeers)
    {
        if (std::binary_search(connected.begin(), connected.end(), peer.endpoint)) continue;
        if (text.back() != '[') text.push_back(',');
        Append(text, "{\"endpoint\":\"");
        AppendEndpoint(text, peer.endpoint);
        Append(text, "\",\"state\":\"known\"");
        AppendName(text, "role");
        AppendString(text, peer.seed ? "seed" : "unknown");
        AppendSources(text, peer.source);
        text.push_back('}');
    }
    text.push_back(']');
    return Fragment(std::move(text));
}

TrackerStatus ClassifyTracker(lt::announce_infohash const& state, bool usable)
{
    if (!usable) return TrackerStatus::Disabled;
    if (state.updating) return TrackerStatus::Announcing;
    if (state.last_error || state.fails > 0) return TrackerStatus::Error;
    return state.start_sent ? TrackerStatus::Working : TrackerStatus::Waiting;
}

TrackerStatus PreferStatus(TrackerStatus current, TrackerStatus candidate)
{
    for (auto status : {TrackerStatus::Announcing, TrackerStatus::Working,
        TrackerStatus::Error, TrackerStatus::Waiting, TrackerStatus::Disabled})
    {
        if (status == current || status == candidate) return status;
    }
    return TrackerStatus::Disabled;
}

// One tracker's row. `now` and `wall` are the same moment on libtorrent's
// clock and the system clock, read once for the whole list.
Json DescribeTracker(lt::announce_entry const& tracker, lt::info_hash_t const& hashes,
    lt::time_point now, std::time_t wall)
{
    auto summary = tracker.endpoints.empty() ? TrackerStatus::Waiting : TrackerStatus::Disabled;
    std::string message;
    int seedCount = -1;
    int leecherCount = -1;
    int downloadCount = -1;
    std::int64_t next = 0;
    auto endpoints = Json::array();
    for (auto const& endpoint : tracker.endpoints)
    {
        for (auto version : {lt::protocol_version::V1, lt::protocol_version::V2})
        {
            if (!hashes.has(version))
            {
                continue;
            }
            auto const& state = endpoint.info_hashes[version];
            auto usable = endpoint.enabled && (tracker.fail_limit == 0 || state.fails < tracker.fail_limit);
            auto status = ClassifyTracker(state, usable);
            auto diagnostic = state.message;
            if (diagnostic.empty() && state.last_error)
            {
                diagnostic = state.last_error.message();
            }
            auto preferred = PreferStatus(summary, status);
            if (preferred != summary)
            {
                summary = preferred;
                message.clear();
            }
            if (status == summary && !diagnostic.empty())
            {
                message = diagnostic;
            }
            endpoints.push_back({{"address", DescribeEndpoint(endpoint.local_endpoint)},
                {"version", version == lt::protocol_version::V1 ? "v1" : "v2"},
                {"status", ToString(status)}, {"failures", static_cast<int>(state.fails)},
                {"message", std::move(diagnostic)}});
            if (!endpoint.enabled)
            {
                continue;
            }
            seedCount = std::max(seedCount, state.scrape_complete);
            leecherCount = std::max(leecherCount, state.scrape_incomplete);
            downloadCount = std::max(downloadCount, state.scrape_downloaded);
            if (usable && state.next_announce != (lt::time_point32::min)())
            {
                auto time = wall + std::max<std::int64_t>(0,
                    std::chrono::duration_cast<std::chrono::seconds>(
                        std::max(state.next_announce, state.min_announce) - now).count());
                if (next == 0 || time < next)
                {
                    next = time;
                }
            }
        }
    }
    return {{"url", tracker.url}, {"tier", tracker.tier}, {"status", ToString(summary)}, {"seed_count", seedCount},
        {"leecher_count", leecherCount}, {"download_count", downloadCount}, {"next_announce", next},
        {"message", message}, {"endpoints", std::move(endpoints)}};
}

Json DescribeTrackers(std::vector<lt::announce_entry> const& trackers, lt::info_hash_t const& hashes)
{
    Json data;
    data["trackers"] = Json::array();
    auto now = lt::clock_type::now();
    auto wall = std::chrono::system_clock::to_time_t(std::chrono::system_clock::now());
    for (auto const& tracker : trackers)
    {
        data["trackers"].push_back(DescribeTracker(tracker, hashes, now, wall));
    }
    return data;
}

Json DescribeGeneral(Torrent const& torrent, std::shared_ptr<lt::torrent_info const> const& metadata,
    std::vector<lt::announce_entry> const& trackers)
{
    auto name = torrent.Name();
    Json data;
    data["name"] = name;
    data["folder"] = torrent.Folder();
    data["save_path"] = torrent.facts.savePath;
    data["hashes"] = torrent.Hashes();
    data["comment"] = torrent.comment;
    data["creator"] = torrent.creator;
    data["created"] = torrent.created;
    data["piece_size"] = metadata ? metadata->piece_length() : 0;
    data["piece_count"] = metadata ? metadata->num_pieces() : 0;
    data["private"] = metadata ? Json(metadata->priv()) : Json();
    lt::add_torrent_params magnet;
    magnet.ti = metadata;
    magnet.info_hashes = metadata ? metadata->info_hashes() : torrent.handle.info_hashes();
    magnet.name = name;
    magnet.trackers = Urls(trackers);
    data["magnet"] = lt::make_magnet_uri(magnet);
    return data;
}

// Names, sizes and pieces come in pages from the `files` command, and the
// values that change while it downloads come for the rows the browser names.
Json DescribeFiles(std::shared_ptr<lt::torrent_info const> const& metadata)
{
    return {{"file_count", metadata ? metadata->num_files() : 0}};
}

Json DescribePieces(Torrent const& torrent, std::shared_ptr<lt::torrent_info const> const& metadata,
    Detail const& detail)
{
    auto const& current = detail.status;
    auto count = metadata ? metadata->num_pieces() : 0;
    Json data;
    data["piece_size"] = metadata ? metadata->piece_length() : 0;
    data["peer_count"] = torrent.status.num_peers;
    data["verified"] = Json::array();
    std::vector<bool> wanted(count, false);
    if (metadata)
    {
        auto const& files = metadata->layout();
        auto priorities = torrent.ChosenPriorities(metadata);
        for (auto index : files.file_range())
        {
            if (files.pad_file_at(index) || files.file_size(index) == 0 ||
                priorities[static_cast<int>(index)] == lt::dont_download)
                continue;
            auto pieces = Pieces(*metadata, index);
            std::fill(wanted.begin() + pieces.first, wanted.begin() + pieces.end, true);
        }
    }
    data["wanted"] = std::move(wanted);
    for (int index = 0; index < count; ++index)
    {
        data["verified"].push_back(current.is_seeding ||
            (index < current.pieces.size() && current.pieces[lt::piece_index_t(index)]));
    }
    auto availability = detail.availability;
    availability.resize(count, 0);
    data["availability"] = std::move(availability);
    data["downloading"] = Json::array();
    if (metadata)
    {
        for (auto const& [index, bytes] : detail.downloading)
        {
            data["downloading"].push_back({{"index", static_cast<int>(index)},
                {"progress", std::clamp(double(bytes) / metadata->piece_size(index), 0.0, 1.0)}});
        }
    }
    return data;
}
}

std::optional<Json> DescribeFilePage(Torrent const& torrent, int offset, bool paths,
    std::optional<lt::typed_bitfield<lt::piece_index_t>> const& pieces)
{
    auto metadata = torrent.Metadata();
    Json data = {{"torrent_id", torrent.torrentId}, {"offset", offset},
        {"file_count", metadata ? metadata->num_files() : 0}, {"files", Json::array()}};
    if (!metadata)
    {
        return data;
    }
    auto const& storage = metadata->layout();
    auto masks = torrent.ChoiceMasks();
    auto& files = data["files"];
    std::size_t names = 0;
    // A file's data is on disk when it is neither lost nor in the question,
    // and every piece of it is verified or it has its record: the reload
    // drops the pieces that a lost file shares with its neighbours, whose own
    // bytes stay.
    auto const* have = torrent.kept ? &*torrent.kept :
        torrent.waiting ? &torrent.waiting->params.have_pieces : pieces ? &*pieces : nullptr;
    std::set<lt::file_index_t> lost(torrent.control.Lost().begin(), torrent.control.Lost().end());
    auto const& asked = torrent.facts.Asked().files;
    for (int item = offset; item < storage.num_files() && files.size() < filePage && names < filePageNames; ++item)
    {
        lt::file_index_t index(item);
        auto range = Pieces(*metadata, index);
        bool missing = asked.contains(index);
        bool onDisk = false;
        if (!missing && !lost.contains(index))
        {
            if (torrent.records.contains(index))
                onDisk = true;
            else if (!have)
                return std::nullopt;
            else
                onDisk = Complete(*metadata, index, *have);
        }
        Json file = {{"index", item}, {"size", storage.file_size(index)}, {"padding", storage.pad_file_at(index)},
            {"first_piece", range.first}, {"end_piece", range.end},
            {"priority", static_cast<std::uint8_t>(torrent.ChosenPriority(storage, index, masks))},
            {"missing", missing}, {"on_disk", onDisk}};
        if (paths)
        {
            auto path = storage.file_path(index);
            names += path.size();
            file["path"] = std::move(path);
            file["disk_path"] = DiskPath(torrent, index);
        }
        files.push_back(std::move(file));
    }
    return data;
}

Json DiskPath(Torrent const& torrent, lt::file_index_t index)
{
    auto const& names = torrent.names;
    return names && names->metadata ? Json(names->mappings.file_path(names->metadata->layout(), index)) : Json();
}

Json Describe(Torrent const& torrent, TorrentView view, Detail const& detail,
    std::shared_ptr<lt::torrent_info const> const& metadata)
{
    Json data = {{"torrent_id", torrent.torrentId}, {"metadata_ready", bool(metadata)}};
    switch (view)
    {
    case TorrentView::Peers:
        if (detail.Has(DetailKind::Peers))
            data["peers"] = DescribePeers(detail);
        else
            data["peers"] = nullptr;
        break;
    case TorrentView::Trackers:
        if (detail.Has(DetailKind::Trackers))
            data.update(DescribeTrackers(detail.trackers, torrent.handle.info_hashes()));
        else
            data["trackers"] = nullptr;
        break;
    case TorrentView::General:
        data.update(DescribeGeneral(torrent, metadata, detail.trackers));
        if (!detail.Has(DetailKind::Trackers))
            data["magnet"] = nullptr;
        break;
    case TorrentView::Files:
        data.update(DescribeFiles(metadata));
        break;
    case TorrentView::Pieces:
        if (!metadata || (detail.Has(DetailKind::Status) &&
            detail.Has(DetailKind::Availability) &&
            detail.Has(DetailKind::Downloading)))
            data.update(DescribePieces(torrent, metadata, detail));
        break;
    }
    return data;
}

// Choices that wait for busy files are saved, so they show before libtorrent
// has them.
std::optional<std::vector<lt::download_priority_t>> ShownPriorities(Torrent const& torrent, Detail const& detail)
{
    if (torrent.prioritiesPending)
        return torrent.facts.Priorities();
    if (detail.Has(DetailKind::Priorities))
        return detail.priorities;
    return std::nullopt;
}
}
