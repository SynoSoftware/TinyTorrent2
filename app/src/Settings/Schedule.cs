using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Syno.TinyTorrent.Shared;

namespace Syno.TinyTorrent.Settings;

public sealed class Schedule : INotifyPropertyChanged
{
    private readonly Editor _owner;
    private Task? _saving;
    private Task? _changing;
    private (int Index, PeriodDraft Draft)? _open;
    private RefusalReason? _refusal;

    public ReadOnlyCollection<SchedulePeriod> Periods { get; private set; } = new([]);
    public PeriodDraft? Draft => _open?.Draft;
    public SchedulePeriod? OpenPeriod =>
        _open is { } open && open.Index < Periods.Count ? Periods[open.Index] : null;

    // The open period holds input the schedule does not hold yet: a change
    // being saved, or one that failed.
    public bool HasDraft =>
        Draft is { } draft && OpenPeriod is { } open && draft.Period?.Matches(open) != true;
    public bool IsPending => _saving is not null || _changing is not null;
    public bool CanEdit => _owner.CanEdit;

    // A fixed choice fills the week; null lets the saved periods decide it.
    internal ScheduleMode? FixedMode =>
        _owner.FixedLimits switch
        {
            null => null,
            LimitProfile.Alternative => ScheduleMode.Alternative,
            _ => ScheduleMode.Normal,
        };

    internal string FormatFixedLimits(ScheduleMode mode) =>
        _owner.FixedLimits == LimitProfile.None
            ? _owner.LimitsTitle(LimitProfile.None)
            : FormatMode(mode);

    public bool FollowsSchedule => FixedMode is null;
    public string TimelineHint =>
        Text.Get("settings", FixedMode is null ? "timeline_hint" : "fixed_schedule_hint");
    public bool CanSchedule => CanEdit && FollowsSchedule;
    public bool IsOpen => _open is not null;
    public bool HasError =>
        _refusal is RefusalReason.InvalidPeriod or RefusalReason.DuplicatePeriod;
    public string DaysMessage =>
        _refusal == RefusalReason.InvalidPeriod
            ? Text.Get("settings", "invalid_period")
            : string.Empty;
    public string PeriodMessage =>
        _refusal == RefusalReason.DuplicatePeriod
            ? Text.Get("settings", "duplicate_period")
            : string.Empty;
    public Strings Text => _owner.Text;
    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? TextChanged;

    internal Schedule(Editor owner) => _owner = owner;

    // Returns whether the saved periods or the shown refusal changed, which
    // the caller then refreshes.
    internal bool Apply(JsonElement schedule)
    {
        var values = schedule
            .EnumerateArray()
            .Select(value => new SchedulePeriod(this, value))
            .ToArray();
        var changed = !(
            Periods.Count == values.Length
            && Periods.Zip(values).All(pair => pair.First.Matches(pair.Second))
        );
        // Adding or removing a period invalidates the open period's position.
        if (Periods.Count != values.Length)
        {
            _open = null;
            _refusal = null;
        }
        if (changed)
            Periods = Array.AsReadOnly(values);
        if (_refusal == RefusalReason.SaveFailed && !HasDraft)
        {
            _refusal = null;
            changed = true;
        }
        return changed;
    }

    internal Task Open(SchedulePeriod period)
    {
        var index = Periods.IndexOf(period);
        if (index < 0 || (period == OpenPeriod && !IsPending))
            return Task.CompletedTask;
        var count = Periods.Count;
        return ChangePeriod(() =>
        {
            if (count == Periods.Count && _open?.Index != index)
                Edit(index);
            return Task.CompletedTask;
        });
    }

    private void Edit(int index)
    {
        _open = (index, new PeriodDraft(this, Periods[index]));
        _refusal = null;
        Refresh();
    }

    public Task Close() =>
        ChangePeriod(() =>
        {
            ClearDraft();
            return Task.CompletedTask;
        });

    internal Task Close(SchedulePeriod period)
    {
        if (!IsPending && period != OpenPeriod)
            return Task.CompletedTask;
        var index = Periods.IndexOf(period);
        if (index < 0)
            return Task.CompletedTask;
        var count = Periods.Count;
        return ChangePeriod(() =>
        {
            if (count == Periods.Count && _open?.Index == index)
                ClearDraft();
            return Task.CompletedTask;
        });
    }

