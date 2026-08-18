using System.Globalization;
using System.Text;

namespace WorkMg.Core;

/// <summary>
/// 表を CSV 文字列に変換する。
/// 受け取るのは公開制御を通した後の表だけなので、非公開項目が書き出されることはない。
/// </summary>
public static class CsvWriter
{
    public static string Write(ReportTable table)
    {
        var builder = new StringBuilder();
        builder.AppendLine(string.Join(",", table.Columns.Select(Escape)));

        foreach (var row in table.Rows)
        {
            builder.AppendLine(string.Join(",", table.Columns.Select(c => Escape(Format(row[c])))));
        }

        return builder.ToString();
    }

    /// <summary>表計算ソフトで文字化けしないよう、印付きの UTF-8 で書き出す。</summary>
    public static byte[] WriteBytes(ReportTable table)
    {
        var text = Write(table);
        var preamble = Encoding.UTF8.GetPreamble();
        var body = Encoding.UTF8.GetBytes(text);
        var result = new byte[preamble.Length + body.Length];
        preamble.CopyTo(result, 0);
        body.CopyTo(result, preamble.Length);
        return result;
    }

    private static string Format(object? value) => value switch
    {
        null => string.Empty,
        decimal d => d.ToString(CultureInfo.InvariantCulture),
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTimeOffset stamp => stamp.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        bool flag => flag ? "はい" : "いいえ",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };

    private static string Escape(string value)
        => value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r')
            ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\""
            : value;
}
