using System.Collections.Immutable;

namespace WorkMg.Core;

/// <summary>
/// 1 件の操作内容を表す値の基底。業務ごとに派生させる。
/// 値だけを持ち、処理は持たない。
/// </summary>
public abstract record ChangeDetail
{
    /// <summary>
    /// 操作の名前。既定はクラス名。
    /// 履歴ファイルには種類を表す項目が別に書かれるので、これ自体は書き出さない。
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public virtual string OperationName => GetType().Name;
}

/// <summary>
/// 履歴に追記される 1 件の変更記録。
/// システムの状態は、この記録の並びだけから組み立て直せる。
/// </summary>
public sealed record ChangeRecord
{
    /// <summary>履歴上の通し番号。1 から始まり、欠番なく増える。</summary>
    public required long Sequence { get; init; }

    /// <summary>
    /// 記録した時点で確定させた基準日時。
    /// 業務ルールはこの値だけを見て、実行中の現在時刻を参照しない。
    /// </summary>
    public required DateTimeOffset OccurredAt { get; init; }

    /// <summary>操作した利用者の識別子。</summary>
    public required string ActorId { get; init; }

    /// <summary>操作の内容。</summary>
    public required ChangeDetail Detail { get; init; }

    /// <summary>
    /// 外部から取り込んだ値（為替レート、外部システムの通知値など）。
    /// 記録した時点で値を固定するので、後から組み立て直しても同じ結果になる。
    /// </summary>
    public ImmutableSortedDictionary<string, string> ExternalValues { get; init; }
        = ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal);

    /// <summary>備考。</summary>
    public string? Note { get; init; }
}

/// <summary>
/// 業務ルールへ渡す、記録 1 件分の付帯情報。
/// ここに無い情報（実行中の現在時刻、乱数、環境変数など）をルールが使ってはいけない。
/// </summary>
public readonly record struct ChangeContext
{
    public ChangeContext(ChangeRecord record)
    {
        Sequence = record.Sequence;
        OccurredAt = record.OccurredAt;
        ActorId = record.ActorId;
        ExternalValues = record.ExternalValues;
        Note = record.Note;
    }

    public long Sequence { get; }
    public DateTimeOffset OccurredAt { get; }
    public string ActorId { get; }
    public ImmutableSortedDictionary<string, string> ExternalValues { get; }
    public string? Note { get; }

    /// <summary>記録の基準日（日付部分のみ）。</summary>
    public DateOnly Date => DateOnly.FromDateTime(OccurredAt.DateTime);

    /// <summary>
    /// 伝票番号などを自動採番する。通し番号から作るので、
    /// 何度組み立て直しても同じ番号になる。
    /// </summary>
    public string NewId(string prefix) => $"{prefix}-{Sequence:D8}";

    /// <summary>外部から取り込んだ値を取り出す。</summary>
    public string? External(string key)
        => ExternalValues.TryGetValue(key, out var v) ? v : null;

    /// <summary>外部から取り込んだ数値を取り出す。</summary>
    public decimal ExternalNumber(string key, decimal fallback)
        => External(key) is { } s && decimal.TryParse(s, System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;
}
