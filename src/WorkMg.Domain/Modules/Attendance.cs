using System.Collections.Immutable;
using WorkMg.Core;

namespace WorkMg.Domain.Modules;

// ---------- 勤怠の中身 ----------

/// <summary>1 人 1 日分の勤怠。</summary>
public sealed record WorkDay
{
    public required string EmployeeId { get; init; }
    public required DateOnly Date { get; init; }

    /// <summary>出勤時刻（その日の 0 時からの分）。未打刻なら null。</summary>
    public int? StartMinutes { get; init; }

    /// <summary>退勤時刻（その日の 0 時からの分。翌日にまたがると 1440 を超える）。</summary>
    public int? EndMinutes { get; init; }

    public int BreakMinutes { get; init; }
    public bool IsHoliday { get; init; }

    /// <summary>実労働時間（分）。休憩を差し引いた時間。</summary>
    public int WorkMinutes { get; init; }

    /// <summary>所定労働時間を超えた分。</summary>
    public int OvertimeMinutes { get; init; }

    /// <summary>22 時〜翌 5 時に含まれる労働時間。</summary>
    public int LateNightMinutes { get; init; }

    /// <summary>休日に働いた時間。</summary>
    public int HolidayWorkMinutes { get; init; }

    public bool LateArrival { get; init; }
    public bool EarlyLeave { get; init; }

    /// <summary>修正の履歴（誰がいつ何を直したか）。</summary>
    public ImmutableArray<ApprovalEntry> Corrections { get; init; } = [];

    public static string KeyOf(string employeeId, DateOnly date)
        => Records.Key(employeeId, date.ToString("yyyy-MM-dd"));

    public string Key => KeyOf(EmployeeId, Date);
}

/// <summary>休暇申請。</summary>
public sealed record LeaveRequest
{
    public required string Id { get; init; }
    public required string EmployeeId { get; init; }
    public required LeaveKind Kind { get; init; }
    public required DateOnly From { get; init; }
    public required DateOnly To { get; init; }

    /// <summary>土日と会社休日を除いた日数。</summary>
    public required decimal Days { get; init; }

    public string? Reason { get; init; }
    public DocumentStatus Status { get; init; } = DocumentStatus.申請中;
    public ImmutableArray<ApprovalEntry> Trail { get; init; } = [];
}

/// <summary>年度ごとの有給残。</summary>
public sealed record LeaveBalance
{
    public required string EmployeeId { get; init; }
    public required int FiscalYear { get; init; }
    public decimal Granted { get; init; }
    public decimal Used { get; init; }
    public decimal Remaining => Granted - Used;

    public static string KeyOf(string employeeId, int fiscalYear)
        => Records.Key(employeeId, fiscalYear.ToString("D4"));
}

/// <summary>月次の締め結果。締めた月は打刻や修正を受け付けない。</summary>
public sealed record AttendanceClosing
{
    public required string EmployeeId { get; init; }
    public required string Month { get; init; }
    public required DateTimeOffset ClosedAt { get; init; }
    public required string ClosedBy { get; init; }
    public int WorkMinutes { get; init; }
    public int OvertimeMinutes { get; init; }
    public int LateNightMinutes { get; init; }
    public int HolidayWorkMinutes { get; init; }
    public int AttendedDays { get; init; }
    public int LateArrivalDays { get; init; }
    public int EarlyLeaveDays { get; init; }

    public static string KeyOf(string employeeId, string month) => Records.Key(employeeId, month);
}

// ---------- 操作 ----------

public sealed record ClockIn : ChangeDetail
{
    public required string EmployeeId { get; init; }
    public required DateOnly Date { get; init; }
    public required TimeOnly Time { get; init; }
}

public sealed record ClockOut : ChangeDetail
{
    public required string EmployeeId { get; init; }
    public required DateOnly Date { get; init; }
    public required TimeOnly Time { get; init; }

    /// <summary>日をまたいで退勤した場合は true。</summary>
    public bool NextDay { get; init; }
}

public sealed record RecordBreak : ChangeDetail
{
    public required string EmployeeId { get; init; }
    public required DateOnly Date { get; init; }
    public required int Minutes { get; init; }
}

public sealed record CorrectWorkDay : ChangeDetail
{
    public required string EmployeeId { get; init; }
    public required DateOnly Date { get; init; }
    public TimeOnly? Start { get; init; }
    public TimeOnly? End { get; init; }
    public bool EndNextDay { get; init; }
    public int? BreakMinutes { get; init; }
    public required string Reason { get; init; }
}

public sealed record RegisterCompanyHoliday : ChangeDetail
{
    public required DateOnly Date { get; init; }
}

public sealed record GrantPaidLeave : ChangeDetail
{
    public required string EmployeeId { get; init; }
    public required int FiscalYear { get; init; }
    public required decimal Days { get; init; }
}

