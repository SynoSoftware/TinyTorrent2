#pragma once

#include "Enums.h"
#include <libtorrent/torrent_status.hpp>
#include <optional>

namespace tt
{
// libtorrent checks the torrent's files in this state.
bool Checks(lt::torrent_status::state_t state);

// Whether a torrent's download has finished and reached the disk, from
// libtorrent's state changes, file completions and status samples. Each
// observation returns the one step the engine must take next.
class Completion
{
public:
    using State = lt::torrent_status::state_t;

    // Returns true when it needs a fresh status sample.
    bool Changed(State state, State previous);
    // A routine status update: payload growth while downloading counts as
    // receipt.
    void Sampled(lt::torrent_status const& previous, lt::torrent_status const& latest);
    // The fresh sample it asked for. Returns true while the download waits
    // for its write to disk, so the engine asks libtorrent to flush it.
    bool Observed(lt::torrent_status const& previous, lt::torrent_status const& latest);
    // Returns true when the file finished by downloading. Checking also
    // finishes files, and those count as nothing received.
    bool FileFinished();
    void Checked();
    // Returns true when the written download now settles its files.
    bool Flushed();
    void Rechecked();
    void Replaced();
    // Alerts were dropped: it needs a fresh sample, and a lost state change
    // leaves later file completions without a known cause.
    void Lost(bool stateChanges);
    // Returns true when a settling download starts its recheck.
    bool BeginCheck();
    void FailCheck();
    // Returns true when the download is complete, so the Completed toast is
    // due.
    bool Finish();

    bool NeedsSample() const { return requested_; }
    // The torrent is `done` and no download, write or recheck is still
    // working on it.
    bool IsReached(bool done) const;
    bool IsWorking() const;
    // Downloading, or writing what it downloaded.
    bool IsDownloading() const;
    bool IsChecking() const { return phase_ == CompletionPhase::Checking; }
    bool IsIdle() const { return phase_ == CompletionPhase::Idle; }
    bool IsSettling() const { return phase_ == CompletionPhase::Settling; }

private:
    CompletionPhase phase_ = CompletionPhase::Idle;
    bool requested_ = false;
    // Payload arrived since the download began.
    bool received_ = false;
    // A replacement's session byte counter distinguishes new payload from a recheck.
    bool replaced_ = false;
    // The latest state change, the cause of the file completions after it.
    std::optional<State> origin_;
};
}
