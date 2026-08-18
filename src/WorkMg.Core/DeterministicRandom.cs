namespace WorkMg.Core;

/// <summary>
/// 種を明示して作る乱数。同じ種からは必ず同じ並びが出る。
/// 実装や実行環境が変わっても同じ結果になるよう、計算方法をここに固定している。
/// （業務ルールの中で暗黙に乱数を使うことは禁止。使う場合は必ず種を記録に残す。）
/// </summary>
public sealed class DeterministicRandom(ulong seed)
{
    private ulong _state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;

    public ulong NextUInt64()
    {
        // splitmix64
        _state += 0x9E3779B97F4A7C15UL;
        var z = _state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>0 以上 max 未満の整数を返す。</summary>
    public int Next(int max)
        => max <= 0 ? 0 : (int)(NextUInt64() % (ulong)max);

    /// <summary>並びをその場で入れ替える。</summary>
    public void Shuffle<T>(IList<T> items)
    {
        for (var i = items.Count - 1; i > 0; i--)
        {
            var j = Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }
}
