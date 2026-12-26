// Feeds event sequences to Control::Decide and checks the stage, level and
// effects that the storage rules in engine.md predict. The pipe checks cannot
// order a share disconnect, a release and a probe result, and these sequences
// depend on that order.
#include "Torrent.h"
#include <algorithm>
#include <cstdio>
#include <functional>
#include <memory>
#include <optional>
#include <source_location>
#include <string>
#include <vector>

using namespace tt;

namespace
{
int failures = 0;
std::string current;

void Expect(bool holds, char const* what, std::source_location where = std::source_location::current())
{
    if (holds)
    {
        return;
    }
    ++failures;
    std::printf("FAIL %s: %s (line %u)\n", current.c_str(), what, static_cast<unsigned>(where.line()));
}

Problem const disk{ProblemKind::DiskFull};
Problem const absentShare{ProblemKind::DownloadPathUnavailable};
Problem const stalled{ProblemKind::DriveStalled};
Problem const names{ProblemKind::DownloadPathMissing};

FileProgress At(std::int64_t done)
{
    return {done, 0, 0};
}

std::vector<lt::file_index_t> const lostFiles{lt::file_index_t(2)};

// One torrent's control and what the engine knows of the torrent.
struct Subject
{
    Control control;
    Control::Reality reality{.progress = At(100)};
    Control::Effects last;

    Control::Effects const& Send(Control::Event const& event)
    {
        last = control.Decide(event, reality);
        return last;
    }
    std::shared_ptr<Control::Job const> Job() const
    {
        return control.Running();
    }
    void Fail(Problem const& cause = disk, bool retryable = true)
    {
        Send(Control::Failed{cause, retryable});
    }
    void Release()
    {
        Send(Control::Released{Job()});
    }
    void Probe(std::vector<lt::file_index_t> lost = {})
    {
        Send(Control::Probed{Job(), Control::Usable{std::move(lost)}});
    }
    void ProbeAbsent()
    {
        Send(Control::Probed{Job(), Control::Absent{}});
    }
    // The minute check of the torrent's own folder.
    void Check(Control::Finding finding)
    {
        Send(Control::Checked{Job(), std::move(finding)});
    }
    // The minute check of the failed move's final folder.
    void CheckFinal(Control::Finding finding)
    {
        Send(Control::Checked{control.Checking(), std::move(finding)});
    }
    void Reload(bool done)
    {
        Send(Control::Reloaded{Job(), done ? std::nullopt : std::optional(Control::Failed{disk})});
    }
    void Answer(FailureAnswer answer = FailureAnswer::Retry)
    {
        Send(Control::Answered{answer});
    }
    void Due(bool minute = false)
    {
        Send(Control::Due{minute});
    }
    // A look that the driver started found files without their data, or
    // files of the question back.
    void Look(std::vector<lt::file_index_t> lost = lostFiles, bool back = false)
    {
        Send(Control::Looked{std::move(lost), back});
    }
    // The engine's own move to the final folder fails with its files
    // complete where they were.
    void MoveFails()
    {
        Send(Control::MoveEnded{Problem{ProblemKind::MoveFailed}, true});
    }

