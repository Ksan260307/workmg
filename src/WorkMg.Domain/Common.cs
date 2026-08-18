using System.Collections.Immutable;

namespace WorkMg.Domain;

/// <summary>金額・単価・時間の桁と丸め方をここ 1 か所に固定する。</summary>
public static class Amounts
{
    /// <summary>金額の小数桁（円）。</summary>
    public const int MoneyDecimals = 0;

    /// <summary>単価・原価の小数桁。</summary>
    public const int UnitDecimals = 4;

    /// <summary>版の鍵に載せる、数値の扱いの説明。</summary>
    public const string Handling = "10進固定桁/金額0桁・単価4桁・四捨五入";

    public static decimal Money(decimal value) => Math.Round(value, MoneyDecimals, MidpointRounding.AwayFromZero);

    public static decimal Unit(decimal value) => Math.Round(value, UnitDecimals, MidpointRounding.AwayFromZero);

    public static decimal Hours(int minutes) => Math.Round(minutes / 60m, 2, MidpointRounding.AwayFromZero);

    public static decimal Rate(decimal numerator, decimal denominator)
        => denominator == 0 ? 0m : Math.Round(numerator / denominator * 100m, 1, MidpointRounding.AwayFromZero);
}

/// <summary>伝票の進み具合。</summary>
public enum DocumentStatus
{
    下書き = 0,
    申請中 = 1,
    承認済 = 2,
    却下 = 3,
    一部完了 = 4,
    完了 = 5,
    取消 = 6,
}

/// <summary>取引先の区分。</summary>
public enum PartnerKind
{
    得意先 = 0,
    仕入先 = 1,
    両方 = 2,
}

/// <summary>在庫が動いた理由。</summary>
public enum StockMovementKind
{
    入庫 = 0,
    出庫 = 1,
    倉庫間移動出 = 2,
    倉庫間移動入 = 3,
    棚卸調整 = 4,
    返品入庫 = 5,
    廃棄出庫 = 6,
}

/// <summary>休暇の種類。</summary>
public enum LeaveKind
{
    年次有給 = 0,
    欠勤 = 1,
    特別休暇 = 2,
    振替休日 = 3,
    代休 = 4,
}

/// <summary>経費の種類。</summary>
public enum ExpenseCategory
{
    交通費 = 0,
    宿泊費 = 1,
    接待交際費 = 2,
    消耗品費 = 3,
    通信費 = 4,
    書籍研修費 = 5,
    その他 = 6,
}

/// <summary>承認のやり取り 1 件分。</summary>
public sealed record ApprovalEntry
{
    public required string ActorId { get; init; }
    public required string Action { get; init; }
    public required DateTimeOffset At { get; init; }
    public string? Comment { get; init; }
}

/// <summary>売上・仕入の明細 1 行。</summary>
public sealed record DocumentLine
{
    public required string ProductId { get; init; }
    public required decimal Quantity { get; init; }
    public required decimal UnitPrice { get; init; }
    public decimal TaxRate { get; init; } = 0.10m;

    /// <summary>処理済み数量（出荷済・入荷済）。</summary>
    public decimal CompletedQuantity { get; init; }

    /// <summary>請求済み・仕入計上済みの数量。</summary>
    public decimal InvoicedQuantity { get; init; }

    public decimal Amount => Amounts.Money(Quantity * UnitPrice);
    public decimal TaxAmount => Amounts.Money(Amount * TaxRate);
    public decimal RemainingQuantity => Quantity - CompletedQuantity;
    public decimal UninvoicedQuantity => CompletedQuantity - InvoicedQuantity;
}

/// <summary>明細の合計計算。足す順を変えても同じ値になるように、丸めは各行で確定させる。</summary>
public static class LineTotals
{
    public static decimal Subtotal(IEnumerable<DocumentLine> lines)
    {
        var total = 0m;
        foreach (var line in lines)
        {
            total += line.Amount;
        }

        return total;
    }

    public static decimal Tax(IEnumerable<DocumentLine> lines)
    {
        var total = 0m;
        foreach (var line in lines)
        {
            total += line.TaxAmount;
        }

        return total;
    }

    public static decimal Total(IEnumerable<DocumentLine> lines)
    {
        var array = lines as IReadOnlyCollection<DocumentLine> ?? lines.ToList();
        return Subtotal(array) + Tax(array);
    }
}

/// <summary>辞書を作るときの共通設定。並び順を固定して、組み立て直しの結果を安定させる。</summary>
public static class Records
{
    public static ImmutableSortedDictionary<string, T> NewMap<T>()
        => ImmutableSortedDictionary.Create<string, T>(StringComparer.Ordinal);

    public static string Key(params string[] parts) => string.Join("|", parts);
}
