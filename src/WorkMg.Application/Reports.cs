using System.Globalization;
using WorkMg.Core;
using WorkMg.Domain;
using WorkMg.Domain.Modules;

namespace WorkMg.Application;

/// <summary>一覧・集計の定義。</summary>
public sealed record ReportDefinition
{
    public required string Name { get; init; }
    public required string Area { get; init; }
    public required string Title { get; init; }
    public IReadOnlyList<string> Parameters { get; init; } = [];
    public required Func<BusinessState, ReportArgs, ReportTable> Build { get; init; }
}

/// <summary>一覧・集計に渡す絞り込み条件。</summary>
public sealed class ReportArgs(IReadOnlyDictionary<string, string>? values = null)
{
    private readonly IReadOnlyDictionary<string, string> _values =
        values ?? new Dictionary<string, string>(StringComparer.Ordinal);

    public static ReportArgs Empty => new();

    public string? Text(string key)
        => _values.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;

    public DateOnly? Date(string key)
        => Text(key) is { } s && DateOnly.TryParse(s, CultureInfo.InvariantCulture, out var d) ? d : null;

}

/// <summary>
/// 用意されている一覧・集計の一覧。
/// どの一覧も状態を読み取るだけで、状態を変えることはない。
/// </summary>
public static class ReportCatalog
{
    public static IReadOnlyList<ReportDefinition> All { get; } = Build();

    private static readonly Dictionary<string, ReportDefinition> ByName =
        All.ToDictionary(r => r.Name, StringComparer.Ordinal);

    /// <summary>
    /// 一覧ごとの列の顔ぶれ。列はデータの中身によらず決まるので、
    /// 空の状態から一度だけ作って覚えておく。役割ごとに使える一覧を絞るのに使う。
    /// </summary>
    private static readonly Lazy<Dictionary<string, System.Collections.Immutable.ImmutableArray<string>>> ColumnsCache =
        new(() => All.ToDictionary(
            r => r.Name,
            r => r.Build(BusinessState.Empty, ReportArgs.Empty).Columns,
            StringComparer.Ordinal));

    /// <summary>その一覧が持つ列の一覧。</summary>
    public static System.Collections.Immutable.ImmutableArray<string> ColumnsOf(string name)
        => ColumnsCache.Value.TryGetValue(name, out var columns)
            ? columns
            : throw new BusinessRuleException($"一覧『{name}』は用意されていません。");

    public static ReportDefinition Find(string name)
        => ByName.TryGetValue(name, out var def)
            ? def
            : throw new BusinessRuleException($"一覧『{name}』は用意されていません。");

