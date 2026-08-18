using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using WorkMg.Api;
using WorkMg.Application;
using WorkMg.Core;
using WorkMg.Domain;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.TypeInfoResolver = WorkMgJson.Options.TypeInfoResolver;
    options.SerializerOptions.Encoder = WorkMgJson.Options.Encoder;
    foreach (var converter in WorkMgJson.Options.Converters)
    {
        options.SerializerOptions.Converters.Add(converter);
    }
});

builder.Services.AddSingleton(AppStorage.Create(builder.Configuration));

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

// 業務ルールに弾かれた入力は 400 で返し、それ以外は 500 にする。
app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (BusinessRuleException error)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new { エラー = error.Message });
    }
    catch (JsonException error)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new { エラー = $"入力の形式が正しくありません: {error.Message}" });
    }
    catch (IncompatibleHistoryException error)
    {
        context.Response.StatusCode = StatusCodes.Status409Conflict;
        await context.Response.WriteAsJsonAsync(new { エラー = error.Message });
    }
});

// ---------- 操作 ----------

app.MapGet("/api/操作定義", () => OperationSchemas.All);

app.MapPost("/api/操作", (BusinessService service, HttpRequest request, OperationRequest body) =>
{
    var detail = body.ToDetail();
    var viewer = ViewerFactory.From(request);
    var actor = string.IsNullOrWhiteSpace(body.実行者) ? viewer.UserId : body.実行者;
    var at = body.日時 ?? DateTimeOffset.Now;

    var record = service.Submit(detail, at, actor, body.備考, body.外部値);

    return Results.Ok(new
    {
        通し番号 = record.Sequence,
        操作 = record.Detail.OperationName,
        日時 = record.OccurredAt,
        実行者 = record.ActorId,
    });
});

// ---------- 一覧・集計 ----------

app.MapGet("/api/表定義", (BusinessService service, HttpRequest request) =>
    service.AvailableReports(ViewerFactory.From(request))
        .Select(r => new { 名前 = r.Name, 区分 = r.Area, 表題 = r.Title, 絞り込み = r.Parameters }));

app.MapGet("/api/表/{name}", (BusinessService service, HttpRequest request, string name) =>
{
    var viewer = ViewerFactory.From(request);
    var table = service.Report(name, viewer, RequestReader.Parameters(request), RequestReader.Display(request));
    return Results.Ok(TableResponse.From(table));
});

app.MapGet("/api/表/{name}/csv", (BusinessService service, HttpRequest request, string name) =>
{
    var viewer = ViewerFactory.From(request);
    var csv = service.ExportCsv(name, viewer, RequestReader.Parameters(request));
    var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
    return Results.File(bytes, "text/csv; charset=utf-8", $"{name}.csv");
});

// ---------- 履歴・点検 ----------

app.MapGet("/api/履歴", (BusinessService service, [FromQuery] long? 開始, [FromQuery] int? 件数) =>
    service.History.ReadFrom(開始 ?? 0)
        .Take(Math.Clamp(件数 ?? 100, 1, 1000))
        .Select(r => new
        {
            通し番号 = r.Sequence,
            日時 = r.OccurredAt,
            実行者 = r.ActorId,
            操作 = r.Detail.OperationName,
            内容 = r.Detail,
            備考 = r.Note,
        }));

app.MapGet("/api/点検", (BusinessService service) =>
{
    var report = service.CheckIntegrity();
    return new
    {
        記録件数 = report.RecordCount,
        最終通し番号 = report.LastSequence,
        版 = report.Compatibility,
        いまの状態の指紋 = report.CurrentFingerprint,
        組み立て直した指紋 = report.RebuiltFingerprint,
        保存点を使った指紋 = report.SnapshotFingerprint,
        一致 = report.AllGood,
        説明 = report.Describe(),
    };
});

app.MapGet("/api/状態", (BusinessService service, [FromQuery] long? 時点)
    => service.StateAt(時点 ?? service.LastSequence));

// ---------- 試算 ----------

app.MapPost("/api/試算", (BusinessService service, HttpRequest request, TrialRequest body) =>
{
    var viewer = ViewerFactory.From(request);
    var details = body.操作一覧.Select(o => o.ToDetail()).ToList();
    var at = body.日時 ?? DateTimeOffset.Now;

    var before = StateFingerprint.Of(service.State);
    var result = service.Trial(details, at, viewer.UserId);
    var after = StateFingerprint.Of(service.State);

    return Results.Ok(new
    {
        試した件数 = result.AppliedCount,
        上限に達した = result.BudgetReached,
        持ち越し件数 = result.Carried.Count,
        本番の状態は変わっていない = string.Equals(before, after, StringComparison.Ordinal),
        試算後の主な数値 = TrialSummary.Of(result.State),
    });
});

// ---------- その他 ----------

app.MapGet("/api/役割", () => AccessPolicies.AllRoles);

app.MapGet("/api/情報", (BusinessService service) => new
{
    版 = service.Compatibility.Describe(),
    記録件数 = service.History.ReadAll().Count,
    操作の種類数 = OperationSchemas.All.Count,
    一覧の種類数 = ReportCatalog.All.Count,
});

app.Run();

/// <summary>試験から起動できるようにするための型。</summary>
public partial class Program;
