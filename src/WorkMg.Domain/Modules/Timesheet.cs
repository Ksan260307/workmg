using System.Collections.Immutable;
using WorkMg.Core;

namespace WorkMg.Domain.Modules;

// ---------- 工数の中身 ----------

/// <summary>1 件分の工数。</summary>
public sealed record WorkLog
{
    public required string Id { get; init; }
    public required string EmployeeId { get; init; }
    public required string ProjectId { get; init; }
    public required DateOnly Date { get; init; }
    public required string TaskName { get; init; }
    public required int Minutes { get; init; }

    /// <summary>請求対象の作業か。</summary>
    public bool Billable { get; init; } = true;

    /// <summary>社内原価（時間あたり原価 × 時間）。登録した時点の単価で確定させる。</summary>
    public decimal Cost { get; init; }

    public DocumentStatus Status { get; init; } = DocumentStatus.下書き;
    public ImmutableArray<ApprovalEntry> Trail { get; init; } = [];

    public decimal Hours => Amounts.Hours(Minutes);
    public string Month => Date.ToString("yyyy-MM");
}

// ---------- 操作 ----------

public sealed record LogWork : ChangeDetail
{
    public required string EmployeeId { get; init; }
    public required string ProjectId { get; init; }
    public required DateOnly Date { get; init; }
    public required string TaskName { get; init; }
    public required int Minutes { get; init; }
    public bool Billable { get; init; } = true;
}

public sealed record UpdateWorkLog : ChangeDetail
{
    public required string WorkLogId { get; init; }
    public int? Minutes { get; init; }
    public string? TaskName { get; init; }
    public bool? Billable { get; init; }
}

public sealed record DeleteWorkLog : ChangeDetail
{
    public required string WorkLogId { get; init; }
    public required string Reason { get; init; }
}

public sealed record SubmitTimesheet : ChangeDetail
{
    public required string EmployeeId { get; init; }
    public required string Month { get; init; }
}

public sealed record DecideTimesheet : ChangeDetail
{
    public required string EmployeeId { get; init; }
    public required string Month { get; init; }
    public required bool Approve { get; init; }
    public string? Comment { get; init; }
}

// ---------- 業務ルール ----------

public static class TimesheetRules
{
    /// <summary>1 日に登録できる工数の上限（分）。</summary>
    public const int DailyLimitMinutes = 1440;

