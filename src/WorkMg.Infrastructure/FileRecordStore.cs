using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using WorkMg.Core;
using WorkMg.Domain;

namespace WorkMg.Infrastructure;

/// <summary>
/// 変更記録をテキストファイルに追記していく保管庫。
///
/// 1 行目に版の情報、2 行目以降に記録を 1 件 1 行で書く。
/// 追記しかしないので、過去の行が書き換わることはない。
/// 状態そのものは保存しない。開くたびにこのファイルから組み立て直す。
/// </summary>
public sealed class FileRecordStore : IRecordStore, IDisposable
{
    private readonly string _path;
    private readonly List<ChangeRecord> _records;
    private readonly StreamWriter _writer;

    private FileRecordStore(string path, LogHeader header, List<ChangeRecord> records, StreamWriter writer)
    {
        _path = path;
        _records = records;
        _writer = writer;
        Header = header;
    }

    public LogHeader Header { get; }

    public string Path => _path;

    public long LastSequence => _records.Count == 0 ? 0 : _records[^1].Sequence;

    /// <summary>ファイルを開く。無ければ版の情報を書いて新しく作る。</summary>
    public static FileRecordStore OpenOrCreate(string path, CompatibilityKey compatibility, AuditInfo audit)
    {
        compatibility.Validate();

        var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        LogHeader header;
        var records = new List<ChangeRecord>();

        if (File.Exists(path) && new FileInfo(path).Length > 0)
        {
            var lines = File.ReadAllLines(path, Encoding.UTF8);
            header = JsonSerializer.Deserialize<StoredHeader>(lines[0], WorkMgJson.Options)?.ToHeader()
                     ?? throw new InvalidOperationException($"履歴ファイル {path} の 1 行目を読み取れません。");

            for (var i = 1; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i]))
                {
                    continue;
                }

                var record = JsonSerializer.Deserialize<ChangeRecord>(lines[i], WorkMgJson.Options)
                             ?? throw new InvalidOperationException($"履歴ファイル {path} の {i + 1} 行目を読み取れません。");

                records.Add(Normalize(record));
            }

            for (var i = 0; i < records.Count; i++)
            {
                if (records[i].Sequence != i + 1)
                {
                    throw new InvalidOperationException(
                        $"履歴ファイル {path} の通し番号が飛んでいます（{i + 1} 件目が {records[i].Sequence}）。");
                }
            }
        }
        else
        {
            header = new LogHeader { Compatibility = compatibility, Audit = audit };
            File.WriteAllText(
                path,
                JsonSerializer.Serialize(StoredHeader.From(header), WorkMgJson.Options) + Environment.NewLine,
                new UTF8Encoding(false));
        }

        var writer = new StreamWriter(
            new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read),
            new UTF8Encoding(false))
        {
            AutoFlush = true,
        };

        return new FileRecordStore(path, header, records, writer);
    }

    public void Append(ChangeRecord record)
    {
        var expected = LastSequence + 1;
        if (record.Sequence != expected)
        {
            throw new InvalidOperationException(
                $"通し番号が飛んでいます。期待値 {expected} に対して {record.Sequence} が渡されました。");
        }

        _writer.WriteLine(JsonSerializer.Serialize(record, WorkMgJson.Options));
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

    public void Dispose() => _writer.Dispose();

    /// <summary>読み込んだ記録の並び順を、書き出したときと同じ基準にそろえる。</summary>
    private static ChangeRecord Normalize(ChangeRecord record)
        => record with
        {
            ExternalValues = ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal, record.ExternalValues),
        };

    /// <summary>ファイル 1 行目に書く版の情報。</summary>
    private sealed record StoredHeader
    {
        public required CompatibilityKey 互換キー { get; init; }
        public required AuditInfo 付帯情報 { get; init; }

        public static StoredHeader From(LogHeader header)
            => new() { 互換キー = header.Compatibility, 付帯情報 = header.Audit };

        public LogHeader ToHeader() => new() { Compatibility = 互換キー, Audit = 付帯情報 };
    }
}
