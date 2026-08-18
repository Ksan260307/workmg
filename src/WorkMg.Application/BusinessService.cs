using System.Collections.Immutable;
using WorkMg.Core;
using WorkMg.Domain;

namespace WorkMg.Application;

/// <summary>
/// 画面や外部から使う入口。
///
/// 「操作を受け付ける」側と「見る」側をはっきり分けてある。
/// ・操作は <see cref="Submit"/> だけを通り、必ず履歴に残る。
/// ・見る側は状態を読み取るだけで、状態を変えることはない。
/// ・表示の見せ方（並び順・ページ）は見る側だけに渡り、業務の結果には届かない。
/// </summary>
public sealed class BusinessService : IDisposable
{
    private readonly RecordEngine<BusinessState> _engine;
    private readonly IRuleSet<BusinessState> _rules;

    /// <summary>操作を受け付ける処理は同時に 1 件ずつ行う。通し番号が飛ばないようにするため。</summary>
    private readonly object _gate = new();

    public BusinessService(
        RecordEngine<BusinessState> engine,
        IRuleSet<BusinessState> rules,
        AccessPolicy? policy = null)
    {
        _engine = engine;
        _rules = rules;
        Policy = policy ?? AccessPolicies.Default;
    }

    /// <summary>メモリ上だけで動く一式を作る（試用・試験向け）。</summary>
    public static BusinessService CreateInMemory(DateTimeOffset createdAt, int snapshotInterval = 50)
    {
        var rules = BusinessRules.Create();
        var store = new InMemoryRecordStore(new LogHeader
        {
            Compatibility = rules.Compatibility,
            Audit = AuditInfo.Create(typeof(BusinessService).Assembly.GetName().Version?.ToString() ?? "1.0.0", createdAt),
        });

        var engine = RecordEngine<BusinessState>.Open(rules, store, new InMemorySnapshotStore<BusinessState>(snapshotInterval));
        return new BusinessService(engine, rules);
    }

    public AccessPolicy Policy { get; }

    public BusinessState State => _engine.Current;

    public long LastSequence => _engine.LastSequence;

    public CompatibilityKey Compatibility => _engine.Compatibility;

    public IRecordStore History => _engine.Store;

    // ---------- 操作 ----------

    /// <summary>操作を 1 件受け付ける。業務ルールに通らなければ履歴には残らない。</summary>
    public ChangeRecord Submit(
        ChangeDetail detail,
        DateTimeOffset occurredAt,
        string actorId,
        string? note = null,
        IReadOnlyDictionary<string, string>? externalValues = null)
    {
        lock (_gate)
        {
            return _engine.Record(detail, occurredAt, actorId, note, externalValues);
        }
    }

    /// <summary>まとめて受け付ける。1 件でも失敗したらその時点で止まる。</summary>
    public IReadOnlyList<ChangeRecord> SubmitAll(
        IEnumerable<ChangeDetail> details, DateTimeOffset occurredAt, string actorId)
        => details.Select(d => Submit(d, occurredAt, actorId)).ToList();

    // ---------- 見る ----------

    /// <summary>一覧を取り出す。公開設定と表示設定をこの順で通す。</summary>
    public ReportTable Report(
        string name,
        Viewer viewer,
        IReadOnlyDictionary<string, string>? parameters = null,
        DisplayOptions? display = null)
    {
        var definition = ReportCatalog.Find(name);
        var table = definition.Build(State, new ReportArgs(parameters));

        table = RestrictToOwnRows(table, viewer);
        table = Policy.Apply(viewer, table);

        return (display ?? DisplayOptions.Default).Apply(table);
    }

    /// <summary>一覧を CSV にする。書き出す前に必ず公開設定を通す。</summary>
    public string ExportCsv(
        string name,
        Viewer viewer,
        IReadOnlyDictionary<string, string>? parameters = null)
    {
        var definition = ReportCatalog.Find(name);
        var table = definition.Build(State, new ReportArgs(parameters));

        table = RestrictToOwnRows(table, viewer);
        table = Policy.Apply(viewer, table);

        return CsvWriter.Write(table);
    }

