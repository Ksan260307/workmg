namespace WorkMg.Core;

/// <summary>知らない操作が履歴に入っていたときの例外。</summary>
public sealed class UnknownOperationException(string operationName)
    : InvalidOperationException($"操作『{operationName}』に対応する業務ルールが登録されていません。")
{
    public string OperationName { get; } = operationName;
}

/// <summary>業務ルールが入力を受け付けなかったときの例外。</summary>
public sealed class BusinessRuleException(string message) : InvalidOperationException(message);

/// <summary>
/// 状態を次の状態へ進める業務ルールの集まり。
/// </summary>
public interface IRuleSet<TState>
{
    /// <summary>この一式が作る結果を左右する版の鍵。</summary>
    CompatibilityKey Compatibility { get; }

    /// <summary>何も記録されていない初期状態。</summary>
    TState CreateInitial();

    /// <summary>記録を 1 件適用して次の状態を返す。</summary>
    TState Apply(TState state, ChangeRecord record);

    /// <summary>登録済みの操作名の一覧。</summary>
    IReadOnlyList<string> RegisteredOperations { get; }

    /// <summary>その操作が登録されているか。</summary>
    bool Handles(Type detailType);
}

/// <summary>
/// 業務ルールの登録先。
/// 登録するルールは「同じ状態と同じ記録からは必ず同じ結果を返す」計算だけで書く。
/// 現在時刻の取得、乱数、ファイル入出力、画面表示をルールの中で行ってはいけない。
/// </summary>
public sealed class RuleSet<TState> : IRuleSet<TState>
{
    private readonly Dictionary<Type, Func<TState, ChangeDetail, ChangeContext, TState>> _rules = [];
    private readonly List<string> _operationNames = [];
    private readonly Func<TState> _createInitial;

    public RuleSet(CompatibilityKey compatibility, Func<TState> createInitial)
    {
        compatibility.Validate();
        Compatibility = compatibility;
        _createInitial = createInitial;
    }

    public CompatibilityKey Compatibility { get; }

    public IReadOnlyList<string> RegisteredOperations => _operationNames;

    /// <summary>操作 1 種類に対する業務ルールを登録する。</summary>
    public RuleSet<TState> On<TDetail>(Func<TState, TDetail, ChangeContext, TState> rule)
        where TDetail : ChangeDetail
    {
        var type = typeof(TDetail);
        if (_rules.ContainsKey(type))
        {
            throw new InvalidOperationException($"操作『{type.Name}』のルールは既に登録されています。");
        }

        _rules[type] = (state, detail, context) => rule(state, (TDetail)detail, context);
        _operationNames.Add(type.Name);
        _operationNames.Sort(StringComparer.Ordinal);
        return this;
    }

    public bool Handles(Type detailType) => _rules.ContainsKey(detailType);

    public TState CreateInitial() => _createInitial();

    public TState Apply(TState state, ChangeRecord record)
    {
        if (!_rules.TryGetValue(record.Detail.GetType(), out var rule))
        {
            throw new UnknownOperationException(record.Detail.OperationName);
        }

        return rule(state, record.Detail, new ChangeContext(record));
    }
}
