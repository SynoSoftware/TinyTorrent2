#include "Facts.h"
#include "Content.h"
#include <algorithm>
#include <utility>

namespace tt
{
void Facts::Revise(Change const& change)
{
    if (auto const* lost = std::get_if<Lost>(&change))
    {
        bool joined = false;
        for (auto file : lost->files)
        {
            auto item = static_cast<std::size_t>(static_cast<int>(file));
            // A lost file that the person skipped stays as it is: nothing
            // would download it.
            if (item >= lost->chosen.size() || lost->chosen[item] == lt::dont_download ||
                question_.files.contains(file))
                continue;
            if (priorities_.empty())
                priorities_ = lost->chosen;
            if (item >= priorities_.size())
                continue;
            question_.files.emplace(file, priorities_[item]);
            priorities_[item] = lt::dont_download;
            joined = true;
        }
        if (joined)
        {
            ++question_.number;
            ++question_.joins;
            question_.postponed = false;
            repairs_ = repairs_ || lost->finished;
        }
    }
    else if (auto const* chosen = std::get_if<Chosen>(&change))
    {
        auto previous = std::exchange(priorities_, chosen->priorities);
        bool left = false;
        for (auto entry = question_.files.begin(); entry != question_.files.end();)
        {
            auto item = static_cast<std::size_t>(static_cast<int>(entry->first));
            if (chosen->named.contains(entry->first) || item >= priorities_.size())
            {
                entry = question_.files.erase(entry);
                left = true;
                continue;
            }
            priorities_[item] = lt::dont_download;
            ++entry;
        }
        if (left)
            ++question_.number;
        // A file that the person makes wanted downloads, and its finish is
        // no repair.
        for (std::size_t item = 0; item < priorities_.size() && item < previous.size(); ++item)
        {
            if (previous[item] == lt::dont_download && priorities_[item] != lt::dont_download)
                repairs_ = false;
        }
    }
    else if (auto const* found = std::get_if<Found>(&change))
    {
        bool left = false;
        for (auto file : found->files)
        {
            auto entry = question_.files.find(file);
            auto item = static_cast<std::size_t>(static_cast<int>(file));
            if (entry == question_.files.end())
                continue;
            if (item < priorities_.size())
                priorities_[item] = entry->second;
            question_.files.erase(entry);
            left = true;
        }
        if (left)
            ++question_.number;
    }
    else if (auto const* postponed = std::get_if<Postponed>(&change))
    {
        if (question_.number == postponed->number)
            question_.postponed = true;
    }
    else
    {
        repairs_ = false;
    }
}

Json Facts::ToJson() const
{
    Json chosen = Json::array();
    for (auto priority : priorities_)
    {
        chosen.push_back(static_cast<std::uint8_t>(priority));
    }
    Json saved = {
        {"save_path", savePath},
        {"final_folder", finalFolder},
        {"append_suffix", appendsSuffix},
        {"layout", static_cast<int>(layout)},
        {"skip_patterns", skipPatterns},
        {"move_destination", marker ? marker->destination : std::string()},
        {"move_stage", !marker ? 0 : marker->stage == MoveStage::Returning ? 2 : static_cast<int>(marker->stage)},
        {"move_returns", marker && marker->stage == MoveStage::Returning},
        {"move_copy", marker && marker->copy ? marker->copy->path : std::string()},
        {"move_copy_bytes", marker && marker->copy ? marker->copy->bytes : 0},
        {"move_found", marker ? marker->found : std::vector<std::string>{}},
        {"move_failed", marker && marker->failed},
        {"move_download", marker && marker->mode == MoveMode::Download},
        {"torrent_file", torrentFile},
        {"verify_files", verifyFiles},
        {"paused", intent == Intent::Paused},
        {"forced", intent == Intent::Forced},
        {"ignores_seed_limits", ignoresSeedLimits},
        {"added", added},
        {"priorities", std::move(chosen)},
        {"hashes", hashes},
        {"sequential", sequential},
        {"first_last", firstLast},
        {"download_limit", downloadLimit},
        {"upload_limit", uploadLimit},
        {"repairs", repairs_}};
    if (question_.number != 0)
    {
        Json files = Json::array();
        for (auto const& [file, priority] : question_.files)
        {
            files.push_back({{"index", static_cast<int>(file)}, {"priority", static_cast<std::uint8_t>(priority)}});
        }
        saved["question"] = {{"number", question_.number}, {"postponed", question_.postponed},
            {"files", std::move(files)}};
    }
    if (trackers)
    {
        saved["trackers"] = Json::array();
        for (auto const& tracker : *trackers)
        {
            saved["trackers"].push_back({{"url", tracker.url}, {"tier", tracker.tier}});
        }
    }
    return saved;
}

// A value the record holds incorrectly keeps its default, so one damaged value
// does not cost the torrent or the rest of the list.
Facts Facts::Read(Json const& saved)
{
    Facts facts;
    facts.savePath = ReadSaved(saved, "save_path", std::string());
    facts.finalFolder = ReadSaved(saved, "final_folder", std::string());
    facts.appendsSuffix = ReadSaved(saved, "append_suffix", true);
    auto layout = ReadSaved(saved, "layout", 0);
    if (layout >= 0 && layout <= static_cast<int>(Layout::Strip))
        facts.layout = static_cast<Layout>(layout);
    if (auto patterns = ReadSaved(saved, "skip_patterns", std::string()); patterns.size() <= patternLimit)
        facts.skipPatterns = std::move(patterns);
    if (auto destination = ReadSaved(saved, "move_destination", std::string()); !destination.empty())
    {
        facts.marker = Facts::Marker{std::move(destination)};
        facts.marker->mode = ReadSaved(saved, "move_download", false) ? MoveMode::Download : MoveMode::Files;
        // A move saved without a valid stage counts as unchecked. Earlier
        // versions saved 2 for a checked move that waited for the person. A
        // move that gives its files back is saved as 2 with `move_returns`,
        // so an earlier version waits for the person instead of continuing
        // the move.
        auto stage = ReadSaved(saved, "move_stage", 0);
        bool returns = stage == 2 && ReadSaved(saved, "move_returns", false);
        if (returns)
            facts.marker->stage = MoveStage::Returning;
        else if (stage == 1 || stage == 2)
            facts.marker->stage = MoveStage::Placing;
        facts.marker->failed = (stage == 2 && !returns) || ReadSaved(saved, "move_failed", false);
        if (auto found = saved.find("move_found"); found != saved.end() && found->is_array())
        {
            for (auto const& path : *found)
            {
                if (path.is_string())
                    facts.marker->found.push_back(path.get<std::string>());
            }
        }
        if (auto copy = ReadSaved(saved, "move_copy", std::string()); !copy.empty())
            facts.marker->copy = Facts::Marker::Copy{std::move(copy), ReadSaved(saved, "move_copy_bytes",
                std::uint64_t(0))};
    }
    facts.torrentFile = ReadSaved(saved, "torrent_file", std::string());
    facts.verifyFiles = ReadSaved(saved, "verify_files", false);
    if (ReadSaved(saved, "paused", false))
    {
        facts.intent = Intent::Paused;
    }
    else if (ReadSaved(saved, "forced", false))
    {
        facts.intent = Intent::Forced;
    }
    facts.added = ReadSaved(saved, "added", std::int64_t{0});
    facts.ignoresSeedLimits = ReadSaved(saved, "ignores_seed_limits", false);
    if (auto found = saved.find("priorities"); found != saved.end() && found->is_array())
    {
        for (auto const& value : *found)
        {
            auto saved = Whole<std::uint8_t>(value);
            facts.priorities_.push_back(saved ? NearestChoice(*saved) : lt::default_priority);
        }
    }
    if (auto found = saved.find("question"); found != saved.end() && found->is_object())
    {
        facts.question_.number = ReadSaved(*found, "number", std::uint64_t(0));
        facts.question_.postponed = ReadSaved(*found, "postponed", false);
        if (auto files = found->find("files"); files != found->end() && files->is_array())
        {
            for (auto const& entry : *files)
            {
                if (!entry.is_object())
                    continue;
                auto index = ReadSaved(entry, "index", -1);
                auto value = entry.find("priority");
                auto saved = value != entry.end() ? Whole<std::uint8_t>(*value) : std::nullopt;
                auto priority = saved ? NearestChoice(*saved) : lt::dont_download;
                // The question holds only files that the saved priorities
                // skip, each with a priority that downloads.
                if (index < 0 || static_cast<std::size_t>(index) >= facts.priorities_.size() ||
                    facts.priorities_[index] != lt::dont_download || priority == lt::dont_download)
                    continue;
                facts.question_.files.emplace(lt::file_index_t(index), priority);
            }
        }
    }
    facts.repairs_ = ReadSaved(saved, "repairs", false);
    if (auto found = saved.find("hashes"); found != saved.end() && found->is_array())
    {
        for (auto const& value : *found)
        {
            if (value.is_string())
            {
                facts.hashes.push_back(value.get<std::string>());
            }
        }
    }
    facts.sequential = ReadSaved(saved, "sequential", false);
    facts.firstLast = ReadSaved(saved, "first_last", false);
    facts.downloadLimit = ReadSaved(saved, "download_limit", 0);
    facts.uploadLimit = ReadSaved(saved, "upload_limit", 0);
    if (auto found = saved.find("trackers"); found != saved.end() && found->is_array())
    {
        facts.trackers.emplace();
        for (auto const& entry : *found)
        {
            auto url = entry.is_string() ? entry.get<std::string>() : ReadSaved(entry, "url", std::string());
            if (url.empty())
            {
                continue;
            }
            lt::announce_entry tracker(url);
            tracker.tier = static_cast<std::uint8_t>(std::min(ReadSaved(entry, "tier", 0), 255));
            facts.trackers->push_back(std::move(tracker));
        }
    }
    return facts;
}
}