    private void ClearDraft()
    {
        if (_open is null)
            return;
        _open = null;
        _refusal = null;
        Refresh();
    }

    internal SchedulePeriod NewPeriod(IReadOnlyList<int> days, PeriodSpan span) =>
        new(this, days, span, ScheduleMode.Alternative);

    internal Task Add() => Create(NewPeriod((int[])[0, 1, 2, 3, 4], new PeriodSpan(9 * 60, 8 * 60)));

    internal Task CreatePeriod(IReadOnlyList<int> days, PeriodSpan span) =>
        Create(NewPeriod(days, span));

    // A new period saves at once and opens. When the schedule already holds
    // the same period, that one opens instead.
    private Task Create(SchedulePeriod period)
    {
        if (!CanEdit)
            return Task.CompletedTask;
        return ChangePeriod(async () =>
        {
            if (!_owner.CanSave)
                return;
            ClearDraft();
            var created = Periods.FirstOrDefault(value => value.Matches(period));
            if (created is null)
            {
                if (!await SubmitPeriod(period, null))
                    return;
                created = Periods[^1];
            }
            Edit(Periods.IndexOf(created));
        });
    }

    internal Task Reschedule(SchedulePeriod period, PeriodSpan span)
    {
        var index = Periods.IndexOf(period);
        if (!CanSchedule || index < 0)
            return Task.CompletedTask;
        var count = Periods.Count;
        return ChangePeriod(() =>
        {
            if (count == Periods.Count)
            {
                if (_open?.Index != index)
                    Edit(index);
                Draft?.SetSpan(span);
            }
            return Task.CompletedTask;
        });
    }

    // Each change to the open period applies at once. A change made during a
    // save applies when that save ends.
    internal async Task ApplyDraft()
    {
        while (_saving is null && Draft is { } draft && OpenPeriod is { } open)
        {
            _refusal = null;
            if (draft.Period is not { } period)
            {
                _refusal = RefusalReason.InvalidPeriod;
                Refresh();
                return;
            }
            if (period.Matches(open))
            {
                Refresh();
                return;
            }
            if (!await SubmitPeriod(period, Periods.IndexOf(open)))
            {
                if (ReferenceEquals(Draft, draft) && draft.Period?.Matches(period) != true)
                {
                    _refusal = null;
                    if (_owner.CanSave)
                        continue;
                }
                return;
            }
        }
    }

    // Leaving Settings drops a refused duplicate (see the UI contract).
    // The person can come back and edit during the waits, so the duplicate is
    // cleared only while the same draft still holds the values that were refused.
    internal async Task Depart()
    {
        var draft = Draft;
        var period = draft?.Period;
        if (draft is not null && period is null)
            ClearDraft();
        while (_changing is { } changing)
            await changing;
        await Settle();
        if (
            period is not null
            && ReferenceEquals(Draft, draft)
            && draft?.Period is { } current
            && current.Matches(period)
            && _refusal == RefusalReason.DuplicatePeriod
        )
            ClearDraft();
    }

    private async Task Settle()
    {
        // Closing or switching periods must drain valid input typed during a
        // save before the editor that holds it is replaced.
        while (true)
        {
            if (_saving is { } saving)
                await saving;
            else if (HasDraft && _refusal is null && _owner.CanSave)
                await ApplyDraft();
            else
                return;
        }
    }

    // Changes run one at a time in the order asked for, so a click made
    // during another change still acts. Period positions survive an edit, but
    // not another Add or Delete.
    private async Task ChangePeriod(Func<Task> change)
    {
        while (_changing is { } running)
            await running;
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _changing = changed.Task;
        RefreshPending();
        try
        {
            await Settle();
            await change();
        }
        finally
        {
            _changing = null;
            changed.SetResult();
            RefreshPending();
        }
    }

    private async Task<bool> SubmitPeriod(SchedulePeriod period, int? index)
    {
        if (Periods.Where((_, candidate) => candidate != index).Any(value => value.Matches(period)))
        {
            _refusal = RefusalReason.DuplicatePeriod;
            Refresh();
            return false;
        }
        var periods = Periods.ToList();
        if (index is { } position)
            periods[position] = period;
        else
            periods.Add(period);
        return await SubmitSchedule(periods);
    }

