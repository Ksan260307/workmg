using System.Collections.Immutable;
using System.Reflection;
using WorkMg.Domain;
using WorkMg.Domain.Modules;

namespace WorkMg.Application;

/// <summary>入力欄 1 つ分の説明。画面はこれを見て入力欄を組み立てる。</summary>
public sealed record FieldSchema
{
    public required string Name { get; init; }
    public required string Label { get; init; }

    /// <summary>入力欄の種類（文字列・整数・数値・日付・時刻・真偽・選択・明細）。</summary>
    public required string Kind { get; init; }

    public bool Required { get; init; }

    /// <summary>選択肢（種類が「選択」のとき）。</summary>
    public ImmutableArray<string> Options { get; init; } = [];

    /// <summary>明細の中身（種類が「明細」のとき）。</summary>
    public ImmutableArray<FieldSchema> Children { get; init; } = [];
}

/// <summary>操作 1 種類分の説明。</summary>
public sealed record OperationSchema
{
    public required string Name { get; init; }
    public required string Area { get; init; }
    public required string Label { get; init; }
    public required ImmutableArray<FieldSchema> Fields { get; init; }
}

/// <summary>
/// 操作の入力欄を、操作の定義そのものから組み立てる。
/// 操作を増やしても画面側を書き足さなくてよいように、ここで一括して説明を作る。
/// </summary>
public static class OperationSchemas
{
    /// <summary>項目名を日本語の見出しにする。</summary>
    public static string LabelOf(string name) => Labels.TryGetValue(name, out var label) ? label : name;

    private static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal)
    {
        ["Id"] = "コード",
        ["Name"] = "名称",
        ["ParentId"] = "上位部門コード",
        ["EmployeeId"] = "社員コード",
        ["DepartmentId"] = "部門コード",
        ["PartnerId"] = "取引先コード",
        ["ProductId"] = "商品コード",
        ["WarehouseId"] = "倉庫コード",
        ["ProjectId"] = "案件コード",
        ["FromWarehouseId"] = "移動元の倉庫コード",
        ["ToWarehouseId"] = "移動先の倉庫コード",
        ["SalesOrderId"] = "受注番号",
        ["PurchaseOrderId"] = "発注番号",
        ["QuotationId"] = "見積番号",
        ["InvoiceId"] = "請求番号",
        ["ExpenseClaimId"] = "経費申請番号",
        ["LeaveRequestId"] = "休暇申請番号",
        ["WorkLogId"] = "工数番号",
        ["StockCountId"] = "棚卸番号",
        ["Date"] = "日付",
        ["Time"] = "時刻",
        ["From"] = "開始日",
        ["To"] = "終了日",
        ["Start"] = "出勤時刻",
        ["End"] = "退勤時刻",
        ["StartDate"] = "開始日",
        ["EndDate"] = "終了日",
        ["StartTime"] = "始業時刻",
        ["EndTime"] = "終業時刻",
        ["OrderDate"] = "伝票日付",
        ["DueDate"] = "納期",
        ["ValidUntil"] = "有効期限",
        ["HireDate"] = "入社日",
        ["RetireDate"] = "退職日",
        ["Before"] = "この日より前をまとめる",
        ["Month"] = "対象月（例 2026-04）",
        ["FiscalYear"] = "年度",
        ["Days"] = "日数",
        ["Minutes"] = "分",
        ["BreakMinutes"] = "休憩（分）",
        ["StandardBreakMinutes"] = "所定休憩（分）",
        ["StandardWorkMinutes"] = "所定労働（分）",
        ["Quantity"] = "数量",
        ["ActualQuantity"] = "実地数量",
        ["UnitPrice"] = "単価（空欄なら台帳の単価）",
        ["UnitCost"] = "原価単価",
        ["Amount"] = "金額",
        ["HourlyCost"] = "時間あたり原価",
        ["SalesPrice"] = "販売単価",
        ["PurchasePrice"] = "仕入単価",
        ["TaxRate"] = "税率（0.1 で 10%）",
        ["SafetyStock"] = "安全在庫",
        ["CreditLimit"] = "与信限度額（0 で無制限）",
        ["ClosingDay"] = "締め日",
        ["PaymentTermDays"] = "支払サイト（日）",
        ["BudgetAmount"] = "予算金額",
        ["BudgetHours"] = "予定工数（時間）",
        ["Unit"] = "単位",
        ["Kind"] = "区分",
        ["Category"] = "科目",
        ["Lines"] = "明細",
        ["TaskName"] = "作業内容",
        ["Billable"] = "請求対象",
        ["Reason"] = "理由",
        ["Comment"] = "コメント",
        ["Note"] = "備考",
        ["Approve"] = "承認する",
        ["Accepted"] = "受注にする",
        ["NextDay"] = "翌日に退勤した",
        ["EndNextDay"] = "翌日に退勤した",
        ["Method"] = "方法",
        ["Reference"] = "関連伝票",
        ["Roles"] = "役割（カンマ区切り）",
        ["HasReceipt"] = "領収書あり",
    };

    public static IReadOnlyList<OperationSchema> All { get; } = Build();

    private static readonly Dictionary<string, OperationSchema> ByName =
        All.ToDictionary(s => s.Name, StringComparer.Ordinal);

    public static OperationSchema Find(string name)
        => ByName.TryGetValue(name, out var schema)
            ? schema
            : throw new WorkMg.Core.BusinessRuleException($"操作『{name}』は登録されていません。");

    private static List<OperationSchema> Build()
        => OperationCatalog.Entries
            .Select(entry => new OperationSchema
            {
                Name = entry.Name,
                Area = entry.Area,
                Label = entry.Label,
                Fields = FieldsOf(entry.Type),
            })
            .ToList();

    private static ImmutableArray<FieldSchema> FieldsOf(Type type)
        => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.Name != nameof(WorkMg.Core.ChangeDetail.OperationName))
            .Select(Describe)
            .ToImmutableArray();

    private static FieldSchema Describe(PropertyInfo property)
    {
        var type = property.PropertyType;
        var required = property.GetCustomAttributes()
            .Any(a => a.GetType().Name == "RequiredMemberAttribute");

        var underlying = Nullable.GetUnderlyingType(type);
        if (underlying is not null)
        {
            type = underlying;
            required = false;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
        {
            var element = type.GetGenericArguments()[0];
            if (element == typeof(string))
            {
                return Field(property.Name, "文字列リスト", required);
            }

            return Field(property.Name, "明細", required) with { Children = FieldsOfElement(element) };
        }

        if (type.IsEnum)
        {
            return Field(property.Name, "選択", required) with
            {
                Options = [.. Enum.GetNames(type)],
            };
        }

        var kind = type switch
        {
            _ when type == typeof(string) => "文字列",
            _ when type == typeof(int) || type == typeof(long) => "整数",
            _ when type == typeof(decimal) || type == typeof(double) => "数値",
            _ when type == typeof(bool) => "真偽",
            _ when type == typeof(DateOnly) => "日付",
            _ when type == typeof(TimeOnly) => "時刻",
            _ when type == typeof(DateTimeOffset) => "日時",
            _ => "文字列",
        };

        return Field(property.Name, kind, required);
    }

    private static ImmutableArray<FieldSchema> FieldsOfElement(Type element)
        => element.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite)
            .Select(Describe)
            .ToImmutableArray();

    private static FieldSchema Field(string name, string kind, bool required) => new()
    {
        Name = name,
        Label = LabelOf(name),
        Kind = kind,
        Required = required,
    };

}
