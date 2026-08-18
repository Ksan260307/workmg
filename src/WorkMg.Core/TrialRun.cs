namespace WorkMg.Core;

/// <summary>試算に使ってよい上限。上限を超えた分は次回へ持ち越す。</summary>
public sealed record TrialBudget
{
    public int MaxRecords { get; init; } = 1000;
    public TimeSpan MaxDuration { get; init; } = TimeSpan.FromMilliseconds(500);

    public static TrialBudget Default => new();
}

/// <summary>試算の結果。</summary>
public sealed record TrialResult<TState>
{
    public required TState State { get; init; }
    public required int AppliedCount { get; init; }

    /// <summary>上限に達して適用できなかった残り。次回の試算へ持ち越す。</summary>
    public required IReadOnlyList<ChangeRecord> Carried { get; init; }

    public bool BudgetReached => Carried.Count > 0;
}

/// <summary>
/// 「もしこうしたらどうなるか」を、本番の履歴に一切触れずに試す仕組み。
///
/// 本番の状態の複製の上でだけ計算するため、試算をいくら実行しても
/// 現在の在庫や売上は変わらない。試算の結果を本番に反映したい場合は、
/// 通常どおり <see cref="RecordEngine{TState}.Record"/> で改めて記録する。
///
/// 1 回あたりの処理量に上限を設け、超えた分は次回へ持ち越すので、
/// 大きな試算が通常の業務処理を止めることはない。
/// </summary>
public static class TrialRun
{
    public static TrialResult<TState> Run<TState>(
        IRuleSet<TState> rules,
        TState baseState,
        IEnumerable<ChangeRecord> trialRecords,
        TrialBudget? budget = null,
        Func<TimeSpan>? elapsed = null)
    {
        budget ??= TrialBudget.Default;
        var pending = trialRecords.ToList();
        var state = baseState;
        var applied = 0;

        var watch = System.Diagnostics.Stopwatch.StartNew();
        TimeSpan Elapsed() => elapsed?.Invoke() ?? watch.Elapsed;

        var index = 0;
        while (index < pending.Count)
        {
            if (applied >= budget.MaxRecords || Elapsed() >= budget.MaxDuration)
            {
                break;
            }

            state = rules.Apply(state, pending[index]);
            applied++;
            index++;
        }

        return new TrialResult<TState>
        {
            State = state,
            AppliedCount = applied,
            Carried = pending.Skip(index).ToList(),
        };
    }
}