    /// <summary>
    /// その利用者が使える一覧の一覧。
    /// 1 列も見せられない一覧は、開いても中身が空になるので出さない。
    /// </summary>
    public IReadOnlyList<ReportDefinition> AvailableReports(Viewer viewer)
        => ReportCatalog.All
            .Where(r => Policy.CanSeeArea(viewer, r.Area))
            .Where(r => ReportCatalog.ColumnsOf(r.Name).Any(c => Policy.CanSee(viewer, r.Area, c)))
            .ToList();

    // ---------- 試算 ----------

    /// <summary>
    /// 「もしこの操作をしたらどうなるか」を、履歴に残さずに試す。
    /// 現在の状態は変わらない。
    /// </summary>
    public TrialResult<BusinessState> Trial(
        IEnumerable<ChangeDetail> details,
        DateTimeOffset occurredAt,
        string actorId,
        TrialBudget? budget = null)
    {
        var sequence = _engine.LastSequence;
        var records = details.Select(detail => new ChangeRecord
        {
            Sequence = ++sequence,
            OccurredAt = occurredAt,
            ActorId = actorId,
            Detail = detail,
        });

        return TrialRun.Run(_rules, State, records, budget);
    }

    // ---------- 点検 ----------

    /// <summary>
    /// 履歴の整合性を自分で点検する。
    /// ・履歴から組み立て直した結果が、いまの状態と一致するか。
    /// ・保存点を捨てて組み立て直しても同じ結果になるか。
    /// </summary>
    public IntegrityReport CheckIntegrity()
    {
        lock (_gate)
        {
            return CheckIntegrityCore();
        }
    }

    private IntegrityReport CheckIntegrityCore()
    {
        var current = StateFingerprint.Of(State);
        var fromHistory = StateFingerprint.Of(_engine.RebuildFromHistory(_engine.LastSequence));
        var withSnapshots = StateFingerprint.Of(_engine.RebuildUsingSnapshots(_engine.LastSequence));

        return new IntegrityReport
        {
            RecordCount = _engine.RecordCount,
            LastSequence = _engine.LastSequence,
            CurrentFingerprint = current,
            RebuiltFingerprint = fromHistory,
            SnapshotFingerprint = withSnapshots,
            RebuildMatches = string.Equals(current, fromHistory, StringComparison.Ordinal),
            SnapshotMatches = string.Equals(fromHistory, withSnapshots, StringComparison.Ordinal),
            Compatibility = _engine.Compatibility.Describe(),
        };
    }

    /// <summary>指定した時点まで巻き戻した状態を取り出す（現在の状態は変わらない）。</summary>
    public BusinessState StateAt(long sequence)
    {
        lock (_gate)
        {
            return _engine.RebuildFromHistory(sequence);
        }
    }

    /// <summary>開いている保管先を閉じる。</summary>
    public void Dispose()
    {
        if (_engine.Store is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    // ---------- 内部 ----------

    /// <summary>自分の分だけを見てよい利用者には、自分の行だけを残す。</summary>
    private static ReportTable RestrictToOwnRows(ReportTable table, Viewer viewer)
    {
        if (!AccessPolicies.PersonalAreas.Contains(table.Area, StringComparer.Ordinal))
        {
            return table;
        }

        if (AccessPolicies.CanSeeOthers(viewer))
        {
            return table;
        }

        if (!table.Columns.Contains("社員コード"))
        {
            return table;
        }

        var rows = table.Rows
            .Where(r => string.Equals(r.Text("社員コード"), viewer.UserId, StringComparison.Ordinal))
            .ToImmutableArray();

        return table with { Rows = rows, TotalCount = rows.Length };
    }
}

/// <summary>履歴の点検結果。</summary>
public sealed record IntegrityReport
{
    public required int RecordCount { get; init; }
    public required long LastSequence { get; init; }
    public required string CurrentFingerprint { get; init; }
    public required string RebuiltFingerprint { get; init; }
    public required string SnapshotFingerprint { get; init; }
    public required bool RebuildMatches { get; init; }
    public required bool SnapshotMatches { get; init; }
    public required string Compatibility { get; init; }

    public bool AllGood => RebuildMatches && SnapshotMatches;

    public string Describe() => AllGood
        ? $"履歴 {RecordCount} 件から組み立て直した結果は、いまの状態と一致しています。"
        : "履歴から組み立て直した結果が、いまの状態と一致しません。";
}
