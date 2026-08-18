using WorkMg.Core;

namespace WorkMg.Application;

/// <summary>
/// 役割ごとに、どの一覧のどの項目まで見せるかの既定設定。
///
/// 許可していない項目は見せない（既定は非公開）。
/// 画面もファイル書き出しも同じ設定を通るので、片方だけ漏れることはない。
/// </summary>
public static class AccessPolicies
{
    public const string Manager = AccessPolicy.AdministratorRole;
    public const string Executive = "経営";
    public const string Sales = "営業";
    public const string Purchasing = "購買担当";
    public const string Warehouse = "倉庫担当";
    public const string HumanResources = "人事";
    public const string Accounting = "経理";
    public const string Member = "一般";

    public static IReadOnlyList<string> AllRoles { get; } =
        [Manager, Executive, Sales, Purchasing, Warehouse, HumanResources, Accounting, Member];

    /// <summary>自分の分だけを見せる一覧の区分。</summary>
    public static IReadOnlyList<string> PersonalAreas { get; } = ["勤怠", "工数", "経費"];

    /// <summary>他人の分も見てよい役割。</summary>
    public static IReadOnlyList<string> RolesSeeingEveryone { get; } =
        [Manager, Executive, HumanResources, Accounting];

    public static AccessPolicy Default { get; } = Build();

    /// <summary>その利用者が他人の分も見てよいか。</summary>
    public static bool CanSeeOthers(Viewer viewer)
        => viewer.Roles.Any(role => RolesSeeingEveryone.Contains(role, StringComparer.Ordinal));

    private static AccessPolicy Build()
    {
        var builder = AccessPolicy.Create();

        // 経営はすべての区分を見られる。
        foreach (var area in new[] { "台帳", "勤怠", "工数", "売上", "購買", "倉庫", "経費", "全体" })
        {
            builder.AllowAll(Executive, area);
        }

        // 経理は金額に関わる区分をすべて見られる。
        foreach (var area in new[] { "台帳", "工数", "売上", "購買", "倉庫", "経費", "全体" })
        {
            builder.AllowAll(Accounting, area);
        }

        // 営業。原価と在庫金額は見せない。
        builder.AllowAll(Sales, "売上");
        builder.Allow(Sales, "台帳",
            "社員コード", "氏名", "部門",
            "取引先コード", "取引先名", "区分", "締め日", "支払サイト", "与信限度額", "未回収額",
            "商品コード", "商品名", "単位", "販売単価", "税率", "安全在庫", "総在庫数",
            "倉庫コード", "倉庫名", "品目数",
            "案件コード", "案件名", "取引先", "開始日", "終了日", "予算金額", "予定工数", "実績工数", "状態");
        builder.Allow(Sales, "倉庫",
            "倉庫コード", "倉庫名", "商品コード", "商品名", "単位",
            "在庫数", "引当数", "引当可能数", "安全在庫", "安全在庫割れ");
        builder.Allow(Sales, "工数",
            "案件コード", "案件名", "予定工数", "実績工数", "工数消化率", "請求対象時間");
        builder.Allow(Sales, "全体", "項目", "値");

        // 購買担当。仕入と在庫の原価まで見られる。
        builder.AllowAll(Purchasing, "購買");
        builder.AllowAll(Purchasing, "倉庫");
        builder.Allow(Purchasing, "台帳",
            "取引先コード", "取引先名", "区分", "締め日", "支払サイト", "未払額",
            "商品コード", "商品名", "単位", "仕入単価", "税率", "安全在庫", "総在庫数",
            "倉庫コード", "倉庫名", "品目数", "在庫金額");
        builder.Allow(Purchasing, "全体", "項目", "値");

        // 倉庫担当。数量は見られるが、原価と金額は見せない。
        builder.Allow(Warehouse, "倉庫",
            "倉庫コード", "倉庫名", "商品コード", "商品名", "単位",
            "在庫数", "引当数", "引当可能数", "安全在庫", "安全在庫割れ", "不足数",
            "番号", "日付", "種類", "数量", "処理後在庫", "関連伝票", "要約行",
            "棚卸番号", "棚卸日", "対象品目数", "入力済品目数", "差異件数", "状態");
        builder.Allow(Warehouse, "台帳",
            "倉庫コード", "倉庫名", "品目数", "商品コード", "商品名", "単位", "安全在庫", "総在庫数");
        builder.Allow(Warehouse, "売上",
            "出荷番号", "受注番号", "倉庫", "出荷日", "点数", "総数量");
        builder.Allow(Warehouse, "購買",
            "入荷番号", "発注番号", "倉庫", "入荷日", "点数", "総数量");

        // 人事。勤怠はすべて見られるが、社員の原価単価は見せない。
        builder.AllowAll(HumanResources, "勤怠");
        builder.Allow(HumanResources, "台帳",
            "社員コード", "氏名", "部門", "始業", "終業", "所定労働分", "入社日", "退職",
            "部門コード", "部門名", "上位部門", "在籍人数");
        builder.Allow(HumanResources, "工数",
            "工数番号", "日付", "社員コード", "氏名", "案件コード", "案件名", "作業内容",
            "時間", "請求対象", "状態", "勤怠の労働時間", "工数の合計時間", "差");
        builder.Allow(HumanResources, "経費",
            "申請番号", "社員コード", "氏名", "申請日", "行数", "合計金額", "状態", "精算日");

        // 一般社員。自分の勤怠・工数・経費と、必要最小限の台帳のみ。
        builder.Allow(Member, "勤怠",
            "日付", "社員コード", "氏名", "出勤", "退勤", "休憩分", "実労働分", "時間外分", "深夜分",
            "休日労働分", "遅刻", "早退", "締め",
            "月", "出勤日数", "実労働時間", "時間外時間", "深夜時間", "休日労働時間",
            "遅刻日数", "早退日数", "締め済",
            "年度", "付与日数", "取得日数", "残日数",
            "申請番号", "種類", "開始日", "終了日", "日数", "状態", "理由");
        builder.Allow(Member, "工数",
            "工数番号", "日付", "社員コード", "氏名", "案件コード", "案件名", "作業内容",
            "時間", "請求対象", "状態", "勤怠の労働時間", "工数の合計時間", "差");
        builder.Allow(Member, "経費",
            "申請番号", "社員コード", "氏名", "申請日", "行数", "合計金額", "状態", "精算日");
        builder.Allow(Member, "台帳",
            "社員コード", "氏名", "部門", "案件コード", "案件名", "開始日", "終了日", "状態");

        return builder.Build();
    }
}
