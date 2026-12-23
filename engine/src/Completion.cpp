#include "Completion.h"
#include <utility>

namespace tt
{
bool Checks(lt::torrent_status::state_t state)
{
    return state == lt::torrent_status::checking_files || state == lt::torrent_status::checking_resume_data;
}

bool Completion::Changed(State state, State previous)
{
    origin_ = state;
    if (state == lt::torrent_status::downloading)
    {
        if (phase_ != CompletionPhase::Checking)
            phase_ = CompletionPhase::Downloading;
        received_ = false;
    }
    if (Checks(state))
    {
        received_ = false;
        if (phase_ == CompletionPhase::Downloading)
            phase_ = CompletionPhase::Idle;
    }
    if (state == lt::torrent_status::finished && previous == lt::torrent_status::downloading &&
        (phase_ == CompletionPhase::Downloading || phase_ == CompletionPhase::Idle || received_))
    {
        phase_ = CompletionPhase::Downloading;
        requested_ = true;
        return true;
    }
    return false;
}

void Completion::Sampled(lt::torrent_status const& previous, lt::torrent_status const& latest)
{
    received_ |= replaced_ && latest.total_payload_download > 0;
    received_ |= phase_ == CompletionPhase::Downloading &&
        latest.total_payload_download > previous.total_payload_download;
}

bool Completion::Observed(lt::torrent_status const& previous, lt::torrent_status const& latest)
{
    requested_ = false;
    if (std::exchange(replaced_, false) && latest.total_payload_download > 0)
    {
        phase_ = CompletionPhase::Downloading;
        received_ = true;
    }
    bool checking = Checks(latest.state);
    if (phase_ == CompletionPhase::Checking && !checking)
        phase_ = latest.is_finished ? CompletionPhase::Checked : CompletionPhase::Idle;
    if (latest.state == lt::torrent_status::downloading)
        phase_ = CompletionPhase::Downloading;
    // Restarting resets the counter. This fresh read can recognize a download
    // that finishes between samples; a routine status cannot establish a reset.
    received_ |= phase_ == CompletionPhase::Downloading && latest.total_payload_download > 0 &&
        latest.total_payload_download != previous.total_payload_download;
    if (checking)
    {
        received_ = false;
        if (phase_ == CompletionPhase::Downloading)
            phase_ = CompletionPhase::Idle;
        return false;
    }
    if (latest.is_finished && phase_ == CompletionPhase::Downloading)
        phase_ = std::exchange(received_, false) ? CompletionPhase::Flushing : CompletionPhase::Idle;
    return phase_ == CompletionPhase::Flushing;
}

bool Completion::FileFinished()
{
    if (origin_ != lt::torrent_status::downloading)
        return false;
    received_ = true;
    return true;
}

void Completion::Checked()
{
    if (phase_ == CompletionPhase::Checking)
        requested_ = true;
}

bool Completion::Flushed()
{
    if (phase_ != CompletionPhase::Flushing)
        return false;
    phase_ = CompletionPhase::Settling;
    return true;
}

void Completion::Rechecked()
{
    received_ = false;
    replaced_ = false;
}

void Completion::Replaced()
{
    received_ = false;
    replaced_ = true;
    origin_.reset();
    requested_ = true;
}

void Completion::Lost(bool stateChanges)
{
    requested_ = true;
    if (stateChanges)
        origin_.reset();
}

bool Completion::BeginCheck()
{
    if (phase_ != CompletionPhase::Settling)
        return false;
    phase_ = CompletionPhase::Checking;
    return true;
}

void Completion::FailCheck()
{
    if (phase_ == CompletionPhase::Checking)
        phase_ = CompletionPhase::Settling;
}

bool Completion::Finish()
{
    if (phase_ != CompletionPhase::Settling && phase_ != CompletionPhase::Checked)
        return false;
    phase_ = CompletionPhase::Idle;
    return true;
}

bool Completion::IsReached(bool done) const
{
    return done && !IsWorking();
}

bool Completion::IsWorking() const
{
    return IsDownloading() || phase_ == CompletionPhase::Checking;
}

bool Completion::IsDownloading() const
{
    return phase_ == CompletionPhase::Downloading || phase_ == CompletionPhase::Flushing;
}
}