    private static List<ReportDefinition> Build() =>
    [
        // ---------- 台帳 ----------
        Report("社員一覧", "台帳", "社員一覧", [], (state, _) => ReportTable.Create("台帳",
            ["社員コード", "氏名", "部門", "時間あたり原価", "始業", "終業", "所定労働分", "入社日", "退職"],
            state.Employees.Values.Select(e => ReportRow.Of(
                ("社員コード", e.Id),
                ("氏名", e.Name),
                ("部門", Name(state.Departments, e.DepartmentId)),
                ("時間あたり原価", e.HourlyCost),
                ("始業", e.StartTime.ToString("HH:mm")),
                ("終業", e.EndTime.ToString("HH:mm")),
                ("所定労働分", (decimal)e.StandardWorkMinutes),
                ("入社日", e.HireDate),
                ("退職", e.Retired))))),

        Report("部門一覧", "台帳", "部門一覧", [], (state, _) => ReportTable.Create("台帳",
            ["部門コード", "部門名", "上位部門", "在籍人数"],
            state.Departments.Values.Select(d => ReportRow.Of(
                ("部門コード", d.Id),
                ("部門名", d.Name),
                ("上位部門", d.ParentId is null ? "" : Name(state.Departments, d.ParentId)),
                ("在籍人数", (decimal)state.Employees.Values.Count(e => e.DepartmentId == d.Id && !e.Retired)))))),

        Report("取引先一覧", "台帳", "取引先一覧", [], (state, _) => ReportTable.Create("台帳",
            ["取引先コード", "取引先名", "区分", "締め日", "支払サイト", "与信限度額", "未回収額", "未払額"],
            state.Partners.Values.Select(p => ReportRow.Of(
                ("取引先コード", p.Id),
                ("取引先名", p.Name),
                ("区分", p.Kind.ToString()),
                ("締め日", (decimal)p.ClosingDay),
                ("支払サイト", (decimal)p.PaymentTermDays),
                ("与信限度額", p.CreditLimit),
                ("未回収額", SalesRules.OutstandingReceivable(state, p.Id)),
                ("未払額", PurchasingRules.OutstandingPayable(state, p.Id)))))),

        Report("商品一覧", "台帳", "商品一覧", [], (state, _) => ReportTable.Create("台帳",
            ["商品コード", "商品名", "単位", "販売単価", "仕入単価", "税率", "安全在庫", "総在庫数"],
            state.Products.Values.Select(p => ReportRow.Of(
                ("商品コード", p.Id),
                ("商品名", p.Name),
                ("単位", p.Unit),
                ("販売単価", p.SalesPrice),
                ("仕入単価", p.PurchasePrice),
                ("税率", p.TaxRate),
                ("安全在庫", p.SafetyStock),
                ("総在庫数", state.StockBalances.Values.Where(b => b.ProductId == p.Id).Sum(b => b.Quantity)))))),

        Report("倉庫一覧", "台帳", "倉庫一覧", [], (state, _) => ReportTable.Create("台帳",
            ["倉庫コード", "倉庫名", "品目数", "在庫金額"],
            state.Warehouses.Values.Select(w => ReportRow.Of(
                ("倉庫コード", w.Id),
                ("倉庫名", w.Name),
                ("品目数", (decimal)state.StockBalances.Values.Count(b => b.WarehouseId == w.Id && b.Quantity != 0)),
                ("在庫金額", state.StockBalances.Values.Where(b => b.WarehouseId == w.Id).Sum(b => b.Amount)))))),

        Report("案件一覧", "台帳", "案件一覧", [], (state, _) => ReportTable.Create("台帳",
            ["案件コード", "案件名", "取引先", "開始日", "終了日", "予算金額", "予定工数", "実績工数", "実績原価", "状態"],
            state.Projects.Values.Select(p =>
            {
                var logs = state.WorkLogs.Values.Where(l => l.ProjectId == p.Id).ToList();
                return ReportRow.Of(
                    ("案件コード", p.Id),
                    ("案件名", p.Name),
                    ("取引先", p.PartnerId is null ? "" : Name(state.Partners, p.PartnerId)),
                    ("開始日", p.StartDate),
                    ("終了日", p.EndDate),
                    ("予算金額", p.BudgetAmount),
                    ("予定工数", p.BudgetHours),
                    ("実績工数", Amounts.Hours(logs.Sum(l => l.Minutes))),
                    ("実績原価", logs.Sum(l => l.Cost)),
                    ("状態", p.Status.ToString()));
            }))),

        // ---------- 勤怠 ----------
        Report("勤怠日次", "勤怠", "勤怠（日次）", ["社員", "開始日", "終了日"], (state, args) =>
        {
            var employee = args.Text("社員");
            var from = args.Date("開始日");
            var to = args.Date("終了日");

            var days = state.WorkDays.Values
                .Where(d => employee is null || d.EmployeeId == employee)
                .Where(d => from is null || d.Date >= from)
                .Where(d => to is null || d.Date <= to);

            return ReportTable.Create("勤怠",
                ["日付", "社員コード", "氏名", "出勤", "退勤", "休憩分", "実労働分", "時間外分", "深夜分", "休日労働分", "遅刻", "早退", "締め"],
                days.Select(d => ReportRow.Of(
                    ("日付", d.Date),
                    ("社員コード", d.EmployeeId),
                    ("氏名", Name(state.Employees, d.EmployeeId)),
                    ("出勤", FormatMinutes(d.StartMinutes)),
                    ("退勤", FormatMinutes(d.EndMinutes)),
                    ("休憩分", (decimal)d.BreakMinutes),
                    ("実労働分", (decimal)d.WorkMinutes),
                    ("時間外分", (decimal)d.OvertimeMinutes),
                    ("深夜分", (decimal)d.LateNightMinutes),
                    ("休日労働分", (decimal)d.HolidayWorkMinutes),
                    ("遅刻", d.LateArrival),
                    ("早退", d.EarlyLeave),
                    ("締め", state.IsAttendanceClosed(d.EmployeeId, d.Date)))));
        }),

        Report("勤怠月次", "勤怠", "勤怠（月次集計）", ["月"], (state, args) =>
        {
            var month = args.Text("月");
            var groups = state.WorkDays.Values
                .Where(d => month is null || d.Date.ToString("yyyy-MM") == month)
                .GroupBy(d => Records.Key(d.EmployeeId, d.Date.ToString("yyyy-MM")))
                .OrderBy(g => g.Key, StringComparer.Ordinal);

            return ReportTable.Create("勤怠",
                ["月", "社員コード", "氏名", "出勤日数", "実労働時間", "時間外時間", "深夜時間", "休日労働時間", "遅刻日数", "早退日数", "締め済"],
                groups.Select(g =>
                {
                    var first = g.First();
                    var target = first.Date.ToString("yyyy-MM");
                    return ReportRow.Of(
                        ("月", target),
                        ("社員コード", first.EmployeeId),
                        ("氏名", Name(state.Employees, first.EmployeeId)),
                        ("出勤日数", (decimal)g.Count(d => d.WorkMinutes > 0)),
                        ("実労働時間", Amounts.Hours(g.Sum(d => d.WorkMinutes))),
                        ("時間外時間", Amounts.Hours(g.Sum(d => d.OvertimeMinutes))),
                        ("深夜時間", Amounts.Hours(g.Sum(d => d.LateNightMinutes))),
                        ("休日労働時間", Amounts.Hours(g.Sum(d => d.HolidayWorkMinutes))),
                        ("遅刻日数", (decimal)g.Count(d => d.LateArrival)),
                        ("早退日数", (decimal)g.Count(d => d.EarlyLeave)),
                        ("締め済", state.AttendanceClosings.ContainsKey(
                            AttendanceClosing.KeyOf(first.EmployeeId, target))));
                }));
        }),

        Report("有給残", "勤怠", "有給休暇の残日数", ["社員"], (state, args) =>
        {
            var employee = args.Text("社員");
            return ReportTable.Create("勤怠",
                ["社員コード", "氏名", "年度", "付与日数", "取得日数", "残日数"],
                state.LeaveBalances.Values
                    .Where(b => employee is null || b.EmployeeId == employee)
                    .Select(b => ReportRow.Of(
                        ("社員コード", b.EmployeeId),
                        ("氏名", Name(state.Employees, b.EmployeeId)),
                        ("年度", (decimal)b.FiscalYear),
                        ("付与日数", b.Granted),
                        ("取得日数", b.Used),
                        ("残日数", b.Remaining))));
        }),

        Report("休暇申請", "勤怠", "休暇申請の一覧", ["社員", "状態"], (state, args) =>
        {
            var employee = args.Text("社員");
            var status = args.Text("状態");
            return ReportTable.Create("勤怠",
                ["申請番号", "社員コード", "氏名", "種類", "開始日", "終了日", "日数", "状態", "理由"],
                state.LeaveRequests.Values
                    .Where(r => employee is null || r.EmployeeId == employee)
                    .Where(r => status is null || r.Status.ToString() == status)
                    .Select(r => ReportRow.Of(
                        ("申請番号", r.Id),
                        ("社員コード", r.EmployeeId),
                        ("氏名", Name(state.Employees, r.EmployeeId)),
                        ("種類", r.Kind.ToString()),
                        ("開始日", r.From),
                        ("終了日", r.To),
                        ("日数", r.Days),
                        ("状態", r.Status.ToString()),
                        ("理由", r.Reason ?? ""))));
        }),

        // ---------- 工数 ----------
        Report("工数明細", "工数", "工数の明細", ["社員", "案件", "開始日", "終了日", "状態"], (state, args) =>
        {
            var employee = args.Text("社員");
            var project = args.Text("案件");
            var from = args.Date("開始日");
            var to = args.Date("終了日");
            var status = args.Text("状態");

            return ReportTable.Create("工数",
                ["工数番号", "日付", "社員コード", "氏名", "案件コード", "案件名", "作業内容", "時間", "請求対象", "原価", "状態"],
                state.WorkLogs.Values
                    .Where(l => employee is null || l.EmployeeId == employee)
                    .Where(l => project is null || l.ProjectId == project)
                    .Where(l => from is null || l.Date >= from)
                    .Where(l => to is null || l.Date <= to)
                    .Where(l => status is null || l.Status.ToString() == status)
                    .Select(l => ReportRow.Of(
                        ("工数番号", l.Id),
                        ("日付", l.Date),
                        ("社員コード", l.EmployeeId),
                        ("氏名", Name(state.Employees, l.EmployeeId)),
                        ("案件コード", l.ProjectId),
                        ("案件名", Name(state.Projects, l.ProjectId)),
                        ("作業内容", l.TaskName),
                        ("時間", l.Hours),
                        ("請求対象", l.Billable),
                        ("原価", l.Cost),
                        ("状態", l.Status.ToString()))));
        }),

        Report("案件別工数", "工数", "案件ごとの工数と予算消化", [], (state, _) => ReportTable.Create("工数",
            ["案件コード", "案件名", "予定工数", "実績工数", "工数消化率", "予算金額", "実績原価", "予算消化率", "請求対象時間"],
            state.Projects.Values.Select(p =>
            {
                var logs = state.WorkLogs.Values.Where(l => l.ProjectId == p.Id).ToList();
                var hours = Amounts.Hours(logs.Sum(l => l.Minutes));
                var cost = logs.Sum(l => l.Cost);
                return ReportRow.Of(
                    ("案件コード", p.Id),
                    ("案件名", p.Name),
                    ("予定工数", p.BudgetHours),
                    ("実績工数", hours),
                    ("工数消化率", Amounts.Rate(hours, p.BudgetHours)),
                    ("予算金額", p.BudgetAmount),
                    ("実績原価", cost),
                    ("予算消化率", Amounts.Rate(cost, p.BudgetAmount)),
                    ("請求対象時間", Amounts.Hours(logs.Where(l => l.Billable).Sum(l => l.Minutes))));
            }))),

        Report("工数と勤怠の差", "工数", "工数と勤怠の差", ["月"], (state, args) =>
        {
            var month = args.Text("月");
            var keys = state.WorkDays.Values
                .Where(d => month is null || d.Date.ToString("yyyy-MM") == month)
                .Select(d => Records.Key(d.EmployeeId, d.Date.ToString("yyyy-MM-dd")))
                .Concat(state.WorkLogs.Values
                    .Where(l => month is null || l.Month == month)
                    .Select(l => Records.Key(l.EmployeeId, l.Date.ToString("yyyy-MM-dd"))))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(k => k, StringComparer.Ordinal);

            return ReportTable.Create("工数",
                ["日付", "社員コード", "氏名", "勤怠の労働時間", "工数の合計時間", "差"],
                keys.Select(key =>
                {
                    var parts = key.Split('|');
                    var employeeId = parts[0];
                    var date = DateOnly.Parse(parts[1], CultureInfo.InvariantCulture);
                    var attendance = state.WorkDays.TryGetValue(WorkDay.KeyOf(employeeId, date), out var day)
                        ? Amounts.Hours(day.WorkMinutes)
                        : 0m;
                    var logged = Amounts.Hours(state.WorkLogs.Values
                        .Where(l => l.EmployeeId == employeeId && l.Date == date)
                        .Sum(l => l.Minutes));

                    return ReportRow.Of(
                        ("日付", date),
                        ("社員コード", employeeId),
                        ("氏名", Name(state.Employees, employeeId)),
                        ("勤怠の労働時間", attendance),
                        ("工数の合計時間", logged),
                        ("差", logged - attendance));
                }));
        }),

        // ---------- 売上 ----------
        Report("見積一覧", "売上", "見積の一覧", ["取引先", "状態"], (state, args) =>
        {
            var partner = args.Text("取引先");
            var status = args.Text("状態");
            return ReportTable.Create("売上",
                ["見積番号", "取引先コード", "取引先名", "見積日", "有効期限", "小計", "消費税", "合計", "状態"],
                state.Quotations.Values
                    .Where(q => partner is null || q.PartnerId == partner)
                    .Where(q => status is null || q.Status.ToString() == status)
                    .Select(q => ReportRow.Of(
                        ("見積番号", q.Id),
                        ("取引先コード", q.PartnerId),
                        ("取引先名", Name(state.Partners, q.PartnerId)),
                        ("見積日", q.Date),
                        ("有効期限", q.ValidUntil),
                        ("小計", q.Subtotal),
                        ("消費税", q.Tax),
                        ("合計", q.Total),
                        ("状態", q.Status.ToString()))));
        }),

        Report("受注一覧", "売上", "受注の一覧と受注残", ["取引先", "状態"], (state, args) =>
        {
            var partner = args.Text("取引先");
            var status = args.Text("状態");
            return ReportTable.Create("売上",
                ["受注番号", "取引先コード", "取引先名", "受注日", "納期", "倉庫", "小計", "消費税", "合計", "受注残金額", "状態"],
                state.SalesOrders.Values
                    .Where(o => partner is null || o.PartnerId == partner)
                    .Where(o => status is null || o.Status.ToString() == status)
                    .Select(o => ReportRow.Of(
                        ("受注番号", o.Id),
                        ("取引先コード", o.PartnerId),
                        ("取引先名", Name(state.Partners, o.PartnerId)),
                        ("受注日", o.OrderDate),
                        ("納期", o.DueDate),
                        ("倉庫", Name(state.Warehouses, o.WarehouseId)),
                        ("小計", o.Subtotal),
                        ("消費税", o.Tax),
                        ("合計", o.Total),
                        ("受注残金額", o.RemainingAmount),
                        ("状態", o.Status.ToString()))));
        }),

        Report("出荷一覧", "売上", "出荷の一覧", ["開始日", "終了日"], (state, args) =>
        {
            var from = args.Date("開始日");
            var to = args.Date("終了日");
            return ReportTable.Create("売上",
                ["出荷番号", "受注番号", "倉庫", "出荷日", "点数", "総数量", "原価金額"],
                state.Shipments.Values
                    .Where(s => from is null || s.Date >= from)
                    .Where(s => to is null || s.Date <= to)
                    .Select(s => ReportRow.Of(
                        ("出荷番号", s.Id),
                        ("受注番号", s.SalesOrderId),
                        ("倉庫", Name(state.Warehouses, s.WarehouseId)),
                        ("出荷日", s.Date),
                        ("点数", (decimal)s.Lines.Length),
                        ("総数量", s.Lines.Sum(l => l.Quantity)),
                        ("原価金額", s.CostAmount))));
        }),

        Report("請求一覧", "売上", "請求と売掛残", ["取引先", "状態"], (state, args) =>
        {
            var partner = args.Text("取引先");
            var status = args.Text("状態");
            return ReportTable.Create("売上",
                ["請求番号", "取引先コード", "取引先名", "請求日", "入金期限", "小計", "消費税", "合計", "入金額", "未入金額", "状態"],
                state.Invoices.Values
                    .Where(i => partner is null || i.PartnerId == partner)
                    .Where(i => status is null || i.Status.ToString() == status)
                    .Select(i => ReportRow.Of(
                        ("請求番号", i.Id),
                        ("取引先コード", i.PartnerId),
                        ("取引先名", Name(state.Partners, i.PartnerId)),
                        ("請求日", i.Date),
                        ("入金期限", i.DueDate),
                        ("小計", i.Subtotal),
                        ("消費税", i.Tax),
                        ("合計", i.Total),
                        ("入金額", i.PaidAmount),
                        ("未入金額", i.OutstandingAmount),
                        ("状態", i.Status.ToString()))));
        }),

        Report("入金一覧", "売上", "入金の一覧", ["取引先"], (state, args) =>
        {
            var partner = args.Text("取引先");
            return ReportTable.Create("売上",
                ["入金番号", "取引先コード", "取引先名", "請求番号", "入金日", "入金額", "方法"],
                state.Receipts.Values
                    .Where(r => partner is null || r.PartnerId == partner)
                    .Select(r => ReportRow.Of(
                        ("入金番号", r.Id),
                        ("取引先コード", r.PartnerId),
                        ("取引先名", Name(state.Partners, r.PartnerId)),
                        ("請求番号", r.InvoiceId),
                        ("入金日", r.Date),
                        ("入金額", r.Amount),
                        ("方法", r.Method))));
        }),

        Report("月別売上", "売上", "月ごとの売上", [], (state, _) => ReportTable.Create("売上",
            ["月", "件数", "小計", "消費税", "合計", "入金額", "未入金額"],
            state.Invoices.Values
                .GroupBy(i => i.Date.ToString("yyyy-MM"))
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => ReportRow.Of(
                    ("月", g.Key),
                    ("件数", (decimal)g.Count()),
                    ("小計", g.Sum(i => i.Subtotal)),
                    ("消費税", g.Sum(i => i.Tax)),
                    ("合計", g.Sum(i => i.Total)),
                    ("入金額", g.Sum(i => i.PaidAmount)),
                    ("未入金額", g.Sum(i => i.OutstandingAmount)))))),