    // A save in progress replaces every period, so the period to delete is
    // found again by its position.
    internal Task Delete(SchedulePeriod period)
    {
        if (!CanEdit)
            return Task.CompletedTask;
        var index = Periods.IndexOf(period);
        if (index < 0)
            return Task.CompletedTask;
        var count = Periods.Count;
        return ChangePeriod(async () =>
        {
            if (!_owner.CanSave || count != Periods.Count)
                return;
            ClearDraft();
            await SubmitSchedule(Periods.Where((_, position) => position != index).ToArray());
        });
    }

    private async Task<bool> SubmitSchedule(IEnumerable<SchedulePeriod> periods)
    {
        var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _saving = saved.Task;
        _refusal = null;
        RefreshPending();
        try
        {
            var schedule = periods
                .Select(period => new
                {
                    days = period.Days,
                    start = period.Start,
                    end = period.End,
                    mode = period.Mode.ToString().ToLowerInvariant(),
                })
                .ToArray();
            await _owner.Save(new { schedule });
            if (Apply(JsonSerializer.SerializeToElement(schedule)))
                _owner.RefreshSaved();
            return true;
        }
        catch (Exception error)
        {
            _refusal = HasDraft ? RefusalReason.SaveFailed : null;
            _owner.Report(error);
            return false;
        }
        finally
        {
            _saving = null;
            saved.SetResult();
            RefreshPending();
        }
    }

