namespace WorkMg.Core;

/// <summary>
/// ある時点の状態をまるごと控えた保存点。
/// 履歴から作り直せる「速く読み込むためだけの控え」であり、正本ではない。
/// 捨てても正しさは失われない。
/// </summary>
public sealed record Snapshot<TState>
{
    public required long Sequence { get; init; }
    public required TState State { get; init; }

    /// <summary>作成時の版の鍵。現在の版と合わない保存点は捨てる。</summary>
    public required CompatibilityKey Compatibility { get; init; }
}

/// <summary>保存点の置き場。</summary>
public interface ISnapshotStore<TState>
{
    /// <summary>何件ごとに保存点を作るか。0 なら保存点を作らない。</summary>
    int Interval { get; }

    void Save(Snapshot<TState> snapshot);

    /// <summary>指定の通し番号以下で最も新しい保存点を返す。無ければ null。</summary>
    Snapshot<TState>? FindAtOrBefore(long sequence);

    /// <summary>保存点をすべて捨てる。</summary>
    void Clear();
}

/// <summary>保存点を作らない置き場。</summary>
public sealed class NoSnapshotStore<TState> : ISnapshotStore<TState>
{
    public int Interval => 0;
    public void Save(Snapshot<TState> snapshot) { }
    public Snapshot<TState>? FindAtOrBefore(long sequence) => null;
    public void Clear() { }
}

/// <summary>メモリ上に保存点を持つ置き場。</summary>
public sealed class InMemorySnapshotStore<TState>(int interval) : ISnapshotStore<TState>
{
    private readonly SortedDictionary<long, Snapshot<TState>> _snapshots = [];

    public int Interval { get; } = interval >= 0
        ? interval
        : throw new ArgumentOutOfRangeException(nameof(interval), "保存点の間隔は 0 以上で指定してください。");

    public void Save(Snapshot<TState> snapshot) => _snapshots[snapshot.Sequence] = snapshot;

    public Snapshot<TState>? FindAtOrBefore(long sequence)
    {
        Snapshot<TState>? found = null;
        foreach (var (key, value) in _snapshots)
        {
            if (key > sequence)
            {
                break;
            }

            found = value;
        }

        return found;
    }

    public void Clear() => _snapshots.Clear();
}