        Report("取引先別売上", "売上", "取引先ごとの売上", [], (state, _) => ReportTable.Create("売上",
            ["取引先コード", "取引先名", "件数", "売上合計", "入金額", "未回収額"],
            state.Invoices.Values
                .GroupBy(i => i.PartnerId, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => ReportRow.Of(
                    ("取引先コード", g.Key),
                    ("取引先名", Name(state.Partners, g.Key)),
                    ("件数", (decimal)g.Count()),
                    ("売上合計", g.Sum(i => i.Total)),
                    ("入金額", g.Sum(i => i.PaidAmount)),
                    ("未回収額", g.Sum(i => i.OutstandingAmount)))))),

        Report("商品別売上", "売上", "商品ごとの売上", [], (state, _) => ReportTable.Create("売上",
            ["商品コード", "商品名", "数量", "売上金額"],
            state.Invoices.Values
                .SelectMany(i => i.Lines)
                .GroupBy(l => l.ProductId, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => ReportRow.Of(
                    ("商品コード", g.Key),
                    ("商品名", Name(state.Products, g.Key)),
                    ("数量", g.Sum(l => l.Quantity)),
                    ("売上金額", g.Sum(l => l.Amount)))))),

        // ---------- 購買 ----------
        Report("発注一覧", "購買", "発注の一覧と発注残", ["取引先", "状態"], (state, args) =>
        {
            var partner = args.Text("取引先");
            var status = args.Text("状態");
            return ReportTable.Create("購買",
                ["発注番号", "取引先コード", "取引先名", "発注日", "納期", "倉庫", "合計", "入荷計上額", "支払済額", "未払額", "状態"],
                state.PurchaseOrders.Values
                    .Where(o => partner is null || o.PartnerId == partner)
                    .Where(o => status is null || o.Status.ToString() == status)
                    .Select(o => ReportRow.Of(
                        ("発注番号", o.Id),
                        ("取引先コード", o.PartnerId),
                        ("取引先名", Name(state.Partners, o.PartnerId)),
                        ("発注日", o.OrderDate),
                        ("納期", o.DueDate),
                        ("倉庫", Name(state.Warehouses, o.WarehouseId)),
                        ("合計", o.Total),
                        ("入荷計上額", o.ReceivedAmount),
                        ("支払済額", o.PaidAmount),
                        ("未払額", o.OutstandingAmount),
                        ("状態", o.Status.ToString()))));
        }),

