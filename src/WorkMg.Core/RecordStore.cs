namespace WorkMg.Core;

/// <summary>履歴ファイルの先頭に置く情報。</summary>
public sealed record LogHeader
{
    public required CompatibilityKey Compatibility { get; init; }
    public required AuditInfo Audit { get; init; }
}

/// <summary>読み込み側と履歴の版が合わないときの例外。</summary>
public sealed class IncompatibleHistoryException(CompatibilityKey expected, CompatibilityKey actual)
    : InvalidOperationException(
        $"履歴の版が現在のシステムと一致しないため読み込めません。" +
        $"履歴側: {actual.Describe()} / システム側: {expected.Describe()}。" +
        $"読み込むには履歴の移行が必要です。")
{
    public CompatibilityKey Expected { get; } = expected;
    public CompatibilityKey Actual { get; } = actual;
}

/// <summary>
/// 変更記録の保管庫。追記しかできない。
/// 記録済みの内容を書き換えたり削除したりする操作は用意しない。
/// </summary>
public interface IRecordStore
{
    LogHeader Header { get; }
    long LastSequence { get; }
    void Append(ChangeRecord record);
    IEnumerable<ChangeRecord> ReadFrom(long afterSequence);
    IReadOnlyList<ChangeRecord> ReadAll();
}

/// <summary>メモリ上に持つ保管庫。試験用と一時利用向け。</summary>
public sealed class InMemoryRecordStore : IRecordStore
{
    private readonly List<ChangeRecord> _records = [];

    public InMemoryRecordStore(LogHeader header)
    {
        header.Compatibility.Validate();
        Header = header;
    }

    public LogHeader Header { get; }

    public long LastSequence => _records.Count == 0 ? 0 : _records[^1].Sequence;

    public void Append(ChangeRecord record)
    {
        var expected = LastSequence + 1;
        if (record.Sequence != expected)
        {
            throw new InvalidOperationException(
                $"通し番号が飛んでいます。期待値 {expected} に対して {record.Sequence} が渡されました。");
        }

        _records.Add(record);
    }

    public IEnumerable<ChangeRecord> ReadFrom(long afterSequence)
    {
        foreach (var record in _records)
        {
            if (record.Sequence > afterSequence)
            {
                yield return record;
            }
        }
    }

    public IReadOnlyList<ChangeRecord> ReadAll() => _records;
}
