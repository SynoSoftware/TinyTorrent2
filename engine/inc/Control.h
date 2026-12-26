#pragma once

#include "Problem.h"
#include <libtorrent/torrent_status.hpp>
#include <libtorrent/units.hpp>
#include <cstdint>
#include <memory>
#include <optional>
#include <variant>
#include <vector>

namespace tt
{
// How far a torrent has got with its files: the data it has, the data a
// finished torrent uploaded, and how far a check read. A download's upload
// does not count, because a download whose drive is full keeps uploading.
struct FileProgress
{
    std::int64_t done = 0;
    std::int64_t uploaded = 0;
    int checked = 0;

    static FileProgress Of(lt::torrent_status const& status);
    bool Beyond(FileProgress const& earlier) const;
    bool operator==(FileProgress const&) const = default;
};

// A torrent's storage control: its storage failure, the failure of its move
// to the final folder, and its storage job. Only Decide changes them, one
// event at a time, and it returns what the engine must do. It reads no clock,
// handle or disk, and it never resumes a torrent: the engine applies the
// person's intent with the holds after each change.
class Control
{
public:
    // Where a failure stands. Both failures climb one ladder: one automatic
    // continue at once, then a stop that the minute check continues once,
    // then the person. A failed final-folder move enters at the stop.
    struct Ladder
    {
        FailureStage stage = FailureStage::Recovering;
        StorageRetry level = StorageRetry::Automatic;

        // The engine continues the torrent: at once from Recovering, and
        // after the minute check from Stopped.
        void Continue();
        // The failure returned after a continue, or waiting cannot fix it.
        void Stop(bool retryable);
        // The failure returned before the torrent got further, so it recovers
        // again at the same level.
        void Return();
        // The location stopped answering. Waiting fixes that, so the next
        // continue is automatic again.
        void LoseLocation();
        // The location answers again.
        void FindLocation();
        // The failure waits at Stopped or Person, so it shows the Retry
        // button.
        bool Waits() const;
        bool operator==(Ladder const&) const = default;
    };

    // A disk or status error, a stalled check, a failed reload or name
    // preparation, or a rename whose folder did not answer or whose error
    // no wait fixes. Once one error needs the person, the failure stays so.
    struct Failed
    {
        Problem cause;
        bool retryable = true;
        bool fromStatus = false;
    };

    // A storage failure, from its first error until the torrent gets
    // further, other work removes its cause, or the person answers.
    struct Failure
    {
        Ladder ladder;
        // The errors of the failure that no work has cleared, each once, the
        // latest last; the row shows the latest. Work that clears one leaves
        // the others, so a stop keeps the error that caused it. A Continued
        // failure hides them, and the error that returns replaces them.
        std::vector<Problem> causes;
        bool retryable = true;
        // Where the torrent was when the engine continued it. Empty until
        // the first progress after a reload is known. Progress, not time,
        // tells a returning failure from a new one, so an error that returns
        // at once and one that Windows takes minutes to report are judged
        // alike.
        std::optional<FileProgress> progress;

        void Record(Failed const& failed);
        bool operator==(Failure const&) const = default;
    };

    // A failure's job in flight: the storage failure's release, probe,
    // minute check or reload, or the failed move's final-folder check. Each
    // result carries the record of its job, and a result whose record is no
    // longer one of the torrent's jobs changes nothing.
    struct Job
    {
        JobKind kind = JobKind::Release;
    };

    // What the engine knows of the torrent now.
    struct Reality
    {
        // Nothing while libtorrent checks the resume data.
        std::optional<FileProgress> progress;
        // libtorrent checks the files, so a continue reloads the torrent from
        // its resume data, which continues the check after its pieces.
        bool checking = false;
        // A move, a rename, name preparation or a mark uses the files, so no
        // probe, check or continue starts.
        bool fileWork = false;
    };

    // The folder does not answer.
    struct Absent
    {
    };
    // The folder answers, but the cause remains: the failed file does not
    // open with the access the torrent needs, the folder takes no new file,
    // or the drive lacks room.
    struct Unusable
    {
    };
    // The folder answers and, for the minute check, takes the torrent's files
    // again.
    struct Usable
    {
        // The files whose data is gone; none for the final folder. A result
        // of the torrent's own job records them, also after its failure
        // ended.
        std::vector<lt::file_index_t> lost;
    };
    // What a minute check found at a folder. A probe finds only whether the
    // folder answers.
    using Finding = std::variant<Absent, Unusable, Usable>;

    struct Released
    {
        std::shared_ptr<Job const> job;
    };
    // Nothing when the probe's worker failed.
    struct Probed
    {
        std::shared_ptr<Job const> job;
        std::optional<std::variant<Absent, Usable>> finding;
    };
    // The torrent's own folder or the final folder, by the job's kind;
    // nothing when the check's worker failed.
    struct Checked
    {
        std::shared_ptr<Job const> job;
        std::optional<Finding> finding;
    };
    // Nothing when the torrent got its new handle.
    struct Reloaded
    {
        std::shared_ptr<Job const> job;
        std::optional<Failed> failure;
    };
    // The person's answer, or the torrent's removal.
    struct Answered
    {
        FailureAnswer answer = FailureAnswer::Retry;
    };
    // Other work removed this cause, such as names chosen at last.
    struct Cleared
    {
        Problem cause;
    };
    // A move gave the torrent its new folder, so its failure ends and the
    // result of a job on the old folder changes nothing.
    struct Replaced
    {
        // The lost files that the move's own reload left out of the new
        // folder's pieces or verified there, so they wait for no reload.
        std::vector<lt::file_index_t> lost;
    };
    // libtorrent's handle of the torrent was replaced, by a new handle or by
    // the parameters of an add that failed, so a release, probe or minute
    // check on the old one ends. The reload that replaced it ends with its
    // own result.
    struct Dropped
    {
    };
    // Once a second for a torrent with a failure; `minute` once a minute.
    struct Due
    {
        bool minute = false;
    };
    // A look ended without a failure: the files whose data is gone, and
    // whether files of the question are back and proven, so a reload gives
    // their pieces back.
    struct Looked
    {
        std::vector<lt::file_index_t> lost;
        bool back = false;
    };
    // `final`: the move is the engine's own move to the final folder. Any
    // other move ends the failed move to the final folder.
    struct MoveStarted
    {
        bool final = false;
    };
    struct MoveEnded
    {
        std::optional<Problem> failure;
        // The engine's own move to the final folder failed and left the
        // files complete where they were, so it can run again by itself.
        bool final = false;
    };
    using Event = std::variant<Failed, Released, Probed, Checked, Reloaded, Answered, Cleared, Replaced, Dropped,
        Due, Looked, MoveStarted, MoveEnded>;

