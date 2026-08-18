namespace WorkMg.Core;

/// <summary>処理順を入れ替えたときの検査結果。</summary>
public sealed record OrderCheckResult
{
    public required bool Consistent { get; init; }
    public required string BaselineFingerprint { get; init; }
    public string? DifferingFingerprint { get; init; }
    public IReadOnlyList<long> DifferingOrder { get; init; } = [];
    public required int Trials { get; init; }

    public string Describe() => Consistent
        ? $"{Trials} 通りの処理順すべてで同じ結果になりました。"
        : $"処理順によって結果が変わりました。通し番号の順序 [{string.Join(", ", DifferingOrder)}] で "
          + $"{DifferingFingerprint} となり、基準の {BaselineFingerprint} と一致しません。";
}

/// <summary>
/// 「互いに影響しない記録は、どの順で処理しても同じ結果になる」ことを確かめる検査。
///
/// 複数件をまとめて処理したり、処理を分担して並行に走らせたりすると処理順は変わる。
/// このとき結果が変われば、同じ操作をしても実行のたびに金額が変わることになる。
/// 集計に足し算の順序で誤差が出る計算が紛れ込んでいないかを、ここで機械的に見つける。
/// </summary>
public static class OrderIndependenceCheck
{
    /// <summary>
    /// 互いに影響しない記録の一覧を、いろいろな順で処理して結果を比べる。
    /// 各記録の通し番号は入れ替えても元のまま保つので、自動採番の番号は変わらない。
    /// </summary>
    public static OrderCheckResult Verify<TState>(
        IRuleSet<TState> rules,
        TState baseState,
        IReadOnlyList<ChangeRecord> independentRecords,
        int trials = 16,
        ulong seed = 20240101UL)
    {
        var baseline = StateFingerprint.Of(ApplyAll(rules, baseState, independentRecords));
        var random = new DeterministicRandom(seed);

        for (var trial = 0; trial < trials; trial++)
        {
            var order = independentRecords.ToList();
            random.Shuffle(order);
            var fingerprint = StateFingerprint.Of(ApplyAll(rules, baseState, order));

            if (!string.Equals(fingerprint, baseline, StringComparison.Ordinal))
            {
                return new OrderCheckResult
                {
                    Consistent = false,
                    BaselineFingerprint = baseline,
                    DifferingFingerprint = fingerprint,
                    DifferingOrder = order.Select(r => r.Sequence).ToList(),
                    Trials = trial + 1,
                };
            }
        }

        return new OrderCheckResult
        {
            Consistent = true,
            BaselineFingerprint = baseline,
            Trials = trials,
        };
    }

    /// <summary>集計（合計・平均など）が、足す順を変えても同じ値になるかを確かめる。</summary>
    public static bool ReductionIsStable<T>(
        IReadOnlyList<T> items,
        Func<IEnumerable<T>, decimal> reduce,
        int trials = 16,
        ulong seed = 20240101UL)
    {
        var baseline = reduce(items);
        var random = new DeterministicRandom(seed);

        for (var trial = 0; trial < trials; trial++)
        {
            var shuffled = items.ToList();
            random.Shuffle(shuffled);
            if (reduce(shuffled) != baseline)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>集計を分割して別々に計算し、後で足し合わせても同じ値になるかを確かめる。</summary>
    public static bool PartitionedReductionIsStable<T>(
        IReadOnlyList<T> items,
        Func<IEnumerable<T>, decimal> reduce,
        int maxPartitions = 5)
    {
        var baseline = reduce(items);

        for (var partitions = 2; partitions <= maxPartitions; partitions++)
        {
            var size = (int)Math.Ceiling(items.Count / (double)partitions);
            if (size == 0)
            {
                continue;
            }

            var total = 0m;
            for (var start = 0; start < items.Count; start += size)
            {
                total += reduce(items.Skip(start).Take(size).ToList());
            }

            if (total != baseline)
            {
                return false;
            }
        }

        return true;
    }

    private static TState ApplyAll<TState>(IRuleSet<TState> rules, TState baseState, IEnumerable<ChangeRecord> records)
    {
        var state = baseState;
        foreach (var record in records)
        {
            state = rules.Apply(state, record);
        }

        return state;
    }
}