        Report("入荷一覧", "購買", "入荷の一覧", ["開始日", "終了日"], (state, args) =>
        {
            var from = args.Date("開始日");
            var to = args.Date("終了日");
            return ReportTable.Create("購買",
                ["入荷番号", "発注番号", "倉庫", "入荷日", "点数", "総数量", "金額"],
                state.GoodsReceipts.Values
                    .Where(r => from is null || r.Date >= from)
                    .Where(r => to is null || r.Date <= to)
                    .Select(r => ReportRow.Of(
                        ("入荷番号", r.Id),
                        ("発注番号", r.PurchaseOrderId),
                        ("倉庫", Name(state.Warehouses, r.WarehouseId)),
                        ("入荷日", r.Date),
                        ("点数", (decimal)r.Lines.Length),
                        ("総数量", r.Lines.Sum(l => l.Quantity)),
                        ("金額", r.Amount))));
        }),

        Report("支払一覧", "購買", "支払の一覧", ["取引先"], (state, args) =>
        {
            var partner = args.Text("取引先");
            return ReportTable.Create("購買",
                ["支払番号", "取引先コード", "取引先名", "発注番号", "支払日", "支払額", "方法"],
                state.Payments.Values
                    .Where(p => partner is null || p.PartnerId == partner)
                    .Select(p => ReportRow.Of(
                        ("支払番号", p.Id),
                        ("取引先コード", p.PartnerId),
                        ("取引先名", Name(state.Partners, p.PartnerId)),
                        ("発注番号", p.PurchaseOrderId ?? ""),
                        ("支払日", p.Date),
                        ("支払額", p.Amount),
                        ("方法", p.Method))));
        }),

