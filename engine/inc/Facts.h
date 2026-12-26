#pragma once

#include "Engine.h"
#include <libtorrent/announce_entry.hpp>
#include <libtorrent/download_priority.hpp>
#include <libtorrent/units.hpp>
#include <cstddef>
#include <cstdint>
#include <map>
#include <optional>
#include <set>
#include <string>
#include <variant>
#include <vector>

namespace tt
{
// The longest list of skip patterns, in characters, that the settings and a
// torrent's facts keep.
inline constexpr std::size_t patternLimit = 4096;

// What the document saves about a torrent, apart from its identity.
struct Facts
{
    // The recovery marker of a move.
    struct Marker
    {
        // The bytes at the start of an unfinished copy that a flush proved on
        // disk, which a later move continues from; see `Payload::Move`.
        struct Copy
        {
            // The copy's final path.
            std::string path;
            std::uint64_t bytes = 0;
        };

        std::string destination;
        // How far the move got.
        MoveStage stage = MoveStage::Staged;
        std::optional<Copy> copy;
        // The files that the preflight found at the destination before the
        // move changed any file there, which are the person's own.
        std::vector<std::string> found;
        // The move failed by itself and left files in both folders, so it
        // waits for the person, not for the next start.
        bool failed = false;
        MoveMode mode = MoveMode::Files;

        // A give-back resumes at startup and can delete the partial copy.
        void BeginReturn()
        {
            stage = MoveStage::Returning;
            failed = false;
            copy.reset();
        }

        // A failed move can delete the unfinished copies, so their proof goes too.
        void Fail()
        {
            failed = true;
            copy.reset();
        }
    };

    // The lost files that the person wanted and has not answered for, each
    // with the priority the person gave it. Its saved priority is "do not
    // download" meanwhile, so every reader of the priorities reads the truth
    // without knowing the question.
    struct Question
    {
        // Rises at each change, so an answer acts only on the question that
        // the person saw.
        std::uint64_t number = 0;
        // Rises only when files join, so a search that saw the question
        // still covers it after the person answers for some of its files.
        // Not saved: each start searches every question again.
        std::uint64_t joins = 0;
        // The person closed the notice about these files, so it stays closed
        // until more files join.
        bool postponed = false;
        std::map<lt::file_index_t, lt::download_priority_t> files;

        bool operator==(Question const&) const = default;
    };
    // A look found `files` without their data. `chosen` is every file's
    // priority as the torrent downloads it, and `finished` whether
    // libtorrent calls the torrent finished.
    struct Lost
    {
        std::vector<lt::file_index_t> files;
        std::vector<lt::download_priority_t> chosen;
        bool finished = false;
    };
    // The person chose `priorities` for every file. The files that the
    // choice `named` leave the question with their new priority; the others
    // stay in it.
    struct Chosen
    {
        std::vector<lt::download_priority_t> priorities;
        std::set<lt::file_index_t> named;
    };
    // The files hold their data again, as a check or a move verified, so
    // they leave the question with the priority the person gave them.
    struct Found
    {
        std::vector<lt::file_index_t> files;
    };
    // The person closed the notice while the question had this number. A
    // question that changed since keeps its notice.
    struct Postponed
    {
        std::uint64_t number = 0;
    };
    // libtorrent called the torrent finished again, so the repair ended.
    struct Repaired
    {
    };
    using Change = std::variant<Lost, Chosen, Found, Postponed, Repaired>;

    std::string savePath;
    std::string finalFolder;
    bool appendsSuffix = true;
    Layout layout = Layout::Keep;
    std::string skipPatterns;
    std::optional<Marker> marker;
    // The .torrent file it was added from, which Removal can delete; empty
    // for a magnet. The file may have moved or gone since.
    std::string torrentFile;
    bool verifyFiles = false;
    Intent intent = Intent::Resumed;
    bool ignoresSeedLimits = false;
    // When it was added, in seconds since 1970.
    std::int64_t added = 0;
    std::vector<std::string> hashes;
    // No choice retains the resume trackers; an empty choice removes them.
    std::optional<std::vector<lt::announce_entry>> trackers;
    bool sequential = false;
    bool firstLast = false;
    // In bytes a second; 0 means no limit.
    int downloadLimit = 0;
    int uploadLimit = 0;

    // Empty means the default priorities, once the metadata is known.
    std::vector<lt::download_priority_t> const& Priorities() const { return priorities_; }
    Question const& Asked() const { return question_; }
    // Files joined the question while libtorrent called the torrent
    // finished, so the download of the pieces they shared with their
    // neighbours is a repair, which Completion passes over.
    bool Repairs() const { return repairs_; }
    // The one writer of the question, of the saved priorities and of the
    // repair mark, which change together, so the question holds only skipped
    // files.
    void Revise(Change const& change);

    Json ToJson() const;
    static Facts Read(Json const& saved);

private:
    std::vector<lt::download_priority_t> priorities_;
    Question question_;
    bool repairs_ = false;
};
}