    public static RuleSet<BusinessState> Register(RuleSet<BusinessState> rules) => rules
        .On<LogWork>((state, detail, context) =>
        {
            var employee = state.RequireEmployee(detail.EmployeeId);
            var project = state.RequireProject(detail.ProjectId);
            Guard.Text(detail.TaskName, "作業内容");

            if (detail.Minutes is <= 0 or > DailyLimitMinutes)
            {
                throw new BusinessRuleException($"作業時間は 1〜{DailyLimitMinutes} 分で指定してください。");
            }

            if (project.Status == DocumentStatus.完了)
            {
                throw new BusinessRuleException($"案件 {project.Id} は終了しているため工数を登録できません。");
            }

            if (detail.Date < project.StartDate || detail.Date > project.EndDate)
            {
                throw new BusinessRuleException(
                    $"作業日 {detail.Date:yyyy-MM-dd} が案件期間（{project.StartDate:yyyy-MM-dd}〜{project.EndDate:yyyy-MM-dd}）の外です。");
            }

            var already = DailyMinutes(state, detail.EmployeeId, detail.Date);
            if (already + detail.Minutes > DailyLimitMinutes)
            {
                throw new BusinessRuleException(
                    $"{detail.Date:yyyy-MM-dd} の工数合計が 1 日の上限を超えます（登録済 {already} 分＋{detail.Minutes} 分）。");
            }

            var id = context.NewId("工数");
            return state with
            {
                WorkLogs = state.WorkLogs.SetItem(id, new WorkLog
                {
                    Id = id,
                    EmployeeId = detail.EmployeeId,
                    ProjectId = detail.ProjectId,
                    Date = detail.Date,
                    TaskName = detail.TaskName,
                    Minutes = detail.Minutes,
                    Billable = detail.Billable,
                    Cost = Amounts.Money(employee.HourlyCost * Amounts.Hours(detail.Minutes)),
                    Status = DocumentStatus.下書き,
                }),
            };
        })
        .On<UpdateWorkLog>((state, detail, _) =>
        {
            var log = state.RequireWorkLog(detail.WorkLogId);
            RequireEditable(log);

            var employee = state.RequireEmployee(log.EmployeeId);
            var minutes = detail.Minutes ?? log.Minutes;
            if (minutes is <= 0 or > DailyLimitMinutes)
            {
                throw new BusinessRuleException($"作業時間は 1〜{DailyLimitMinutes} 分で指定してください。");
            }

            var otherMinutes = DailyMinutes(state, log.EmployeeId, log.Date) - log.Minutes;
            if (otherMinutes + minutes > DailyLimitMinutes)
            {
                throw new BusinessRuleException($"{log.Date:yyyy-MM-dd} の工数合計が 1 日の上限を超えます。");
            }

            return state with
            {
                WorkLogs = state.WorkLogs.SetItem(log.Id, log with
                {
                    Minutes = minutes,
                    TaskName = detail.TaskName ?? log.TaskName,
                    Billable = detail.Billable ?? log.Billable,
                    Cost = Amounts.Money(employee.HourlyCost * Amounts.Hours(minutes)),
                }),
            };
        })
        .On<DeleteWorkLog>((state, detail, _) =>
        {
            var log = state.RequireWorkLog(detail.WorkLogId);
            RequireEditable(log);
            Guard.Text(detail.Reason, "取消理由");
            return state with { WorkLogs = state.WorkLogs.Remove(log.Id) };
        })
        .On<SubmitTimesheet>((state, detail, context) =>
        {
            state.RequireEmployee(detail.EmployeeId);
            Guard.Text(detail.Month, "対象月");

            var targets = state.WorkLogs.Values
                .Where(l => l.EmployeeId == detail.EmployeeId
                            && l.Month == detail.Month
                            && l.Status == DocumentStatus.下書き)
                .ToList();

            if (targets.Count == 0)
            {
                throw new BusinessRuleException($"{detail.Month} に申請できる工数がありません。");
            }

            var logs = state.WorkLogs;
            foreach (var log in targets)
            {
                logs = logs.SetItem(log.Id, log with
                {
                    Status = DocumentStatus.申請中,
                    Trail = log.Trail.Add(new ApprovalEntry
                    {
                        ActorId = context.ActorId,
                        Action = "申請",
                        At = context.OccurredAt,
                    }),
                });
            }

            return state with { WorkLogs = logs };
        })
        .On<DecideTimesheet>((state, detail, context) =>
        {
            state.RequireEmployee(detail.EmployeeId);

            var targets = state.WorkLogs.Values
                .Where(l => l.EmployeeId == detail.EmployeeId
                            && l.Month == detail.Month
                            && l.Status == DocumentStatus.申請中)
                .ToList();

            if (targets.Count == 0)
            {
                throw new BusinessRuleException($"{detail.Month} に承認待ちの工数がありません。");
            }

            var logs = state.WorkLogs;
            foreach (var log in targets)
            {
                logs = logs.SetItem(log.Id, log with
                {
                    Status = detail.Approve ? DocumentStatus.承認済 : DocumentStatus.却下,
                    Trail = log.Trail.Add(new ApprovalEntry
                    {
                        ActorId = context.ActorId,
                        Action = detail.Approve ? "承認" : "却下",
                        At = context.OccurredAt,
                        Comment = detail.Comment,
                    }),
                });
            }

            return state with { WorkLogs = logs };
        });

    private static int DailyMinutes(BusinessState state, string employeeId, DateOnly date)
    {
        var total = 0;
        foreach (var log in state.WorkLogs.Values)
        {
            if (log.EmployeeId == employeeId && log.Date == date)
            {
                total += log.Minutes;
            }
        }

        return total;
    }

    private static void RequireEditable(WorkLog log)
    {
        if (log.Status is DocumentStatus.承認済)
        {
            throw new BusinessRuleException($"工数 {log.Id} は承認済みのため変更できません。");
        }
    }
}