    struct Effects
    {
        // The jobs to start, each now its failure's job: at most one for each
        // failure.
        std::vector<std::shared_ptr<Job const>> jobs;
        // libtorrent's error and upload mode clear, so the torrent can run.
        bool clear = false;
        // The failed move to the final folder may run again.
        bool retryMove = false;
        // The control state changed, so the engine applies the torrent's
        // running state and shows the change.
        bool changed = false;
    };

    // Changes the control state for one event and returns what the engine
    // must do.
    Effects Decide(Event const& event, Reality const& reality);

    // The failures, for the engine's log and the transition check. The
    // failed move to the final folder has its cause in the torrent's
    // `moveError`.
    std::optional<Failure> const& Storage() const { return storage_; }
    std::optional<Ladder> const& FinalMove() const { return finalMove_; }
    // The storage failure's job.
    std::shared_ptr<Job const> Running() const { return job_; }
    // The failed move's final-folder check.
    std::shared_ptr<Job const> Checking() const { return checkJob_; }
    // The job is one of the torrent's current jobs, so its result counts.
    bool Owns(std::shared_ptr<Job const> const& job) const;
    // The torrent stays paused: a storage failure that is not Continued, a
    // release or reload that uses its files, or a reload that is wanted. A
    // held torrent reports no new status error, so a reload that fails while
    // no failure holds the torrent starts one.
    bool Holds() const;
    // A reload is wanted: files that lost their data, or files of the
    // question that are back, wait for it, and it waits for the torrent's
    // file work to end. Until then the torrent stays paused and does not
    // finish; other file work may run.
    bool AwaitsReload() const;
    // A release or reload uses the torrent's files.
    bool Busy() const;
    // Storage recovery owns the torrent's files: a failure that recovers, or
    // a release or reload.
    bool Recovers() const;
    // The storage failure's cause, while the failure holds the torrent.
    std::optional<Problem> Cause() const;
    // A failure waits at Stopped or Person, so it shows the Retry button.
    bool NeedsPerson() const;
    // The storage failure waits at Stopped or Person, so the torrent does
    // not use its folder until the minute check or the person continues it.
    bool StorageWaits() const;
    // A recovering failure waits for a location that does not answer.
    bool AwaitsLocation() const;
    // A failure needs the engine's Due.
    bool Failing() const;
    // Due starts a probe once the torrent's files are free.
    bool WantsProbe() const;
    // The files whose data is gone. Each checkpoint leaves out their pieces
    // until a reload drops them, so a start after a cut downloads only those
    // files again instead of checking every one.
    std::vector<lt::file_index_t> const& Lost() const { return lost_; }

    bool operator==(Control const&) const = default;

private:
    void On(Failed const& failed, Reality const& reality, Effects& effects);
    void On(Released const& released, Reality const& reality, Effects& effects);
    void On(Probed const& probed, Reality const& reality, Effects& effects);
    void On(Checked const& checked, Reality const& reality, Effects& effects);
    void On(Reloaded const& reloaded, Reality const& reality, Effects& effects);
    void On(Answered const& answered, Reality const& reality, Effects& effects);
    void On(Cleared const& cleared, Reality const& reality, Effects& effects);
    void On(Replaced const& replaced, Reality const& reality, Effects& effects);
    void On(Dropped const& dropped, Reality const& reality, Effects& effects);
    void On(Due const& due, Reality const& reality, Effects& effects);
    void On(Looked const& looked, Reality const& reality, Effects& effects);
    void On(MoveStarted const& started, Reality const& reality, Effects& effects);
    void On(MoveEnded const& ended, Reality const& reality, Effects& effects);
    // Ends the job in `slot` when `job` is its record of `kind`; false for a
    // late result.
    static bool End(std::shared_ptr<Job>& slot, std::shared_ptr<Job const> const& job, JobKind kind);
    static void Start(std::shared_ptr<Job>& slot, Job job, Effects& effects);
    // Adds the files a probe or minute check found without their data.
    void Lose(std::vector<lt::file_index_t> lost);
    // Removes the files whose pieces a move's reload already settled.
    void Forget(std::vector<lt::file_index_t> const& settled);
    // The ladder, once the location answers a recovering failure.
    void Judge(Reality const& reality, Effects& effects);
    // Continues the torrent at the next level, through a reload when the
    // files lost data or libtorrent checks them.
    void Continue(Reality const& reality, Effects& effects);

    std::optional<Failure> storage_;
    std::optional<Ladder> finalMove_;
    std::shared_ptr<Job> job_;
    std::shared_ptr<Job> checkJob_;
    std::vector<lt::file_index_t> lost_;
    // Files of the question are back and proven, so a reload gives their
    // pieces back.
    bool restores_ = false;
};
}
