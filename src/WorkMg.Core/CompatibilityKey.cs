namespace WorkMg.Core;

/// <summary>
/// 履歴を組み立て直したときに同じ結果になるかを左右する要素をまとめた鍵。
/// 記録側と読み込み側でこの鍵が一致しない履歴は、読み込みを拒否する。
/// </summary>
public sealed record CompatibilityKey
{
    /// <summary>
    /// 既定の作り方は <see cref="Exact"/> か <see cref="ImplementationBound"/> を使うこと。
    /// この形はファイルからの読み込み用に開けてあり、読み込んだ値は <see cref="Validate"/> で検査する。
    /// </summary>
    public CompatibilityKey() { }

    /// <summary>項目構成（様式）の版。項目を増減したら上げる。</summary>
    public required string FormatVersion { get; init; }

    /// <summary>業務ルールの版。計算や判定を変えたら上げる。</summary>
    public required string RuleVersion { get; init; }

    /// <summary>集計・単価計算などの方式の版。</summary>
    public required string CalculationVersion { get; init; }

    /// <summary>数値の扱い（桁数・丸め方法）。丸めを変えたら金額が変わるため鍵に含める。</summary>
    public required string NumberHandling { get; init; }

    /// <summary>
    /// この構成が「別の実装で読み込んでも 1 円まで同じ結果になる」ことを保証するか。
    /// </summary>
    public required bool GuaranteesIdenticalResults { get; init; }

    /// <summary>
    /// 実装の識別子。同じ結果を保証しない構成でのみ設定し、一致検査の対象にする。
    /// 保証する構成では設定しない（設定すると別実装での読み込みができなくなるため）。
    /// </summary>
    public string? ImplementationId { get; init; }

    /// <summary>
    /// 誤差の出ない計算（10 進数の固定桁計算）だけを使う構成の鍵を作る。
    /// 別の実装で組み立て直しても同じ結果になるので、実装の識別子は含めない。
    /// </summary>
    public static CompatibilityKey Exact(
        string formatVersion, string ruleVersion, string calculationVersion, string numberHandling)
        => new()
        {
            FormatVersion = Require(formatVersion, nameof(formatVersion)),
            RuleVersion = Require(ruleVersion, nameof(ruleVersion)),
            CalculationVersion = Require(calculationVersion, nameof(calculationVersion)),
            NumberHandling = Require(numberHandling, nameof(numberHandling)),
            GuaranteesIdenticalResults = true,
            ImplementationId = null,
        };

    /// <summary>
    /// 誤差の出る計算を含む構成の鍵を作る。
    /// 同じ実装でしか同じ結果を再現できないため、実装の識別子を必ず含める。
    /// </summary>
    public static CompatibilityKey ImplementationBound(
        string formatVersion, string ruleVersion, string calculationVersion, string numberHandling,
        string implementationId)
        => new()
        {
            FormatVersion = Require(formatVersion, nameof(formatVersion)),
            RuleVersion = Require(ruleVersion, nameof(ruleVersion)),
            CalculationVersion = Require(calculationVersion, nameof(calculationVersion)),
            NumberHandling = Require(numberHandling, nameof(numberHandling)),
            GuaranteesIdenticalResults = false,
            ImplementationId = Require(implementationId, nameof(implementationId)),
        };

    /// <summary>鍵の組み合わせが規約どおりかを検査する。</summary>
    public void Validate()
    {
        if (GuaranteesIdenticalResults && ImplementationId is not null)
        {
            throw new InvalidOperationException(
                "同じ結果を保証する構成では、実装の識別子を鍵に含めてはいけません。" +
                "含めると別の実装で作られた履歴を読み込めなくなります。");
        }

        if (!GuaranteesIdenticalResults && string.IsNullOrWhiteSpace(ImplementationId))
        {
            throw new InvalidOperationException(
                "同じ結果を保証しない構成では、実装の識別子を鍵に含めなければなりません。" +
                "含めないと、再現できない履歴を黙って読み込んでしまいます。");
        }
    }

    public string Describe()
        => $"様式{FormatVersion}/ルール{RuleVersion}/計算{CalculationVersion}/数値{NumberHandling}"
           + (ImplementationId is null ? "" : $"/実装{ImplementationId}");

    private static string Require(string value, string name)
        => string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException($"{name} は必須です。", name)
            : value;
}

/// <summary>
/// 履歴に一緒に残すが、一致検査には使わない付帯情報。
/// 監査や障害調査のために記録する。
/// </summary>
public sealed record AuditInfo
{
    public string ApplicationVersion { get; init; } = "0.0.0";
    public string HostName { get; init; } = "unknown";
    public string OperatingSystem { get; init; } = "unknown";
    public string ImplementationName { get; init; } = "unknown";
    public DateTimeOffset CreatedAt { get; init; }

    public static AuditInfo Create(string applicationVersion, DateTimeOffset createdAt)
        => new()
        {
            ApplicationVersion = applicationVersion,
            HostName = Environment.MachineName,
            OperatingSystem = Environment.OSVersion.ToString(),
            ImplementationName = ".NET",
            CreatedAt = createdAt,
        };
}