        // ---------- 倉庫 ----------
        Report("在庫一覧", "倉庫", "在庫の一覧", ["倉庫", "商品"], (state, args) =>
        {
            var warehouse = args.Text("倉庫");
            var product = args.Text("商品");
            return ReportTable.Create("倉庫",
                ["倉庫コード", "倉庫名", "商品コード", "商品名", "単位", "在庫数", "引当数", "引当可能数", "平均原価", "在庫金額", "安全在庫", "安全在庫割れ"],
                state.StockBalances.Values
                    .Where(b => warehouse is null || b.WarehouseId == warehouse)
                    .Where(b => product is null || b.ProductId == product)
                    .Select(b =>
                    {
                        var safety = state.Products.TryGetValue(b.ProductId, out var p) ? p.SafetyStock : 0m;
                        return ReportRow.Of(
                            ("倉庫コード", b.WarehouseId),
                            ("倉庫名", Name(state.Warehouses, b.WarehouseId)),
                            ("商品コード", b.ProductId),
                            ("商品名", Name(state.Products, b.ProductId)),
                            ("単位", p?.Unit ?? ""),
                            ("在庫数", b.Quantity),
                            ("引当数", b.ReservedQuantity),
                            ("引当可能数", b.AvailableQuantity),
                            ("平均原価", b.AverageCost),
                            ("在庫金額", b.Amount),
                            ("安全在庫", safety),
                            ("安全在庫割れ", safety > 0 && b.Quantity < safety));
                    }));
        }),