    std::optional<FailureStage> Stage() const
    {
        return control.Storage() ? std::optional(control.Storage()->ladder.stage) : std::nullopt;
    }
    std::optional<StorageRetry> Level() const
    {
        return control.Storage() ? std::optional(control.Storage()->ladder.level) : std::nullopt;
    }
    std::optional<FailureStage> MoveStage() const
    {
        return control.FinalMove() ? std::optional(control.FinalMove()->stage) : std::nullopt;
    }
    bool Runs(JobKind kind) const
    {
        return Job() && Job()->kind == kind;
    }
    bool Started(JobKind kind) const
    {
        return std::any_of(last.jobs.begin(), last.jobs.end(), [kind](auto const& job) { return job->kind == kind; });
    }
};

// A failure, its release and a probe that answers: the continue at once.
void Retried(Subject& torrent, Problem const& cause = disk)
{
    torrent.Fail(cause);
    torrent.Release();
    torrent.Probe();
}

// The failure returned before the torrent got further and stopped it.
void Stopped(Subject& torrent, Problem const& cause = disk)
{
    Retried(torrent, cause);
    torrent.Fail(cause);
    torrent.Release();
    torrent.Probe();
}

// The failure returned with files that lost their data, after the reload
// that should have dropped them failed.
void StoppedLost(Subject& torrent)
{
    torrent.Fail();
    torrent.Release();
    torrent.Probe(lostFiles);
    torrent.Reload(false);
}

// The engine's own move to the final folder failed and waits at Stopped.
void MoveStopped(Subject& torrent)
{
    torrent.Send(Control::MoveStarted{true});
    torrent.MoveFails();
}

struct Case
{
    char const* name;
    std::function<void()> run;
};

std::vector<Case> const cases{
    {"a failure continues once at once", []
    {
        Subject torrent;
        torrent.Fail();
        Expect(torrent.Runs(JobKind::Release) && torrent.control.Holds(), "a failure releases and holds");
        torrent.Release();
        Expect(torrent.Runs(JobKind::Probe), "the release starts a probe");
        torrent.Probe();
        Expect(torrent.last.clear, "the continue clears the error");
        Expect(torrent.Stage() == FailureStage::Continued && torrent.Level() == StorageRetry::Retried,
            "Continued at Retried");
        Expect(!torrent.control.Holds(), "the torrent runs");
    }},
    {"a failure that returns at once stops the torrent", []
    {
        Subject torrent;
        Stopped(torrent);
        Expect(torrent.Stage() == FailureStage::Stopped, "Stopped");
        Expect(torrent.control.Cause() == disk, "the cause is kept");
        Expect(torrent.control.Holds() && torrent.control.NeedsPerson(), "held, with Retry");
        Expect(!torrent.last.clear && !torrent.Job(), "no continue and no job");
    }},
    {"the minute check continues once, then the person", []
    {
        Subject torrent;
        Stopped(torrent);
        torrent.Due(true);
        Expect(torrent.Runs(JobKind::Check) && !torrent.control.Checking(), "the minute check of the folder");
        torrent.Check(Control::Usable{});
        Expect(torrent.last.clear && torrent.Stage() == FailureStage::Continued &&
            torrent.Level() == StorageRetry::Resumed, "the check continues at Resumed");
        torrent.Fail();
        torrent.Release();
        torrent.Probe();
        Expect(torrent.Stage() == FailureStage::Person && torrent.control.Holds(), "Person, held");
    }},
    {"a failure after other work cleared the stop starts its own ladder", []
    {
        Subject torrent;
        Stopped(torrent, names);
        torrent.Send(Control::Cleared{names});
        Expect(!torrent.Stage() && !torrent.control.Holds(), "the cleared stop ends");
        torrent.Fail(disk);
        Expect(torrent.Stage() == FailureStage::Recovering && torrent.Level() == StorageRetry::Automatic,
            "Recovering at Automatic");
        Expect(torrent.Started(JobKind::Release), "the release starts");
    }},
    {"work that clears a later error leaves the stop of the error that caused it", []
    {
        Subject torrent;
        Stopped(torrent, disk);
        torrent.Fail(names, false);
        Expect(torrent.control.Cause() == names, "the latest error shows");
        torrent.Send(Control::Cleared{names});
        Expect(torrent.Stage() == FailureStage::Stopped && torrent.control.Cause() == disk, "the stop keeps its error");
        Expect(torrent.control.Holds() && !torrent.last.clear, "held, nothing cleared");
    }},
    {"a stop keeps the cause of a rename whose folder did not answer", []
    {
        Subject torrent;
        Stopped(torrent, absentShare);
        Expect(torrent.Stage() == FailureStage::Stopped && torrent.control.Cause() == absentShare,
            "Stopped with its cause");
        Expect(torrent.control.Holds(), "held");
    }},
    {"a location that does not answer keeps the failure at Automatic", []
    {
        Subject torrent;
        torrent.Fail();
        torrent.Release();
        torrent.ProbeAbsent();
        Expect(torrent.Stage() == FailureStage::Absent && torrent.Level() == StorageRetry::Automatic,
            "Absent at Automatic");
        Expect(torrent.control.AwaitsLocation() && torrent.control.Holds(), "absent, held");
    }},
    {"the location answers again and the torrent continues", []
    {
        Subject torrent;
        torrent.Fail();
        torrent.Release();
        torrent.ProbeAbsent();
        torrent.Due();
        Expect(torrent.Started(JobKind::Probe), "the next second probes again");
        torrent.Probe();
        Expect(torrent.last.clear && torrent.Level() == StorageRetry::Retried, "clear at Retried");
    }},
    {"a failed reload keeps the failure, stops and waits for the minute check", []
    {
        Subject torrent;
        torrent.Fail();
        torrent.Release();
        torrent.Probe(lostFiles);
        Expect(torrent.Runs(JobKind::Reload) && torrent.control.Lost() == lostFiles, "lost files reload");
        torrent.Send(Control::Reloaded{torrent.Job(), Control::Failed{names}});
        Expect(torrent.Stage() == FailureStage::Stopped && torrent.control.Cause() == names,
            "the stop shows the reload error");
        torrent.Send(Control::Failed{.cause = disk, .fromStatus = true});
        Expect(torrent.control.Cause() == names, "the old handle's status leaves the reload error visible");
        torrent.Send(Control::Cleared{names});
        Expect(torrent.control.Cause() == disk, "clearing the reload error keeps the original stop");
        torrent.Due();
        Expect(!torrent.Job(), "no reload before the minute check");
        torrent.Due(true);
        Expect(torrent.Runs(JobKind::Check), "the minute check");
    }},
    {"a reload error that waiting cannot fix ends automatic retries", []
    {
        Subject torrent;
        torrent.Fail();
        torrent.Release();
        torrent.Probe(lostFiles);
        Problem const invalid{ProblemKind::DownloadPathInvalid};
        torrent.Send(Control::Reloaded{torrent.Job(), Control::Failed{invalid, false}});
        Expect(torrent.Stage() == FailureStage::Person && torrent.control.Cause() == invalid,
            "the new error needs the person");
        torrent.Due(true);
        Expect(!torrent.Job(), "no minute check after a permanent reload error");
    }},
    {"Retry after a stop with lost files reloads without them", []
    {
        Subject torrent;
        StoppedLost(torrent);
        torrent.Answer();
        Expect(!torrent.Stage() && torrent.control.Lost() == lostFiles && torrent.control.Holds(),
            "no failure, held for the reload");
        torrent.Due();
        Expect(torrent.Started(JobKind::Reload), "the next second reloads without the lost files");
        torrent.Reload(true);
        Expect(torrent.last.clear && !torrent.Stage() && !torrent.control.Holds(), "then clear and free");
    }},
    {"Retry during file work reloads once the file work ends", []
    {
        Subject torrent;
        StoppedLost(torrent);
        torrent.reality.fileWork = true;
        torrent.Answer();
        torrent.Due();
        Expect(!torrent.Job() && torrent.control.Lost() == lostFiles, "the lost files wait for the file work");
        torrent.reality.fileWork = false;
        torrent.Due();
        Expect(torrent.Started(JobKind::Reload), "then the reload");
    }},
    {"work that clears a stop with lost files leaves their reload", []
    {
        Subject torrent;
        torrent.Fail(names, false);
        torrent.Release();
        torrent.Probe(lostFiles);
        Expect(torrent.Stage() == FailureStage::Person, "Person");
        torrent.Send(Control::Cleared{names});
        Expect(!torrent.Stage() && torrent.control.Lost() == lostFiles && torrent.control.Holds(),
            "the stop ends, the lost files stay");
        torrent.Due();
        Expect(torrent.Started(JobKind::Reload), "the reload drops them");
    }},
    {"a removal with lost files starts no job", []
    {
        Subject torrent;
        StoppedLost(torrent);
        torrent.Answer(FailureAnswer::Remove);
        Expect(torrent.last.jobs.empty() && torrent.control.Lost().empty() && !torrent.control.Failing(),
            "nothing to do");
        torrent.Due();
        Expect(!torrent.Job(), "no reload");
    }},
    {"a probe that ends after Retry still records its lost files", []
    {
        Subject torrent;
        torrent.Fail();
        torrent.Release();
        torrent.Answer();
        torrent.Probe(lostFiles);
        Expect(!torrent.Stage() && torrent.control.Lost() == lostFiles && torrent.control.Holds(),
            "no failure, the lost files held");
        torrent.Due();
        Expect(torrent.Started(JobKind::Reload), "the reload drops them");
    }},
    {"a minute check that ends after other work cleared the stop records its lost files", []
    {
        Subject torrent;
        Stopped(torrent, names);
        torrent.Due(true);
        torrent.Send(Control::Cleared{names});
        torrent.Check(Control::Usable{lostFiles});
        Expect(!torrent.Stage() && torrent.control.Lost() == lostFiles, "the lost files stay");
        torrent.Due();
        Expect(torrent.Started(JobKind::Reload), "the reload drops them");
        torrent.Reload(true);
        Expect(torrent.control.Lost().empty() && !torrent.control.Holds(), "then the torrent runs");
    }},
    {"a reload from Due that fails recovers, probes and reloads again", []
    {
        Subject torrent;
        StoppedLost(torrent);
        torrent.Answer();
        torrent.Due();
        torrent.Reload(false);
        Expect(torrent.Stage() == FailureStage::Recovering && !torrent.Job(), "a failure of its own");
        torrent.Due();
        Expect(torrent.Started(JobKind::Probe), "it probes");
        torrent.Probe(lostFiles);
        Expect(torrent.Started(JobKind::Reload) && torrent.control.Lost() == lostFiles, "the ladder reloads");
        torrent.Reload(true);
        Expect(torrent.Stage() == FailureStage::Continued && torrent.control.Lost().empty() && torrent.last.clear,
            "Continued, without lost files");
    }},
    {"a removal during a reload that fails leaves no failure", []
    {
        Subject torrent;
        torrent.Fail();
        torrent.Release();
        torrent.Probe(lostFiles);
        torrent.Answer(FailureAnswer::Remove);
        torrent.Reload(false);
        Expect(!torrent.Stage() && !torrent.Job() && torrent.last.jobs.empty(), "no failure, no job");
    }},
    {"Retry during a release clears once the release ends", []
    {
        Subject torrent;
        torrent.Fail();
        torrent.Answer();
        Expect(!torrent.Stage() && !torrent.last.clear && torrent.control.Busy(), "the release still runs");
        torrent.Release();
        Expect(torrent.last.clear && !torrent.Job() && !torrent.Stage(), "clear, no probe, no failure");
    }},
    {"an answer during a probe leaves no stop", []
    {
        Subject torrent;
        torrent.Fail();
        torrent.Release();
        torrent.Answer();
        torrent.Probe();
        Expect(!torrent.Stage() && !torrent.control.NeedsPerson(), "no failure and no stop");
        Expect(torrent.last.jobs.empty(), "no reload");
    }},
    {"a move's new folder ends the failure, and the late probe changes nothing", []
    {
        Subject torrent;
        torrent.Fail();
        torrent.Release();
        auto probe = torrent.Job();
        torrent.Send(Control::Replaced{});
        Expect(!torrent.Stage() && !torrent.Job(), "the failure ends");
        torrent.Send(Control::Probed{probe, Control::Usable{}});
        Expect(!torrent.last.changed && !torrent.last.clear && torrent.last.jobs.empty(),
            "the late probe changes nothing");
    }},
    {"a move whose own reload settled the lost files leaves no reload for them", []
    {
        Subject torrent;
        StoppedLost(torrent);
        torrent.Send(Control::Replaced{lostFiles});
        Expect(torrent.control.Lost().empty() && !torrent.control.Holds(), "the lost files are settled");
        torrent.Due();
        Expect(torrent.last.jobs.empty(), "no second reload at the new folder");
    }},
    {"a move without its own reload leaves the lost files to the reload", []
    {
        Subject torrent;
        StoppedLost(torrent);
        torrent.Send(Control::Replaced{});
        Expect(torrent.control.Lost() == lostFiles && torrent.control.Holds(), "the lost files still wait");
        torrent.Due();
        Expect(torrent.Started(JobKind::Reload), "the reload drops them at the new folder");
    }},
    {"Verify while a reload runs clears once the reload ends", []
    {
        Subject torrent;
        torrent.Fail();
        torrent.Release();
        torrent.Probe(lostFiles);
        torrent.Answer(FailureAnswer::Verify);
        Expect(torrent.control.Busy() && torrent.control.Holds() && !torrent.last.clear, "busy until the result");
        Expect(torrent.control.Lost() == lostFiles, "checkpoints still leave out the lost files");
        torrent.Reload(true);
        Expect(torrent.last.clear && !torrent.control.Busy() && !torrent.Stage(), "then clear");
    }},
    {"a stalled check reloads from its resume data", []
    {
        Subject torrent;
        torrent.reality.checking = true;
        torrent.Fail(stalled);
        torrent.Release();
        torrent.Probe();
        Expect(torrent.Runs(JobKind::Reload) && torrent.control.Lost().empty(), "reload from the resume data");
        torrent.Reload(true);
        Expect(torrent.Stage() == FailureStage::Continued && torrent.last.clear, "Continued");
    }},
    {"a second error during a release starts no second release", []
    {
        Subject torrent;
        torrent.Fail(disk);
        auto release = torrent.Job();
        torrent.Fail(absentShare);
        Expect(torrent.control.Cause() == absentShare, "the cause is updated");
        Expect(torrent.last.jobs.empty() && torrent.Job() == release, "no second release");
    }},
    {"the final-folder move continues once after the minute check, then the person", []
    {
        Subject torrent;
        MoveStopped(torrent);
        Expect(torrent.MoveStage() == FailureStage::Stopped && torrent.control.NeedsPerson(), "Stopped");
        torrent.Due(true);
        Expect(torrent.control.Checking() && torrent.control.Checking()->kind == JobKind::FinalCheck &&
            !torrent.Job(), "the minute check of the final folder");
        torrent.CheckFinal(Control::Usable{});
        Expect(torrent.last.retryMove && torrent.control.FinalMove()->level == StorageRetry::Resumed,
            "the move runs again at Resumed");
        torrent.Send(Control::MoveStarted{true});
        torrent.MoveFails();
        Expect(torrent.MoveStage() == FailureStage::Person, "Person");
    }},
    {"Start at Person ends the failure", []
    {
        Subject torrent;
        Stopped(torrent);
        torrent.Due(true);
        torrent.Check(Control::Usable{});
        torrent.Fail();
        torrent.Release();
        torrent.Probe();
        torrent.Answer();
        Expect(torrent.last.clear && !torrent.Stage() && !torrent.control.Holds(), "clear, no failure");
    }},
    {"another move replaces the failed final-folder move", []
    {
        Subject torrent;
        MoveStopped(torrent);
        torrent.Send(Control::MoveStarted{false});
        Expect(!torrent.control.FinalMove() && !torrent.control.NeedsPerson(), "no final-folder failure");
        torrent.Send(Control::MoveEnded{Problem{ProblemKind::MoveFailed}, false});
        Expect(!torrent.control.FinalMove(), "the other move's failure is the person's");
        torrent.Due(true);
        Expect(!torrent.Job() && !torrent.control.Checking(), "no minute check");
    }},
    {"the person's move that waits replaces the failed final-folder move", []
    {
        Subject torrent;
        MoveStopped(torrent);
        torrent.Answer(FailureAnswer::Move);
        Expect(!torrent.control.FinalMove() && !torrent.control.NeedsPerson(), "no Retry without an error");
        torrent.Due(true);
        Expect(!torrent.Job() && !torrent.control.Checking(), "no minute check");
    }},
    {"a stopped torrent whose location goes recovers at Automatic", []
    {
        Subject torrent;
        Stopped(torrent);
        torrent.Due(true);
        torrent.Check(Control::Absent{});
        Expect(torrent.Stage() == FailureStage::Absent && torrent.Level() == StorageRetry::Automatic,
            "Absent at Automatic");
        Expect(torrent.control.AwaitsLocation() && !torrent.control.NeedsPerson(), "absent, no Retry");
    }},
    {"the first progress after a reload becomes the failure's", []
    {
        Subject torrent;
        torrent.Fail();
        torrent.Release();
        torrent.Probe(lostFiles);
        torrent.reality.progress.reset();
        torrent.Reload(true);
        torrent.Due();
        Expect(!torrent.control.Storage()->progress, "no progress while the resume data is checked");
        torrent.reality.progress = At(40);
        torrent.Due();
        Expect(torrent.control.Storage()->progress == At(40), "the first progress is recorded");
        torrent.Fail();
        torrent.Release();
        torrent.Probe(lostFiles);
        Expect(torrent.Stage() == FailureStage::Stopped && !torrent.Job(), "no second reload");
    }},
    {"the same error each second changes nothing at Stopped", []
    {
        Subject torrent;
        Stopped(torrent);
        for (int second = 0; second < 5; ++second)
        {
            torrent.Fail();
        }
        Expect(torrent.Stage() == FailureStage::Stopped && !torrent.Job(), "Stopped, no job");
    }},
    {"each stopped failure gets its own minute check", []
    {
        Subject torrent;
        Stopped(torrent);
        MoveStopped(torrent);
        torrent.Due(true);
        Expect(torrent.Runs(JobKind::Check) && torrent.control.Checking() && torrent.last.jobs.size() == 2,
            "both checks");
    }},
    {"an error while a job without a failure runs opens no failure", []
    {
        Subject torrent;
        torrent.Fail();
        torrent.Answer();
        torrent.Fail();
        Expect(!torrent.Stage(), "the release's error opens no failure");
        torrent.Release();
        Expect(torrent.last.clear && !torrent.Stage() && !torrent.Job(), "clear, no failure, no probe");
    }},
    {"a release without a failure moves nothing", []
    {
        // The engine releases a healthy torrent's files without an event, as
        // after a dropped pause alert. Nothing in the ladder moves.
        Subject torrent;
        torrent.Send(Control::Released{std::make_shared<Control::Job>()});
        torrent.Due(true);
        Expect(!torrent.last.changed && !torrent.Stage() && !torrent.Job() && !torrent.control.Holds(),
            "no failure, no job, no hold");
    }},
    {"a seed limit's stop answers nothing", []
    {
        // The engine's own stop sends no Answered, so the failed move keeps
        // its stop and its minute check.
        Subject torrent;
        MoveStopped(torrent);
        torrent.Due(true);
        Expect(torrent.MoveStage() == FailureStage::Stopped && torrent.control.Checking(),
            "the move stays Stopped");
    }},
    {"a dropped handle ends the probe and the minute checks on it", []
    {
        Subject torrent;
        torrent.Fail();
        torrent.Release();
        auto probe = torrent.Job();
        torrent.Send(Control::Dropped{});
        Expect(!torrent.Job() && torrent.Stage() == FailureStage::Recovering, "the probe ends, the failure stays");
        torrent.Due();
        Expect(torrent.Started(JobKind::Probe), "the next second probes again");
        torrent.Send(Control::Probed{probe, Control::Usable{}});
        Expect(!torrent.last.changed, "the old probe's result changes nothing");
        Subject stopped;
        Stopped(stopped);
        MoveStopped(stopped);
        stopped.Due(true);
        stopped.Send(Control::Dropped{});
        Expect(!stopped.Job() && !stopped.control.Checking(), "the minute checks end");
        stopped.Due(true);
        Expect(stopped.Started(JobKind::Check) && stopped.Started(JobKind::FinalCheck), "the next minute checks again");
    }},
    {"a dropped handle leaves the reload that removed it", []
    {
        Subject torrent;
        torrent.Fail();
        torrent.Release();
        torrent.Probe(lostFiles);
        torrent.Send(Control::Dropped{});
        Expect(torrent.Runs(JobKind::Reload), "the reload still runs");
        torrent.Reload(true);
        Expect(torrent.Stage() == FailureStage::Continued, "and ends with its own result");
    }},
    {"Retry during a reload that fails starts a failure of its own", []
    {
        // The torrent stays held, also when the person paused it, and the
        // new failure recovers as any other.
        Subject torrent;
        torrent.Fail();
        torrent.Release();
        torrent.Probe(lostFiles);
        torrent.Answer();
        torrent.Reload(false);
        Expect(torrent.Stage() == FailureStage::Recovering && torrent.control.Cause() == disk &&
            torrent.control.Holds() && !torrent.last.clear, "Recovering, held, with the reload's cause");
        torrent.Due();
        Expect(torrent.Started(JobKind::Probe), "it probes its location");
    }},
    {"lost files stay with the failure until a reload drops them", []
    {
        Subject torrent;
        torrent.Fail();
        torrent.Release();
        torrent.Probe(lostFiles);
        torrent.Reload(false);
        Expect(torrent.control.Lost() == lostFiles, "a failed reload keeps them");
        torrent.Due(true);
        torrent.Check(Control::Usable{lostFiles});
        Expect(torrent.Runs(JobKind::Reload) && torrent.control.Lost() == lostFiles, "the next reload drops them");
        torrent.Reload(true);
        Expect(torrent.control.Lost().empty(), "a reload that succeeds ends them");
    }},
    {"a rename error that waiting cannot fix shows Retry once the folder answers", []
    {
        // The final name already exists, which no wait fixes.
        Problem const exists{ProblemKind::TorrentError, "Cannot create a file when that file already exists."};
        Subject torrent;
        torrent.Fail(exists, false);
        torrent.Release();
        torrent.Probe();
        Expect(torrent.Stage() == FailureStage::Person && torrent.control.Cause() == exists,
            "Person, with the rename's error");
        torrent.Due(true);
        Expect(!torrent.Job(), "no rename runs again by itself");
    }},
    {"a final folder that does not answer keeps the move stopped", []
    {
        Subject torrent;
        MoveStopped(torrent);
        torrent.Due(true);
        torrent.CheckFinal(Control::Absent{});
        Expect(!torrent.last.retryMove && torrent.MoveStage() == FailureStage::Stopped, "no move, Stopped");
        torrent.Due(true);
        Expect(torrent.Started(JobKind::FinalCheck), "the next minute checks again");
    }},
    {"the folder's check ends apart from the final folder's", []
    {
        Subject torrent;
        Stopped(torrent);
        MoveStopped(torrent);
        torrent.Due(true);
        auto final = torrent.control.Checking();
        torrent.Check(Control::Absent{});
        Expect(torrent.Stage() == FailureStage::Absent && !torrent.Job() && torrent.control.Checking() == final,
            "the folder's finding applies while the final folder's check runs");
        torrent.Due();
        Expect(torrent.Started(JobKind::Probe), "the next second probes");
        torrent.Send(Control::Checked{final, Control::Usable{}});
        Expect(torrent.last.retryMove && !torrent.control.Checking(), "the final folder's check still counts");
    }},
    {"a look without a failure reloads at the next Due", []
    {
        Subject torrent;
        torrent.Look();
        Expect(!torrent.Stage() && torrent.control.Lost() == lostFiles && torrent.control.Holds() &&
            torrent.control.Failing() && torrent.last.jobs.empty(), "no failure, held for the reload");
        torrent.Due();
        Expect(torrent.Started(JobKind::Reload), "the next second reloads");
        torrent.Reload(true);
        Expect(torrent.last.clear && torrent.control.Lost().empty() && !torrent.control.Holds() && !torrent.Stage(),
            "then the torrent runs");
    }},
    {"files of the question that are back reload to give their pieces back", []
    {
        Subject torrent;
        torrent.Look({}, true);
        Expect(torrent.control.AwaitsReload() && torrent.control.Holds() && torrent.control.Lost().empty(),
            "held for the reload");
        torrent.Due();
        Expect(torrent.Started(JobKind::Reload), "the next second reloads");
        torrent.Reload(true);
        Expect(!torrent.control.AwaitsReload() && !torrent.control.Holds(), "then the torrent runs");
        Subject moved;
        moved.Look({}, true);
        moved.Send(Control::Replaced{});
        Expect(!moved.control.AwaitsReload() && !moved.control.Holds(), "a new folder ends the wish");
    }},
    {"a look during a recovering failure leaves its files to the failure's continue", []
    {
        Subject torrent;
        torrent.Fail();
        torrent.Release();
        torrent.Look();
        Expect(torrent.Stage() == FailureStage::Recovering && torrent.Runs(JobKind::Probe) &&
            torrent.control.Lost() == lostFiles && torrent.last.jobs.empty(), "the probe runs, the files are kept");
        torrent.Probe();
        Expect(torrent.Runs(JobKind::Reload), "the continue reloads without them");
        torrent.Reload(true);
        Expect(torrent.Stage() == FailureStage::Continued && torrent.control.Lost().empty() && torrent.last.clear,
            "Continued, without lost files");
        Subject absent;
        absent.Fail();
        absent.Release();
        absent.ProbeAbsent();
        absent.Look();
        absent.Due();
        Expect(absent.Stage() == FailureStage::Absent && absent.Started(JobKind::Probe) &&
            absent.control.Lost() == lostFiles, "an absent location probes again first");
        Subject stopped;
        Stopped(stopped);
        stopped.Look();
        stopped.Due();
        Expect(stopped.Stage() == FailureStage::Stopped && !stopped.Job() && stopped.control.Lost() == lostFiles,
            "a stop waits for its minute check");
    }},
    {"a look while a failure waits for the person leaves the reload to the answer", []
    {
        Subject torrent;
        torrent.Fail(names, false);
        torrent.Release();
        torrent.Probe();
        torrent.Look();
        torrent.Due();
        Expect(torrent.Stage() == FailureStage::Person && !torrent.Job() && torrent.control.Lost() == lostFiles,
            "no reload before the answer");
        torrent.Answer();
        torrent.Due();
        Expect(torrent.Started(JobKind::Reload), "the answer's reload");
    }},
    {"a look in Continued reloads at the next Due and leaves the ladder", []
    {
        Subject torrent;
        Retried(torrent);
        torrent.Look();
        Expect(torrent.control.Holds(), "the lost files hold the torrent");
        torrent.Due();
        Expect(torrent.Started(JobKind::Reload), "Due reloads in Continued");
        torrent.Reload(true);
        Expect(torrent.Stage() == FailureStage::Continued && torrent.Level() == StorageRetry::Retried &&
            !torrent.control.Storage()->progress && torrent.last.clear && torrent.control.Lost().empty(),
            "the ladder stays, the progress resets");
        Subject failed;
        Retried(failed);
        failed.Look();
        failed.Due();
        failed.Reload(false);
        Expect(failed.Stage() == FailureStage::Recovering && failed.Level() == StorageRetry::Retried &&
            failed.control.Cause() == disk && !failed.last.clear, "a failed reload is the failure returning");
        failed.Due();
        Expect(failed.Started(JobKind::Probe), "which probes its location");
    }},
    {"a final folder whose share hangs leaves the folder's minute check", []
    {
        Subject torrent;
        Stopped(torrent);
        MoveStopped(torrent);
        torrent.Due(true);
        auto hangs = torrent.control.Checking();
        torrent.Check(Control::Unusable{});
        Expect(torrent.Stage() == FailureStage::Stopped && !torrent.Job() && torrent.control.Checking() == hangs,
            "the folder's check ends, the final folder's still runs");
        torrent.Due(true);
        Expect(torrent.Started(JobKind::Check) && !torrent.Started(JobKind::FinalCheck) &&
            torrent.control.Checking() == hangs, "the next minute checks the folder again");
        torrent.Check(Control::Usable{});
        Expect(torrent.last.clear && torrent.Stage() == FailureStage::Continued, "the folder continues");
        Expect(torrent.MoveStage() == FailureStage::Stopped, "the move stays Stopped");
    }},
};

// The invariant run: every sequence of up to five events from a fixed set.
struct State
{
    Control control;
    Control::Reality reality{.progress = At(100)};
    // The jobs before the current ones, whose results are late.
    std::shared_ptr<Control::Job const> previous;
    std::shared_ptr<Control::Job const> previousCheck;
    // Continues since the failure began or its level was reset.
    int continues = 0;
};

using Variant = std::function<std::optional<Control::Event>(State&)>;

Control::Event Probed(std::shared_ptr<Control::Job const> job, std::vector<lt::file_index_t> lost = {})
{
    return Control::Probed{std::move(job), Control::Usable{std::move(lost)}};
}

Control::Event Checked(std::shared_ptr<Control::Job const> job, Control::Finding finding)
{
    return Control::Checked{std::move(job), std::move(finding)};
}

std::vector<Variant> const variants{
    [](State&) { return Control::Event{Control::Failed{disk, true}}; },
    [](State&) { return Control::Event{Control::Failed{names, false}}; },
    [](State& state) { return Control::Event{Control::Released{state.control.Running()}}; },
    [](State& state) { return Probed(state.control.Running()); },
    [](State& state) { return Probed(state.control.Running(), lostFiles); },
    [](State& state) { return Control::Event{Control::Probed{state.control.Running(), Control::Absent{}}}; },
    [](State& state) { return Control::Event{Control::Probed{state.control.Running()}}; },
    [](State& state) { return Checked(state.control.Running(), Control::Usable{}); },
    [](State& state) { return Checked(state.control.Running(), Control::Usable{lostFiles}); },
    [](State& state) { return Checked(state.control.Running(), Control::Absent{}); },
    [](State& state) { return Checked(state.control.Checking(), Control::Usable{}); },
    [](State& state) { return Checked(state.control.Checking(), Control::Absent{}); },
    [](State& state) { return Control::Event{Control::Reloaded{state.control.Running()}}; },
    [](State& state) { return Control::Event{Control::Reloaded{state.control.Running(), Control::Failed{disk}}}; },
    [](State&) { return Control::Event{Control::Answered{FailureAnswer::Retry}}; },
    [](State&) { return Control::Event{Control::Answered{FailureAnswer::Move}}; },
    [](State&) { return Control::Event{Control::Answered{FailureAnswer::Remove}}; },
    [](State&) { return Control::Event{Control::Cleared{disk}}; },
    [](State&) { return Control::Event{Control::Cleared{names}}; },
    [](State&) { return Control::Event{Control::Replaced{}}; },
    [](State&) { return Control::Event{Control::Dropped{}}; },
    [](State&) { return Control::Event{Control::Due{false}}; },
    [](State&) { return Control::Event{Control::Due{true}}; },
    [](State&) { return Control::Event{Control::Looked{lostFiles, true}}; },
    [](State&) { return Control::Event{Control::MoveEnded{Problem{ProblemKind::MoveFailed}, true}}; },
    [](State&) { return Control::Event{Control::MoveStarted{false}}; },
    // Late results of the job before the current one.
    [](State& state) { return Control::Event{Control::Released{state.previous}}; },
    [](State& state) { return Probed(state.previous); },
    [](State& state) { return Checked(state.previous, Control::Usable{}); },
    [](State& state) { return Checked(state.previousCheck, Control::Usable{}); },
    [](State& state) { return Control::Event{Control::Reloaded{state.previous}}; },
    // Changes of what the engine knows, which are no events.
    [](State& state) -> std::optional<Control::Event>
    {
        state.reality.progress->done += 10;
        return std::nullopt;
    },
    [](State& state) -> std::optional<Control::Event>
    {
        state.reality.fileWork = !state.reality.fileWork;
        return std::nullopt;
    },
    [](State& state) -> std::optional<Control::Event>
    {
        state.reality.checking = !state.reality.checking;
        return std::nullopt;
    },
};

std::shared_ptr<Control::Job const> JobOf(Control::Event const& event)
{
    if (auto released = std::get_if<Control::Released>(&event))
    {
        return released->job;
    }
    if (auto probed = std::get_if<Control::Probed>(&event))
    {
        return probed->job;
    }
    if (auto checked = std::get_if<Control::Checked>(&event))
    {
        return checked->job;
    }
    if (auto reloaded = std::get_if<Control::Reloaded>(&event))
    {
        return reloaded->job;
    }
    return nullptr;
}

std::uint64_t decisions = 0;

void Verify(State const& before, State& after, Control::Event const& event, Control::Effects const& effects)
{
    auto const& was = before.control.Storage();
    auto const& is = after.control.Storage();
    // A stop has its cause.
    if (is && is->ladder.Waits())
    {
        Expect(after.control.Cause().has_value(), "a stop has its cause");
    }
    // A result whose job is gone changes nothing.
    bool result = std::holds_alternative<Control::Released>(event) || std::holds_alternative<Control::Probed>(event) ||
        std::holds_alternative<Control::Checked>(event) || std::holds_alternative<Control::Reloaded>(event);
    if (result && !before.control.Owns(JobOf(event)))
    {
        Expect(after.control == before.control && effects.jobs.empty() && !effects.clear && !effects.retryMove,
            "a late result changes nothing");
    }
    // Each failure has at most one job, the storage failure's in its slot
    // and the final-folder check in the other.
    auto running = after.control.Running();
    auto checking = after.control.Checking();
    Expect(!running || running->kind != JobKind::FinalCheck, "the storage failure runs no final-folder check");
    Expect(!checking || checking->kind == JobKind::FinalCheck, "the final-folder slot holds only its check");
    for (auto const& job : effects.jobs)
    {
        Expect(job == running || job == checking, "a started job is its failure's job");
    }
    // Only the end of a failure, or a location that does not answer, lowers
    // the level.
    bool restarted = !was || (std::holds_alternative<Control::Failed>(event) &&
        was->ladder.stage == FailureStage::Continued && was->progress && before.reality.progress &&
        before.reality.progress->Beyond(*was->progress));
    if (was && is && is->ladder.level < was->ladder.level)
    {
        Expect(restarted || is->ladder.stage == FailureStage::Absent,
            "the level lowers only when the failure ends or the location is absent");
    }
    // At most two continues per failure; a failed reload counts as one whose
    // failure returned.
    if (!is || restarted ||
        (is->ladder.level == StorageRetry::Automatic && was && was->ladder.level != StorageRetry::Automatic))
    {
        after.continues = 0;
    }
    // A reload that Due starts in Continued is for lost files, not a retry.
    bool reloads = std::any_of(effects.jobs.begin(), effects.jobs.end(),
        [](auto const& job) { return job->kind == JobKind::Reload; }) &&
        !(was && was->ladder.stage == FailureStage::Continued);
    bool continues = effects.clear && is && is->ladder.stage == FailureStage::Continued && was &&
        was->ladder.stage != FailureStage::Continued && !std::holds_alternative<Control::Reloaded>(event);
    if (is && (reloads || continues))
    {
        ++after.continues;
    }
    Expect(after.continues <= 2, "at most two continues per failure");
    // An owned result records the files it found without their data, and
    // only a reload that succeeds, a move's own reload for the files it
    // settled, or the removal forgets them.
    auto const& lost = after.control.Lost();
    // Only a job of the result's own kind takes it.
    auto found = [&event]() -> std::vector<lt::file_index_t>
    {
        if (auto probed = std::get_if<Control::Probed>(&event);
            probed && probed->finding && probed->job->kind == JobKind::Probe)
        {
            if (auto usable = std::get_if<Control::Usable>(&*probed->finding))
                return usable->lost;
        }
        if (auto checked = std::get_if<Control::Checked>(&event);
            checked && checked->finding && checked->job->kind == JobKind::Check)
        {
            if (auto usable = std::get_if<Control::Usable>(&*checked->finding))
                return usable->lost;
        }
        return {};
    };
    if (result && before.control.Owns(JobOf(event)))
    {
        for (auto file : found())
        {
            Expect(std::find(lost.begin(), lost.end(), file) != lost.end(), "an owned result records its lost files");
        }
    }
    if (auto looked = std::get_if<Control::Looked>(&event))
    {
        for (auto file : looked->lost)
        {
            Expect(std::find(lost.begin(), lost.end(), file) != lost.end(), "a look records its lost files");
        }
        Expect(!looked->back || after.control.AwaitsReload(), "files that are back want a reload");
    }
    auto reloaded = std::get_if<Control::Reloaded>(&event);
    auto answered = std::get_if<Control::Answered>(&event);
    auto replaced = std::get_if<Control::Replaced>(&event);
    bool forgets = (reloaded && !reloaded->failure && before.control.Owns(reloaded->job)) ||
        (answered && answered->answer == FailureAnswer::Remove);
    for (auto file : before.control.Lost())
    {
        bool settled = replaced && std::find(replaced->lost.begin(), replaced->lost.end(), file) != replaced->lost.end();
        Expect(forgets || settled || std::find(lost.begin(), lost.end(), file) != lost.end(),
            "lost files are never forgotten");
    }
    // A failure that waits for the engine has its job, or Due starts one once
    // the torrent's files are free, whatever the other failure's job does.
    // So does a wanted reload that no failure holds, also in Continued.
    bool storageWaits = (is && (is->ladder.stage == FailureStage::Recovering ||
        is->ladder.stage == FailureStage::Absent || is->ladder.stage == FailureStage::Stopped)) ||
        ((!is || is->ladder.stage == FailureStage::Continued) && after.control.AwaitsReload());
    bool moveWaits = after.control.FinalMove() && after.control.FinalMove()->stage == FailureStage::Stopped;
    if ((storageWaits && !running) || (moveWaits && !checking))
    {
        auto due = after.control;
        auto reality = after.reality;
        reality.fileWork = false;
        due.Decide(Control::Due{true}, reality);
        Expect((!storageWaits || due.Running()) && (!moveWaits || due.Checking()),
            "a failure that waits for the engine gets a job");
    }
}

void Explore(State const& state, int depth)
{
    if (depth == 0)
    {
        return;
    }
    for (auto const& variant : variants)
    {
        auto next = state;
        auto event = variant(next);
        if (event)
        {
            auto effects = next.control.Decide(*event, next.reality);
            ++decisions;
            if (next.control.Running() != state.control.Running() && state.control.Running())
            {
                next.previous = state.control.Running();
            }
            if (next.control.Checking() != state.control.Checking() && state.control.Checking())
            {
                next.previousCheck = state.control.Checking();
            }
            Verify(state, next, *event, effects);
            if (failures > 20)
            {
                return;
            }
        }
        Explore(next, depth - 1);
    }
}
}

int main()
{
    for (auto const& entry : cases)
    {
        current = entry.name;
        entry.run();
    }
    current = "invariant run";
    // Effects has no member that resumes a torrent, so a stop is never
    // undone by a control event.
    Explore({}, 5);
    std::printf("%zu cases, %llu decisions, %d failures\n", cases.size(),
        static_cast<unsigned long long>(decisions), failures);
    return failures == 0 ? 0 : 1;
}
