using System.Collections.Immutable;

namespace WorkMg.Core;

/// <summary>
/// 画面の見せ方だけを決める設定。
///
/// これらは業務の結果に一切影響しない。
/// <see cref="ChangeRecord"/> に含めていないため、業務ルールへ渡る経路が構造上存在しない。
/// 並び順・ページ・表示件数を変えても、集計結果や在庫数が変わることはない。
/// </summary>
public sealed record DisplayOptions
{
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 50;
    public string? SortBy { get; init; }
    public bool Descending { get; init; }

    /// <summary>絞り込み文字列（表示上の絞り込みのみ）。</summary>
    public string? Keyword { get; init; }

    public static DisplayOptions Default => new();

    /// <summary>表に並び替え・絞り込み・ページ送りを適用する。件数だけが変わり、値は変わらない。</summary>
    public ReportTable Apply(ReportTable table)
    {
        IEnumerable<ReportRow> rows = table.Rows;

        if (!string.IsNullOrWhiteSpace(Keyword))
        {
            var keyword = Keyword.Trim();
            rows = rows.Where(r => r.Values.Any(v =>
                v.Value?.ToString()?.Contains(keyword, StringComparison.OrdinalIgnoreCase) == true));
        }

        if (!string.IsNullOrWhiteSpace(SortBy) && table.Columns.Contains(SortBy))
        {
            var key = SortBy;
            rows = Descending
                ? rows.OrderByDescending(r => r[key], SortValueComparer.Instance)
                : rows.OrderBy(r => r[key], SortValueComparer.Instance);
        }

        var filtered = rows.ToImmutableArray();
        var page = Page < 1 ? 1 : Page;
        var size = PageSize < 1 ? 1 : PageSize;
        var paged = filtered.Skip((page - 1) * size).Take(size).ToImmutableArray();

        return table with { Rows = paged, TotalCount = filtered.Length };
    }

    private sealed class SortValueComparer : IComparer<object?>
    {
        public static readonly SortValueComparer Instance = new();

        public int Compare(object? x, object? y) => (x, y) switch
        {
            (null, null) => 0,
            (null, _) => -1,
            (_, null) => 1,
            (decimal a, decimal b) => a.CompareTo(b),
            (IComparable a, IComparable b) when a.GetType() == b.GetType() => a.CompareTo(b),
            _ => string.CompareOrdinal(x.ToString(), y.ToString()),
        };
    }
}