        Report("在庫の動き", "倉庫", "入出庫の履歴", ["倉庫", "商品", "開始日", "終了日"], (state, args) =>
        {
            var warehouse = args.Text("倉庫");
            var product = args.Text("商品");
            var from = args.Date("開始日");
            var to = args.Date("終了日");

            return ReportTable.Create("倉庫",
                ["番号", "日付", "倉庫コード", "商品コード", "商品名", "種類", "数量", "単価", "金額", "処理後在庫", "関連伝票", "要約行"],
                state.StockMovements.Values
                    .Where(m => warehouse is null || m.WarehouseId == warehouse)
                    .Where(m => product is null || m.ProductId == product)
                    .Where(m => from is null || m.Date >= from)
                    .Where(m => to is null || m.Date <= to)
                    .Select(m => ReportRow.Of(
                        ("番号", m.Id),
                        ("日付", m.Date),
                        ("倉庫コード", m.WarehouseId),
                        ("商品コード", m.ProductId),
                        ("商品名", Name(state.Products, m.ProductId)),
                        ("種類", m.Kind.ToString()),
                        ("数量", m.Quantity),
                        ("単価", m.UnitCost),
                        ("金額", m.Amount),
                        ("処理後在庫", m.BalanceAfter),
                        ("関連伝票", m.Reference ?? ""),
                        ("要約行", m.IsSummary))));
        }),

