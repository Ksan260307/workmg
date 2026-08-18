using WorkMg.Core;
using WorkMg.Domain.Modules;

namespace WorkMg.Domain;

/// <summary>
/// 業務ルール一式のまとめ役。
///
/// ここで登録したルールだけが状態を変えられる。
/// どのルールも「今の状態」と「記録 1 件」だけを見て次の状態を返す関数として書いてあり、
/// 実行中の現在時刻・乱数・ファイル・画面には触れない。
/// そのため、同じ履歴からは何度でも同じ結果が得られる。
/// </summary>
public static class BusinessRules
{
    /// <summary>項目構成の版。</summary>
    public const string FormatVersion = "1.0";

    /// <summary>業務ルールの版。</summary>
    public const string RuleVersion = "1.0";

    /// <summary>集計・単価計算の方式の版。</summary>
    public const string CalculationVersion = "1.0";

    /// <summary>
    /// 現在の版の鍵。
    /// 金額計算は 10 進数の固定桁で行い誤差が出ないため、
    /// 別の環境で組み立て直しても同じ結果になる。よって実装の識別子は鍵に含めない。
    /// </summary>
    public static CompatibilityKey CurrentKey => CompatibilityKey.Exact(
        FormatVersion, RuleVersion, CalculationVersion, Amounts.Handling);

    /// <summary>すべての業務ルールを登録した一式を作る。</summary>
    public static IRuleSet<BusinessState> Create()
    {
        var rules = new RuleSet<BusinessState>(CurrentKey, () => BusinessState.Empty);

        MasterRules.Register(rules);
        AttendanceRules.Register(rules);
        TimesheetRules.Register(rules);
        InventoryRules.Register(rules);
        SalesRules.Register(rules);
        PurchasingRules.Register(rules);
        ExpenseRules.Register(rules);

        return new OperationCountingRules(rules);
    }

    /// <summary>
    /// 受け付けた操作の件数を数える上乗せ部分。
    /// 件数は取り消しでも減らない値として扱う。
    /// </summary>
    private sealed class OperationCountingRules(IRuleSet<BusinessState> inner) : IRuleSet<BusinessState>
    {
        public CompatibilityKey Compatibility => inner.Compatibility;

        public IReadOnlyList<string> RegisteredOperations => inner.RegisteredOperations;

        public BusinessState CreateInitial() => inner.CreateInitial();

        public bool Handles(Type detailType) => inner.Handles(detailType);

        public BusinessState Apply(BusinessState state, ChangeRecord record)
        {
            var next = inner.Apply(state, record);
            return next with { Totals = next.Totals.CountOperation() };
        }
    }
}
