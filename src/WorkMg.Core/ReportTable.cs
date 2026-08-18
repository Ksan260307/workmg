using System.Collections.Immutable;

namespace WorkMg.Core;

/// <summary>
/// 画面表示・書き出しの共通の器。
/// 読み取り結果はすべてこの形で返し、公開制御（<see cref="AccessPolicy"/>）を
/// 必ずここ 1 か所で通すことで、画面からもファイル書き出しからも
/// 非公開項目が出ていかないようにする。
/// </summary>
public sealed record ReportTable
{
    public required string Area { get; init; }
    public required ImmutableArray<string> Columns { get; init; }
    public required ImmutableArray<ReportRow> Rows { get; init; }

    /// <summary>絞り込み前の総件数（ページ送りの表示に使う）。</summary>
    public int TotalCount { get; init; }

    public static ReportTable Empty(string area) => new()
    {
        Area = area,
        Columns = [],
        Rows = [],
        TotalCount = 0,
    };

    public static ReportTable Create(string area, IEnumerable<string> columns, IEnumerable<ReportRow> rows)
    {
        var rowArray = rows.ToImmutableArray();
        return new ReportTable
        {
            Area = area,
            Columns = columns.ToImmutableArray(),
            Rows = rowArray,
            TotalCount = rowArray.Length,
        };
    }
}

/// <summary>表の 1 行。</summary>
public sealed record ReportRow
{
    public required ImmutableSortedDictionary<string, object?> Values { get; init; }

    public static ReportRow From(IEnumerable<KeyValuePair<string, object?>> values) => new()
    {
        Values = ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal, values),
    };

    public static ReportRow Of(params (string Key, object? Value)[] values)
        => From(values.Select(v => new KeyValuePair<string, object?>(v.Key, v.Value)));

    public object? this[string key] => Values.TryGetValue(key, out var v) ? v : null;

    public string Text(string key) => this[key]?.ToString() ?? string.Empty;

    public decimal Number(string key) => this[key] switch
    {
        decimal d => d,
        int i => i,
        long l => l,
        double db => (decimal)db,
        _ => 0m,
    };
}