    internal void RefreshText()
    {
        Draft?.Refresh();
        TextChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void Refresh() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

    // The editor's pending state includes the schedule's.
    private void RefreshPending()
    {
        Refresh();
        _owner.Changed(nameof(Editor.IsPending));
    }

    internal IEnumerable<ScheduleRange> Ranges(
        int day,
        SchedulePeriod? original = null,
        SchedulePeriod? preview = null
    )
    {
        var periods = Periods.Select(period => period == original ? preview ?? period : period);
        if (original is null && preview is not null)
            periods = periods.Append(preview);
        var spans = periods
            .SelectMany(period =>
                period
                    .Occurrences(day)
                    .Select(span => new ScheduleRange(
                        Math.Max(0, span.Start),
                        Math.Min(1440, span.End),
                        period.Mode,
                        period
                    ))
            )
            .ToArray();
        var boundaries = new SortedSet<int> { 0, 1440 };
        foreach (var span in spans)
        {
            boundaries.Add(span.Start);
            boundaries.Add(span.End);
        }
        var points = boundaries.ToArray();
        ScheduleRange? previous = null;
        for (var index = 0; index < points.Length - 1; index++)
        {
            var minute = points[index];
            var active = spans.Where(span => minute >= span.Start && minute < span.End);
            var period = (
                active.FirstOrDefault(span => span.Mode == ScheduleMode.Paused)
                ?? active.FirstOrDefault()
            )?.Period;
            var mode = period?.Mode ?? ScheduleMode.Normal;
            if (previous is not null && previous.Period == period)
                previous = previous with { End = points[index + 1] };
            else
            {
                if (previous is not null)
                    yield return previous;
                previous = new ScheduleRange(points[index], points[index + 1], mode, period);
            }
        }
        if (previous is not null)
            yield return previous;
    }

    /// <summary>
    /// The range that covers the minute of the day. Every minute from 0 up to,
    /// but not including, 1440 has one, because the ranges cover the whole day.
    /// </summary>
    internal ScheduleRange RangeAt(int day, double minute) =>
        Ranges(day).First(range => minute >= range.Start && minute < range.End);

    // When the scheduled mode next changes after the given local time: the
    // time alone when that is today, or null when the mode never changes.
    internal string? NextChange(DateTime now)
    {
        var today = Weekday(now);
        var minute = now.Hour * 60 + now.Minute;
        ScheduleMode? mode = null;
        for (var offset = 0; offset <= 7; offset++)
        {
            var day = (today + offset) % 7;
            foreach (var range in Ranges(day))
            {
                if (offset == 0 && range.End <= minute)
                    continue;
                if (mode is null)
                {
                    mode = range.Mode;
                    continue;
                }
                if (offset == 7 && range.Start > minute)
                    return null;
                if (range.Mode == mode)
                    continue;
                return offset == 0 ? Time(range.Start) : DayTime(day, range.Start);
            }
        }
        return null;
    }

    internal string Day(int index) =>
        Text.Get(
            "settings",
            new[] { "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday" }[
                index
            ]
        );

    internal string ShortDay(int index) =>
        Text.Get(
            "settings",
            new[]
            {
                "monday_short",
                "tuesday_short",
                "wednesday_short",
                "thursday_short",
                "friday_short",
                "saturday_short",
                "sunday_short",
            }[index]
        );

    internal string DayTime(int day, int minute) =>
        Text.Format("transfer_limits", "day_time", ShortDay(day), Time(minute));

    // Time outside the periods has the standard limits.
    internal string FormatMode(ScheduleMode mode) =>
        mode switch
        {
            ScheduleMode.Normal => _owner.LimitsTitle(LimitProfile.Speed),
            ScheduleMode.Alternative => _owner.LimitsTitle(LimitProfile.Alternative),
            _ => Text.Get("settings", "paused"),
        };

    internal string Behavior(ScheduleMode mode) =>
        mode == ScheduleMode.Alternative ? FormatMode(mode) + " · " + _owner.AlternativeSummary
        : mode == ScheduleMode.Paused ? Text.Get("settings", "pause_transfers")
        : FormatMode(mode);

    internal string DescribeDays(IReadOnlyList<int> days)
    {
        if (days.Count == 7)
            return Text.Get("settings", "every_day");
        var groups = new List<string>();
        for (var index = 0; index < days.Count; index++)
        {
            var start = days[index];
            while (index + 1 < days.Count && days[index + 1] == days[index] + 1)
                index++;
            groups.Add(
                start == days[index]
                    ? ShortDay(start)
                    : Text.Format("settings", "day_range", ShortDay(start), ShortDay(days[index]))
            );
        }
        return string.Join(", ", groups);
    }

    // The schedule numbers days from Monday, as the engine does.
    internal static int Weekday(DateTime time) => ((int)time.DayOfWeek + 6) % 7;

    internal static string Time(int minutes) =>
        DateTime.Today.AddMinutes(minutes).ToString("HH:mm", CultureInfo.CurrentCulture);
}

public sealed class SchedulePeriod
{
    private readonly Schedule _owner;
    public IReadOnlyList<int> Days { get; } = [];
    public int Start { get; }
    public int End { get; }
    public ScheduleMode Mode { get; }
    internal PeriodSpan Span => new(Start, End > Start ? End - Start : 1440 - Start + End);
    public string TimeRange =>
        Start == 0 && End == 0
            ? _owner.Text.Get("settings", "time_all_day")
            : _owner.Text.Format(
                "settings",
                End <= Start ? "time_overnight" : "time_range",
                Schedule.Time(Start),
                Schedule.Time(End)
            );
    public string Length => _owner.Text.Duration(Span.Duration * 60.0);
    public string TimeLabel => _owner.Text.Format("settings", "time_summary", TimeRange, Length);
    public string When => _owner.DescribeDays(Days) + " · " + TimeLabel;
    public string Behavior => _owner.Behavior(Mode);
    public string Description =>
        _owner.Text.Format(
            "settings",
            "period",
            _owner.DescribeDays(Days),
            TimeRange,
            _owner.FormatMode(Mode)
        );
    public string DeleteName => _owner.Text.Format("settings", "delete_period", Description);

    private SchedulePeriod(Schedule owner) => _owner = owner;

    internal SchedulePeriod(Schedule owner, JsonElement value)
        : this(owner)
    {
        Days = value
            .GetProperty("days")
            .EnumerateArray()
            .Select(day => day.GetInt32())
            .Order()
            .ToArray();
        Start = value.GetProperty("start").GetInt32();
        End = value.GetProperty("end").GetInt32();
        Mode = value.GetProperty("mode").GetString() switch
        {
            "paused" => ScheduleMode.Paused,
            "alternative" => ScheduleMode.Alternative,
            _ => throw new InvalidDataException("Invalid schedule mode."),
        };
    }