public sealed record RequestLeave : ChangeDetail
{
    public required string EmployeeId { get; init; }
    public required LeaveKind Kind { get; init; }
    public required DateOnly From { get; init; }
    public required DateOnly To { get; init; }
    public string? Reason { get; init; }
}

public sealed record DecideLeave : ChangeDetail
{
    public required string LeaveRequestId { get; init; }
    public required bool Approve { get; init; }
    public string? Comment { get; init; }
}

public sealed record CloseMonthlyAttendance : ChangeDetail
{
    public required string EmployeeId { get; init; }

    /// <summary>締める月（yyyy-MM）。</summary>
    public required string Month { get; init; }
}

public sealed record ReopenMonthlyAttendance : ChangeDetail
{
    public required string EmployeeId { get; init; }
    public required string Month { get; init; }
    public required string Reason { get; init; }
}

// ---------- 計算 ----------

/// <summary>勤怠時間の計算。時刻と設定だけから決まり、実行中の時計は参照しない。</summary>
public static class AttendanceCalculator
{
    /// <summary>深夜として扱う時間帯（その日の 0 時からの分）。0〜5 時と 22 時〜翌 5 時。</summary>
    private static readonly (int Start, int End)[] NightRanges = [(0, 300), (1320, 1740)];

    public static WorkDay Recalculate(WorkDay day, Employee employee)
    {
        if (day.StartMinutes is not { } start || day.EndMinutes is not { } end)
        {
            return day with
            {
                WorkMinutes = 0,
                OvertimeMinutes = 0,
                LateNightMinutes = 0,
                HolidayWorkMinutes = 0,
                LateArrival = false,
                EarlyLeave = false,
            };
        }

        if (end <= start)
        {
            throw new BusinessRuleException("退勤時刻は出勤時刻より後にしてください。日をまたぐ場合は翌日扱いを指定してください。");
        }

        var span = end - start;
        var breakMinutes = Math.Min(day.BreakMinutes, span);
        var work = span - breakMinutes;

        var night = 0;
        foreach (var (rangeStart, rangeEnd) in NightRanges)
        {
            night += Overlap(start, end, rangeStart, rangeEnd);
        }

        night = Math.Min(night, work);

        var overtime = day.IsHoliday ? 0 : Math.Max(0, work - employee.StandardWorkMinutes);
        var holidayWork = day.IsHoliday ? work : 0;

        return day with
        {
            BreakMinutes = breakMinutes,
            WorkMinutes = work,
            OvertimeMinutes = overtime,
            LateNightMinutes = night,
            HolidayWorkMinutes = holidayWork,
            LateArrival = !day.IsHoliday && start > MinutesOf(employee.StartTime),
            EarlyLeave = !day.IsHoliday && end < MinutesOf(employee.EndTime),
        };
    }

    public static int MinutesOf(TimeOnly time) => (time.Hour * 60) + time.Minute;

    private static int Overlap(int start, int end, int rangeStart, int rangeEnd)
        => Math.Max(0, Math.Min(end, rangeEnd) - Math.Max(start, rangeStart));

    /// <summary>年度（4 月始まり）。</summary>
    public static int FiscalYearOf(DateOnly date) => date.Month >= 4 ? date.Year : date.Year - 1;

    /// <summary>土日と会社休日を除いた日数を数える。</summary>
    public static decimal CountWorkingDays(BusinessState state, DateOnly from, DateOnly to)
    {
        var days = 0;
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            if (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                continue;
            }

            if (state.IsHoliday(date))
            {
                continue;
            }

            days++;
        }

        return days;
    }
}

// ---------- 業務ルール ----------

