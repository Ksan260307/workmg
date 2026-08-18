namespace WorkMg.Core;

/// <summary>
/// 変更記録を受け付け、そこから現在の状態を組み立てる中心の仕組み。
///
/// 守っている決まり:
///  1. 正本は変更記録の並びだけ。状態そのものは保存しなくても復元できる。
///  2. 同じ履歴からは何度組み立て直しても必ず同じ状態になる。
///  3. 版の鍵が合わない履歴・保存点は読み込まずに拒否する。
///  4. 業務ルールに弾かれた操作は履歴に残さない。
/// </summary>
public sealed class RecordEngine<TState> where TState : class
{
    private readonly IRuleSet<TState> _rules;
    private readonly IRecordStore _store;
    private readonly ISnapshotStore<TState> _snapshots;

    private RecordEngine(IRuleSet<TState> rules, IRecordStore store, ISnapshotStore<TState> snapshots)
    {
        _rules = rules;
        _store = store;
        _snapshots = snapshots;
        Current = rules.CreateInitial();
    }

    /// <summary>現在の状態。</summary>
    public TState Current { get; private set; }

    /// <summary>最後に記録した通し番号。</summary>
    public long LastSequence { get; private set; }

    /// <summary>履歴に入っている記録の総数。</summary>
    public int RecordCount => _store.ReadAll().Count;

    public CompatibilityKey Compatibility => _rules.Compatibility;

    public IRecordStore Store => _store;

    /// <summary>
    /// 保管庫を開き、履歴から現在の状態を組み立てる。
    /// 版の鍵が合わなければ拒否する。
    /// </summary>
    public static RecordEngine<TState> Open(
        IRuleSet<TState> rules,
        IRecordStore store,
        ISnapshotStore<TState>? snapshots = null)
    {
        rules.Compatibility.Validate();
        store.Header.Compatibility.Validate();

        if (!rules.Compatibility.Equals(store.Header.Compatibility))
        {
            throw new IncompatibleHistoryException(rules.Compatibility, store.Header.Compatibility);
        }

        var engine = new RecordEngine<TState>(rules, store, snapshots ?? new NoSnapshotStore<TState>());
        engine.ReloadFromHistory();
        return engine;
    }

    /// <summary>
    /// 操作を 1 件受け付ける。
    /// 先に業務ルールを通し、通った場合だけ履歴へ追記する。
    /// </summary>
    public ChangeRecord Record(
        ChangeDetail detail,
        DateTimeOffset occurredAt,
        string actorId,
        string? note = null,
        IReadOnlyDictionary<string, string>? externalValues = null)
    {
        ArgumentNullException.ThrowIfNull(detail);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);

        var record = new ChangeRecord
        {
            Sequence = LastSequence + 1,
            OccurredAt = occurredAt,
            ActorId = actorId,
            Detail = detail,
            Note = note,
            ExternalValues = externalValues is null
                ? System.Collections.Immutable.ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal)
                : System.Collections.Immutable.ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal, externalValues),
        };

        // ルールを先に通す。ここで弾かれた操作は履歴に残らない。
        var next = _rules.Apply(Current, record);

        _store.Append(record);
        Current = next;
        LastSequence = record.Sequence;

        if (_snapshots.Interval > 0 && LastSequence % _snapshots.Interval == 0)
        {
            _snapshots.Save(new Snapshot<TState>
            {
                Sequence = LastSequence,
                State = Current,
                Compatibility = _rules.Compatibility,
            });
        }

        return record;
    }

    /// <summary>
    /// 指定の通し番号までの状態を、履歴だけから組み立て直す。
    /// 保存点は使わないので、保存点が壊れていても正しい結果になる。
    /// </summary>
    public TState RebuildFromHistory(long upToSequence)
    {
        var state = _rules.CreateInitial();
        foreach (var record in _store.ReadFrom(0))
        {
            if (record.Sequence > upToSequence)
            {
                break;
            }

            state = _rules.Apply(state, record);
        }

        return state;
    }

    /// <summary>
    /// 指定の通し番号までの状態を組み立てる。
    /// 使える保存点があればそこから続きだけを計算する（結果は履歴だけの場合と同じ）。
    /// </summary>
    public TState RebuildUsingSnapshots(long upToSequence)
    {
        var (state, from) = StartingPoint(upToSequence);
        foreach (var record in _store.ReadFrom(from))
        {
            if (record.Sequence > upToSequence)
            {
                break;
            }

            state = _rules.Apply(state, record);
        }

        return state;
    }

    /// <summary>履歴を先頭から読み直して現在の状態を作り直す。</summary>
    public void ReloadFromHistory()
    {
        var last = _store.LastSequence;
        Current = RebuildUsingSnapshots(last);
        LastSequence = last;
    }

    /// <summary>保存点をすべて捨てる。正しさには影響しない。</summary>
    public void DiscardSnapshots() => _snapshots.Clear();

    /// <summary>現在の状態の指紋。二つの状態が同一かを比べるのに使う。</summary>
    public string Fingerprint() => StateFingerprint.Of(Current);

    private (TState State, long From) StartingPoint(long upToSequence)
    {
        var snapshot = _snapshots.FindAtOrBefore(upToSequence);
        if (snapshot is null)
        {
            return (_rules.CreateInitial(), 0);
        }

        // 版の鍵が合わない保存点は無効として捨て、履歴から作り直す。
        if (!snapshot.Compatibility.Equals(_rules.Compatibility))
        {
            _snapshots.Clear();
            return (_rules.CreateInitial(), 0);
        }

        return (snapshot.State, snapshot.Sequence);
    }
}