        Report("棚卸一覧", "倉庫", "棚卸の一覧", ["倉庫"], (state, args) =>
        {
            var warehouse = args.Text("倉庫");
            return ReportTable.Create("倉庫",
                ["棚卸番号", "倉庫コード", "倉庫名", "棚卸日", "対象品目数", "入力済品目数", "差異件数", "状態"],
                state.StockCounts.Values
                    .Where(c => warehouse is null || c.WarehouseId == warehouse)
                    .Select(c => ReportRow.Of(
                        ("棚卸番号", c.Id),
                        ("倉庫コード", c.WarehouseId),
                        ("倉庫名", Name(state.Warehouses, c.WarehouseId)),
                        ("棚卸日", c.Date),
                        ("対象品目数", (decimal)c.Lines.Length),
                        ("入力済品目数", (decimal)c.Lines.Count(l => l.ActualQuantity is not null)),
                        ("差異件数", (decimal)c.Lines.Count(l => l.ActualQuantity is not null && l.Difference != 0)),
                        ("状態", c.Status.ToString()))));
        }),

        Report("発注推奨", "倉庫", "安全在庫を下回っている商品", [], (state, _) => ReportTable.Create("倉庫",
            ["倉庫コード", "商品コード", "商品名", "在庫数", "安全在庫", "不足数", "仕入単価", "推奨発注金額"],
            state.StockBalances.Values
                .Where(b => state.Products.TryGetValue(b.ProductId, out var p)
                            && p.SafetyStock > 0 && b.Quantity < p.SafetyStock)
                .Select(b =>
                {
                    var product = state.Products[b.ProductId];
                    var shortage = product.SafetyStock - b.Quantity;
                    return ReportRow.Of(
                        ("倉庫コード", b.WarehouseId),
                        ("商品コード", b.ProductId),
                        ("商品名", product.Name),
                        ("在庫数", b.Quantity),
                        ("安全在庫", product.SafetyStock),
                        ("不足数", shortage),
                        ("仕入単価", product.PurchasePrice),
                        ("推奨発注金額", Amounts.Money(shortage * product.PurchasePrice)));
                }))),