public static class AttendanceRules
{
    public static RuleSet<BusinessState> Register(RuleSet<BusinessState> rules) => rules
        .On<ClockIn>((state, detail, context) =>
        {
            var employee = state.RequireEmployee(detail.EmployeeId);
            RequireOpenMonth(state, detail.EmployeeId, detail.Date);

            var key = WorkDay.KeyOf(detail.EmployeeId, detail.Date);
            var day = state.WorkDays.TryGetValue(key, out var existing)
                ? existing
                : NewDay(state, detail.EmployeeId, detail.Date);

            if (day.StartMinutes is not null)
            {
                throw new BusinessRuleException($"{detail.Date:yyyy-MM-dd} は既に出勤打刻されています。修正する場合は勤怠修正を使ってください。");
            }

            var updated = AttendanceCalculator.Recalculate(
                day with { StartMinutes = AttendanceCalculator.MinutesOf(detail.Time) },
                employee);

            return state with { WorkDays = state.WorkDays.SetItem(key, updated) };
        })
        .On<ClockOut>((state, detail, context) =>
        {
            var employee = state.RequireEmployee(detail.EmployeeId);
            RequireOpenMonth(state, detail.EmployeeId, detail.Date);

            var key = WorkDay.KeyOf(detail.EmployeeId, detail.Date);
            if (!state.WorkDays.TryGetValue(key, out var day) || day.StartMinutes is null)
            {
                throw new BusinessRuleException($"{detail.Date:yyyy-MM-dd} の出勤打刻がありません。");
            }

            if (day.EndMinutes is not null)
            {
                throw new BusinessRuleException($"{detail.Date:yyyy-MM-dd} は既に退勤打刻されています。");
            }

            var end = AttendanceCalculator.MinutesOf(detail.Time) + (detail.NextDay ? 1440 : 0);

            // 所定の休憩がまだ入っていなければ、既定値を入れる。
            var breakMinutes = day.BreakMinutes > 0 ? day.BreakMinutes : employee.StandardBreakMinutes;

            var updated = AttendanceCalculator.Recalculate(
                day with { EndMinutes = end, BreakMinutes = breakMinutes },
                employee);

            return state with
            {
                WorkDays = state.WorkDays.SetItem(key, updated),
                Totals = state.Totals with { WorkMinutes = state.Totals.WorkMinutes.Add(updated.WorkMinutes) },
            };
        })
        .On<RecordBreak>((state, detail, _) =>
        {
            var employee = state.RequireEmployee(detail.EmployeeId);
            RequireOpenMonth(state, detail.EmployeeId, detail.Date);
            Guard.NotNegative(detail.Minutes, "休憩時間");

            var key = WorkDay.KeyOf(detail.EmployeeId, detail.Date);
            var day = state.WorkDays.TryGetValue(key, out var existing)
                ? existing
                : NewDay(state, detail.EmployeeId, detail.Date);

            var updated = AttendanceCalculator.Recalculate(day with { BreakMinutes = detail.Minutes }, employee);
            return state with { WorkDays = state.WorkDays.SetItem(key, updated) };
        })
        .On<CorrectWorkDay>((state, detail, context) =>
        {
            var employee = state.RequireEmployee(detail.EmployeeId);
            RequireOpenMonth(state, detail.EmployeeId, detail.Date);
            Guard.Text(detail.Reason, "修正理由");

            var key = WorkDay.KeyOf(detail.EmployeeId, detail.Date);
            var day = state.WorkDays.TryGetValue(key, out var existing)
                ? existing
                : NewDay(state, detail.EmployeeId, detail.Date);

            var corrected = day with
            {
                StartMinutes = detail.Start is { } s ? AttendanceCalculator.MinutesOf(s) : day.StartMinutes,
                EndMinutes = detail.End is { } e
                    ? AttendanceCalculator.MinutesOf(e) + (detail.EndNextDay ? 1440 : 0)
                    : day.EndMinutes,
                BreakMinutes = detail.BreakMinutes ?? day.BreakMinutes,
                Corrections = day.Corrections.Add(new ApprovalEntry
                {
                    ActorId = context.ActorId,
                    Action = "修正",
                    At = context.OccurredAt,
                    Comment = detail.Reason,
                }),
            };

            return state with
            {
                WorkDays = state.WorkDays.SetItem(key, AttendanceCalculator.Recalculate(corrected, employee)),
            };
        })
        .On<RegisterCompanyHoliday>((state, detail, _) =>
            state with { CompanyHolidays = state.CompanyHolidays.Add(detail.Date.ToString("yyyy-MM-dd")) })
        .On<GrantPaidLeave>((state, detail, _) =>
        {
            state.RequireEmployee(detail.EmployeeId);
            Guard.Positive(detail.Days, "付与日数");

            var key = LeaveBalance.KeyOf(detail.EmployeeId, detail.FiscalYear);
            var balance = state.LeaveBalances.TryGetValue(key, out var existing)
                ? existing
                : new LeaveBalance { EmployeeId = detail.EmployeeId, FiscalYear = detail.FiscalYear };

            return state with
            {
                LeaveBalances = state.LeaveBalances.SetItem(key, balance with { Granted = balance.Granted + detail.Days }),
            };
        })
        .On<RequestLeave>((state, detail, context) =>
        {
            state.RequireEmployee(detail.EmployeeId);
            if (detail.To < detail.From)
            {
                throw new BusinessRuleException("終了日は開始日以降にしてください。");
            }

            var days = AttendanceCalculator.CountWorkingDays(state, detail.From, detail.To);
            if (days <= 0)
            {
                throw new BusinessRuleException("指定した期間に勤務日が含まれていません。");
            }

            var id = context.NewId("休暇");
            return state with
            {
                LeaveRequests = state.LeaveRequests.SetItem(id, new LeaveRequest
                {
                    Id = id,
                    EmployeeId = detail.EmployeeId,
                    Kind = detail.Kind,
                    From = detail.From,
                    To = detail.To,
                    Days = days,
                    Reason = detail.Reason,
                    Status = DocumentStatus.申請中,
                    Trail =
                    [
                        new ApprovalEntry
                        {
                            ActorId = context.ActorId,
                            Action = "申請",
                            At = context.OccurredAt,
                        },
                    ],
                }),
            };
        })
        .On<DecideLeave>((state, detail, context) =>
        {
            var request = state.RequireLeaveRequest(detail.LeaveRequestId);
            if (request.Status != DocumentStatus.申請中)
            {
                throw new BusinessRuleException($"休暇申請 {request.Id} は既に {request.Status} です。");
            }

            var trail = request.Trail.Add(new ApprovalEntry
            {
                ActorId = context.ActorId,
                Action = detail.Approve ? "承認" : "却下",
                At = context.OccurredAt,
                Comment = detail.Comment,
            });

            if (!detail.Approve)
            {
                return state with
                {
                    LeaveRequests = state.LeaveRequests.SetItem(
                        request.Id,
                        request with { Status = DocumentStatus.却下, Trail = trail }),
                };
            }

            var balances = state.LeaveBalances;
            if (request.Kind == LeaveKind.年次有給)
            {
                var fiscalYear = AttendanceCalculator.FiscalYearOf(request.From);
                var key = LeaveBalance.KeyOf(request.EmployeeId, fiscalYear);
                var balance = balances.TryGetValue(key, out var existing)
                    ? existing
                    : new LeaveBalance { EmployeeId = request.EmployeeId, FiscalYear = fiscalYear };

                if (balance.Remaining < request.Days)
                {
                    throw new BusinessRuleException(
                        $"有給残が足りません（残 {balance.Remaining} 日 / 申請 {request.Days} 日）。");
                }

                balances = balances.SetItem(key, balance with { Used = balance.Used + request.Days });
            }

            return state with
            {
                LeaveRequests = state.LeaveRequests.SetItem(
                    request.Id,
                    request with { Status = DocumentStatus.承認済, Trail = trail }),
                LeaveBalances = balances,
            };
        })
        .On<CloseMonthlyAttendance>((state, detail, context) =>
        {
            state.RequireEmployee(detail.EmployeeId);
            Guard.Text(detail.Month, "対象月");

            var key = AttendanceClosing.KeyOf(detail.EmployeeId, detail.Month);
            if (state.AttendanceClosings.ContainsKey(key))
            {
                throw new BusinessRuleException($"{detail.Month} は既に締め済みです。");
            }

            var days = state.WorkDays.Values
                .Where(d => d.EmployeeId == detail.EmployeeId && d.Date.ToString("yyyy-MM") == detail.Month)
                .ToList();

            var closing = new AttendanceClosing
            {
                EmployeeId = detail.EmployeeId,
                Month = detail.Month,
                ClosedAt = context.OccurredAt,
                ClosedBy = context.ActorId,
                WorkMinutes = days.Sum(d => d.WorkMinutes),
                OvertimeMinutes = days.Sum(d => d.OvertimeMinutes),
                LateNightMinutes = days.Sum(d => d.LateNightMinutes),
                HolidayWorkMinutes = days.Sum(d => d.HolidayWorkMinutes),
                AttendedDays = days.Count(d => d.WorkMinutes > 0),
                LateArrivalDays = days.Count(d => d.LateArrival),
                EarlyLeaveDays = days.Count(d => d.EarlyLeave),
            };

            return state with { AttendanceClosings = state.AttendanceClosings.SetItem(key, closing) };
        })
        .On<ReopenMonthlyAttendance>((state, detail, _) =>
        {
            Guard.Text(detail.Reason, "解除理由");
            var key = AttendanceClosing.KeyOf(detail.EmployeeId, detail.Month);
            if (!state.AttendanceClosings.ContainsKey(key))
            {
                throw new BusinessRuleException($"{detail.Month} は締められていません。");
            }

            return state with { AttendanceClosings = state.AttendanceClosings.Remove(key) };
        });

    private static WorkDay NewDay(BusinessState state, string employeeId, DateOnly date) => new()
    {
        EmployeeId = employeeId,
        Date = date,
        IsHoliday = state.IsHoliday(date) || date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday,
    };

    private static void RequireOpenMonth(BusinessState state, string employeeId, DateOnly date)
    {
        if (state.IsAttendanceClosed(employeeId, date))
        {
            throw new BusinessRuleException(
                $"{date:yyyy-MM} は締め済みのため変更できません。変更するには締めを解除してください。");
        }
    }
}