    internal SchedulePeriod(Schedule owner, PeriodDraft draft)
        : this(owner)
    {
        Days = draft.Days.Where(day => day.IsChecked).Select(day => day.Index).ToArray();
        Start = (int)draft.Start.GetValueOrDefault().TotalMinutes;
        End = (int)draft.End.GetValueOrDefault().TotalMinutes;
        Mode = draft.Mode;
    }

    internal SchedulePeriod(
        Schedule owner,
        IReadOnlyList<int> days,
        PeriodSpan span,
        ScheduleMode mode
    )
        : this(owner)
    {
        Days = days;
        Start = span.Start;
        End = span.End;
        Mode = mode;
    }

    internal SchedulePeriod WithSpan(PeriodSpan span) => new(_owner, Days, span, Mode);

    internal IEnumerable<ScheduleRange> Occurrences(int day)
    {
        if (Days.Contains(day))
            yield return new(Start, Start + Span.Duration, Mode, this);
        if (Start + Span.Duration > 1440 && Days.Contains((day + 6) % 7))
            yield return new(Start - 1440, Start + Span.Duration - 1440, Mode, this);
    }

    internal bool Matches(SchedulePeriod period) =>
        Days.SequenceEqual(period.Days)
        && Start == period.Start
        && End == period.End
        && Mode == period.Mode;
}

public sealed class PeriodDraft : INotifyPropertyChanged
{
    private readonly Schedule _owner;
    private TimeSpan? _start;
    private TimeSpan? _end;
    private ScheduleMode _mode;
    public DayChoice[] Days { get; }
    public TimeSpan? Start
    {
        get => _start;
        set
        {
            if (_start == value)
                return;
            _start = value;
            Changed();
        }
    }
    public TimeSpan? End
    {
        get => _end;
        set
        {
            if (_end == value)
                return;
            _end = value;
            Changed();
        }
    }
    internal ScheduleMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value)
                return;
            _mode = value;
            Changed();
        }
    }
    public int ModeIndex
    {
        get => Mode == ScheduleMode.Paused ? 1 : 0;
        set
        {
            if (value >= 0)
                Mode = value == 1 ? ScheduleMode.Paused : ScheduleMode.Alternative;
        }
    }

    // The period these values describe, or null while a day or a time is missing.
    internal SchedulePeriod? Period =>
        Start is not null && End is not null && Days.Any(day => day.IsChecked)
            ? new SchedulePeriod(_owner, this)
            : null;
    public string Duration =>
        Start is not null && End is not null
            ? _owner.Text.Format("settings", "duration", new SchedulePeriod(_owner, this).Length)
            : string.Empty;
    public event PropertyChangedEventHandler? PropertyChanged;

    internal PeriodDraft(Schedule owner, SchedulePeriod period)
    {
        _owner = owner;
        Days = Enumerable
            .Range(0, 7)
            .Select(index => new DayChoice(this, index, period.Days.Contains(index)))
            .ToArray();
        _start = TimeSpan.FromMinutes(period.Start);
        _end = TimeSpan.FromMinutes(period.End);
        _mode = period.Mode;
    }

    internal void SetSpan(PeriodSpan span)
    {
        var start = TimeSpan.FromMinutes(span.Start);
        var end = TimeSpan.FromMinutes(span.End);
        if (_start == start && _end == end)
            return;
        _start = start;
        _end = end;
        Changed();
    }

    internal void Changed()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        _ = _owner.ApplyDraft();
    }

    internal string Day(int index) => _owner.Day(index);

    internal string ShortDay(int index) => _owner.ShortDay(index);

    internal void Refresh()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        foreach (var day in Days)
            day.Refresh();
    }
}

public sealed class DayChoice(PeriodDraft owner, int index, bool isChecked) : INotifyPropertyChanged
{
    private bool _checked = isChecked;
    public int Index { get; } = index;
    public string Label => owner.Day(Index);
    public string Abbreviation => owner.ShortDay(Index);
    public string AutomationId => "PeriodDay" + Index;
    public bool IsChecked
    {
        get => _checked;
        set
        {
            if (_checked == value)
                return;
            _checked = value;
            Refresh();
            owner.Changed();
        }
    }
    public event PropertyChangedEventHandler? PropertyChanged;

    internal void Refresh() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

internal sealed record ScheduleRange(int Start, int End, ScheduleMode Mode, SchedulePeriod? Period);
