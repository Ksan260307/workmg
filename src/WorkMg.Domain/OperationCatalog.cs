using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using WorkMg.Core;
using WorkMg.Domain.Modules;

namespace WorkMg.Domain;

/// <summary>操作の一覧。履歴ファイルへの書き出しと読み込みで使う名前を決める。</summary>
public static class OperationCatalog
{
    /// <summary>操作の種類。名前と一対一で対応する。</summary>
    public static readonly IReadOnlyList<(string Name, Type Type, string Area, string Label)> Entries =
    [
        // 台帳
        (nameof(RegisterDepartment), typeof(RegisterDepartment), "台帳", "部門を登録"),
        (nameof(RegisterEmployee), typeof(RegisterEmployee), "台帳", "社員を登録"),
        (nameof(RetireEmployee), typeof(RetireEmployee), "台帳", "社員を退職にする"),
        (nameof(RegisterPartner), typeof(RegisterPartner), "台帳", "取引先を登録"),
        (nameof(RegisterProduct), typeof(RegisterProduct), "台帳", "商品を登録"),
        (nameof(RegisterWarehouse), typeof(RegisterWarehouse), "台帳", "倉庫を登録"),
        (nameof(RegisterProject), typeof(RegisterProject), "台帳", "案件を登録"),
        (nameof(CloseProject), typeof(CloseProject), "台帳", "案件を終了する"),

        // 勤怠
        (nameof(ClockIn), typeof(ClockIn), "勤怠", "出勤を打刻"),
        (nameof(ClockOut), typeof(ClockOut), "勤怠", "退勤を打刻"),
        (nameof(RecordBreak), typeof(RecordBreak), "勤怠", "休憩を登録"),
        (nameof(CorrectWorkDay), typeof(CorrectWorkDay), "勤怠", "勤怠を修正"),
        (nameof(RegisterCompanyHoliday), typeof(RegisterCompanyHoliday), "勤怠", "会社休日を登録"),
        (nameof(GrantPaidLeave), typeof(GrantPaidLeave), "勤怠", "有給を付与"),
        (nameof(RequestLeave), typeof(RequestLeave), "勤怠", "休暇を申請"),
        (nameof(DecideLeave), typeof(DecideLeave), "勤怠", "休暇を承認・却下"),
        (nameof(CloseMonthlyAttendance), typeof(CloseMonthlyAttendance), "勤怠", "月次を締める"),
        (nameof(ReopenMonthlyAttendance), typeof(ReopenMonthlyAttendance), "勤怠", "締めを解除"),

        // 工数
        (nameof(LogWork), typeof(LogWork), "工数", "工数を登録"),
        (nameof(UpdateWorkLog), typeof(UpdateWorkLog), "工数", "工数を変更"),
        (nameof(DeleteWorkLog), typeof(DeleteWorkLog), "工数", "工数を取り消す"),
        (nameof(SubmitTimesheet), typeof(SubmitTimesheet), "工数", "月の工数を申請"),
        (nameof(DecideTimesheet), typeof(DecideTimesheet), "工数", "工数を承認・却下"),

        // 倉庫
        (nameof(ReceiveStock), typeof(ReceiveStock), "倉庫", "入庫"),
        (nameof(IssueStock), typeof(IssueStock), "倉庫", "出庫"),
        (nameof(ScrapStock), typeof(ScrapStock), "倉庫", "廃棄"),
        (nameof(TransferStock), typeof(TransferStock), "倉庫", "倉庫間で移動"),
        (nameof(ReserveStock), typeof(ReserveStock), "倉庫", "在庫を押さえる"),
        (nameof(ReleaseStockReservation), typeof(ReleaseStockReservation), "倉庫", "押さえた在庫を戻す"),
        (nameof(StartStockCount), typeof(StartStockCount), "倉庫", "棚卸を始める"),
        (nameof(RecordStockCountResult), typeof(RecordStockCountResult), "倉庫", "実地数量を入力"),
        (nameof(CompleteStockCount), typeof(CompleteStockCount), "倉庫", "棚卸を確定"),
        (nameof(SummarizeStockMovements), typeof(SummarizeStockMovements), "倉庫", "古い入出庫を要約にまとめる"),

        // 売上
        (nameof(CreateQuotation), typeof(CreateQuotation), "売上", "見積を作成"),
        (nameof(DecideQuotation), typeof(DecideQuotation), "売上", "見積の結果を登録"),
        (nameof(PlaceSalesOrder), typeof(PlaceSalesOrder), "売上", "受注を登録"),
        (nameof(CancelSalesOrder), typeof(CancelSalesOrder), "売上", "受注を取り消す"),
        (nameof(ShipSalesOrder), typeof(ShipSalesOrder), "売上", "出荷"),
        (nameof(IssueInvoice), typeof(IssueInvoice), "売上", "請求を発行"),
        (nameof(RecordReceipt), typeof(RecordReceipt), "売上", "入金を登録"),

        // 購買
        (nameof(PlacePurchaseOrder), typeof(PlacePurchaseOrder), "購買", "発注を登録"),
        (nameof(CancelPurchaseOrder), typeof(CancelPurchaseOrder), "購買", "発注を取り消す"),
        (nameof(ReceiveGoods), typeof(ReceiveGoods), "購買", "入荷を登録"),
        (nameof(RecordPayment), typeof(RecordPayment), "購買", "支払を登録"),

        // 経費
        (nameof(SubmitExpenseClaim), typeof(SubmitExpenseClaim), "経費", "経費を申請"),
        (nameof(DecideExpenseClaim), typeof(DecideExpenseClaim), "経費", "経費を承認・却下"),
        (nameof(SettleExpenseClaim), typeof(SettleExpenseClaim), "経費", "経費を精算"),
    ];

}

/// <summary>履歴ファイルの読み書きに使う JSON の設定。</summary>
public static class WorkMgJson
{
    /// <summary>操作の内容を、種類名つきで読み書きできるようにした設定。</summary>
    public static JsonSerializerOptions Options { get; } = Build();

    private static JsonSerializerOptions Build()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(AddOperationTypes);

        var options = new JsonSerializerOptions
        {
            WriteIndented = false,
            TypeInfoResolver = resolver,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private static void AddOperationTypes(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Type != typeof(ChangeDetail))
        {
            return;
        }

        typeInfo.PolymorphismOptions = new JsonPolymorphismOptions
        {
            TypeDiscriminatorPropertyName = "操作",
            IgnoreUnrecognizedTypeDiscriminators = false,
            UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization,
        };

        foreach (var (name, type, _, _) in OperationCatalog.Entries)
        {
            typeInfo.PolymorphismOptions.DerivedTypes.Add(new JsonDerivedType(type, name));
        }
    }
}