        // ---------- 経費 ----------
        Report("経費一覧", "経費", "経費申請の一覧", ["社員", "状態"], (state, args) =>
        {
            var employee = args.Text("社員");
            var status = args.Text("状態");
            return ReportTable.Create("経費",
                ["申請番号", "社員コード", "氏名", "申請日", "行数", "合計金額", "状態", "精算日"],
                state.ExpenseClaims.Values
                    .Where(c => employee is null || c.EmployeeId == employee)
                    .Where(c => status is null || c.Status.ToString() == status)
                    .Select(c => ReportRow.Of(
                        ("申請番号", c.Id),
                        ("社員コード", c.EmployeeId),
                        ("氏名", Name(state.Employees, c.EmployeeId)),
                        ("申請日", c.Date),
                        ("行数", (decimal)c.Lines.Length),
                        ("合計金額", c.Total),
                        ("状態", c.Status.ToString()),
                        ("精算日", c.SettledOn as object ?? ""))));
        }),

        Report("科目別経費", "経費", "科目ごとの経費集計", [], (state, _) => ReportTable.Create("経費",
            ["科目", "件数", "合計金額"],
            state.ExpenseClaims.Values
                .SelectMany(c => c.Lines)
                .GroupBy(l => l.Category)
                .OrderBy(g => g.Key)
                .Select(g => ReportRow.Of(
                    ("科目", g.Key.ToString()),
                    ("件数", (decimal)g.Count()),
                    ("合計金額", g.Sum(l => Amounts.Money(l.Amount))))))),

        // ---------- 全体 ----------
        Report("全体状況", "全体", "全体の状況", [], (state, _) =>
        {
            var receivable = state.Invoices.Values.Sum(i => i.OutstandingAmount);
            var payable = state.PurchaseOrders.Values.Sum(o => o.OutstandingAmount);
            var stockAmount = state.StockBalances.Values.Sum(b => b.Amount);

            return ReportTable.Create("全体",
                ["項目", "値"],
                new[]
                {
                    ReportRow.Of(("項目", "社員数"), ("値", (decimal)state.Employees.Count(e => !e.Value.Retired))),
                    ReportRow.Of(("項目", "取引先数"), ("値", (decimal)state.Partners.Count)),
                    ReportRow.Of(("項目", "商品数"), ("値", (decimal)state.Products.Count)),
                    ReportRow.Of(("項目", "案件数"), ("値", (decimal)state.Projects.Count)),
                    ReportRow.Of(("項目", "受注件数"), ("値", (decimal)state.SalesOrders.Count)),
                    ReportRow.Of(("項目", "売上累計"), ("値", state.Totals.SalesAmount.Value)),
                    ReportRow.Of(("項目", "入金累計"), ("値", state.Totals.ReceivedAmount.Value)),
                    ReportRow.Of(("項目", "売掛残"), ("値", receivable)),
                    ReportRow.Of(("項目", "仕入累計"), ("値", state.Totals.PurchaseAmount.Value)),
                    ReportRow.Of(("項目", "支払累計"), ("値", state.Totals.PaidAmount.Value)),
                    ReportRow.Of(("項目", "買掛残"), ("値", payable)),
                    ReportRow.Of(("項目", "在庫金額"), ("値", stockAmount)),
                    ReportRow.Of(("項目", "経費精算累計"), ("値", state.Totals.ExpenseAmount.Value)),
                    ReportRow.Of(("項目", "労働時間累計"), ("値", Amounts.Hours((int)state.Totals.WorkMinutes.Value))),
                    ReportRow.Of(("項目", "処理した操作件数"), ("値", state.Totals.OperationCount.Value)),
                });
        }),
    ];

    private static ReportDefinition Report(
        string name,
        string area,
        string title,
        string[] parameters,
        Func<BusinessState, ReportArgs, ReportTable> build) => new()
    {
        Name = name,
        Area = area,
        Title = title,
        Parameters = parameters,
        Build = build,
    };

    private static string Name<T>(System.Collections.Immutable.ImmutableSortedDictionary<string, T> map, string id)
        => map.TryGetValue(id, out var value) ? NameOf(value) : id;

    private static string NameOf<T>(T value) => value switch
    {
        Employee e => e.Name,
        Department d => d.Name,
        Partner p => p.Name,
        Product p => p.Name,
        Warehouse w => w.Name,
        Project p => p.Name,
        _ => value?.ToString() ?? "",
    };

    private static string FormatMinutes(int? minutes)
        => minutes is not { } m ? "" : $"{m / 60:D2}:{m % 60:D2}";
}
