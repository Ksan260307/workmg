using System.Collections.Immutable;
using System.Text.Json;
using WorkMg.Application;
using WorkMg.Core;
using WorkMg.Domain;
using WorkMg.Infrastructure;

namespace WorkMg.Api;

/// <summary>保管先の組み立て。設定でファイル保存とメモリ保存を切り替える。</summary>
public static class AppStorage
{
    public static BusinessService Create(IConfiguration configuration)
    {
        var rules = BusinessRules.Create();
        var now = DateTimeOffset.Now;
        var audit = AuditInfo.Create(
            typeof(AppStorage).Assembly.GetName().Version?.ToString() ?? "1.0.0", now);

        var mode = configuration["保存方式"] ?? Environment.GetEnvironmentVariable("WORKMG_STORAGE") ?? "ファイル";
        var seed = (configuration["初期データ"] ?? Environment.GetEnvironmentVariable("WORKMG_SEED") ?? "あり")
            is "あり" or "true" or "1";

        BusinessService service;
        if (string.Equals(mode, "メモリ", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mode, "memory", StringComparison.OrdinalIgnoreCase))
        {
            service = BusinessService.CreateInMemory(now);
        }
        else
        {
            var path = configuration["履歴ファイル"]
                       ?? Environment.GetEnvironmentVariable("WORKMG_HISTORY")
                       ?? System.IO.Path.Combine(AppContext.BaseDirectory, "data", "履歴.jsonl");

            var store = FileRecordStore.OpenOrCreate(path, rules.Compatibility, audit);
            try
            {
                var engine = RecordEngine<BusinessState>.Open(
                    rules, store, new InMemorySnapshotStore<BusinessState>(100));
                service = new BusinessService(engine, rules);
            }
            catch
            {
                // 版が合わないなどで開けなかった場合は、ファイルを掴んだままにしない。
                store.Dispose();
                throw;
            }
        }

        if (seed && service.LastSequence == 0)
        {
            SampleData.Seed(service);
        }

        return service;
    }
}

/// <summary>要求から利用者と役割を読み取る。</summary>
public static class ViewerFactory
{
    public const string UserHeader = "X-User-Id";
    public const string RolesHeader = "X-Roles";

    public static Viewer From(HttpRequest request)
    {
        var userId = request.Query["利用者"].FirstOrDefault()
                     ?? request.Headers[UserHeader].FirstOrDefault()
                     ?? "admin";

        var roleText = request.Query["役割"].FirstOrDefault()
                       ?? request.Headers[RolesHeader].FirstOrDefault()
                       ?? AccessPolicies.Manager;

        var roles = roleText
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return new Viewer
        {
            UserId = userId,
            Roles = roles.Length == 0 ? [AccessPolicies.Member] : [.. roles],
        };
    }
}

/// <summary>要求の絞り込み条件と表示設定を読み取る。</summary>
public static class RequestReader
{
    /// <summary>表示の見せ方だけを決める項目。業務の絞り込みとは分けて扱う。</summary>
    private static readonly string[] DisplayKeys =
        ["ページ", "件数", "並び", "降順", "検索", "利用者", "役割"];

    public static IReadOnlyDictionary<string, string> Parameters(HttpRequest request)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in request.Query)
        {
            if (DisplayKeys.Contains(pair.Key, StringComparer.Ordinal))
            {
                continue;
            }

            var value = pair.Value.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(value))
            {
                result[pair.Key] = value;
            }
        }

        return result;
    }

    public static DisplayOptions Display(HttpRequest request) => new()
    {
        Page = int.TryParse(request.Query["ページ"], out var page) ? page : 1,
        PageSize = int.TryParse(request.Query["件数"], out var size) ? Math.Clamp(size, 1, 1000) : 50,
        SortBy = request.Query["並び"].FirstOrDefault(),
        Descending = string.Equals(request.Query["降順"], "true", StringComparison.OrdinalIgnoreCase),
        Keyword = request.Query["検索"].FirstOrDefault(),
    };
}

/// <summary>操作の受付本文。</summary>
public sealed record OperationRequest
{
    /// <summary>操作の中身。「操作」の項目で種類を指定する。</summary>
    public required JsonElement 内容 { get; init; }

    public string? 実行者 { get; init; }
    public DateTimeOffset? 日時 { get; init; }
    public string? 備考 { get; init; }
    public Dictionary<string, string>? 外部値 { get; init; }

    public ChangeDetail ToDetail()
    {
        try
        {
            return 内容.Deserialize<ChangeDetail>(WorkMgJson.Options)
                   ?? throw new BusinessRuleException("操作の内容が空です。");
        }
        catch (JsonException error)
        {
            throw new BusinessRuleException($"操作の内容を読み取れません: {error.Message}");
        }
        catch (NotSupportedException error)
        {
            throw new BusinessRuleException($"操作の内容を読み取れません: {error.Message}");
        }
    }
}

/// <summary>試算の依頼本文。</summary>
public sealed record TrialRequest
{
    public required List<OperationRequest> 操作一覧 { get; init; }
    public DateTimeOffset? 日時 { get; init; }
}

/// <summary>画面へ返す表の形。</summary>
public sealed record TableResponse
{
    public required string 区分 { get; init; }
    public required ImmutableArray<string> 列 { get; init; }
    public required IReadOnlyList<IReadOnlyDictionary<string, object?>> 行 { get; init; }
    public required int 総件数 { get; init; }

    public static TableResponse From(ReportTable table) => new()
    {
        区分 = table.Area,
        列 = table.Columns,
        行 = table.Rows.Select(r => (IReadOnlyDictionary<string, object?>)r.Values).ToList(),
        総件数 = table.TotalCount,
    };
}

/// <summary>試算した結果の主な数値。</summary>
public static class TrialSummary
{
    public static object Of(BusinessState state) => new
    {
        受注件数 = state.SalesOrders.Count,
        請求件数 = state.Invoices.Count,
        売掛残 = state.Invoices.Values.Sum(i => i.OutstandingAmount),
        在庫金額 = state.StockBalances.Values.Sum(b => b.Amount),
        買掛残 = state.PurchaseOrders.Values.Sum(o => o.OutstandingAmount),
    };
}
