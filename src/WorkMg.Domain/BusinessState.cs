using System.Collections.Immutable;
using WorkMg.Core;
using WorkMg.Domain.Modules;

namespace WorkMg.Domain;

/// <summary>
/// システム全体の状態。
///
/// この型の値は、変更記録の並びを先頭から順に適用するだけで作られる。
/// 逆に言えば、この型に入っていない情報は業務の結果に影響しない。
/// 中身を書き換える手段は用意しておらず、変更は必ず新しい値を作る形で行う。
/// </summary>
public sealed record BusinessState
{
    // 台帳
    public ImmutableSortedDictionary<string, Department> Departments { get; init; } = Records.NewMap<Department>();
    public ImmutableSortedDictionary<string, Employee> Employees { get; init; } = Records.NewMap<Employee>();
    public ImmutableSortedDictionary<string, Partner> Partners { get; init; } = Records.NewMap<Partner>();
    public ImmutableSortedDictionary<string, Product> Products { get; init; } = Records.NewMap<Product>();
    public ImmutableSortedDictionary<string, Warehouse> Warehouses { get; init; } = Records.NewMap<Warehouse>();
    public ImmutableSortedDictionary<string, Project> Projects { get; init; } = Records.NewMap<Project>();

    // 勤怠
    public ImmutableSortedDictionary<string, WorkDay> WorkDays { get; init; } = Records.NewMap<WorkDay>();
    public ImmutableSortedDictionary<string, LeaveRequest> LeaveRequests { get; init; } = Records.NewMap<LeaveRequest>();
    public ImmutableSortedDictionary<string, LeaveBalance> LeaveBalances { get; init; } = Records.NewMap<LeaveBalance>();
    public ImmutableSortedDictionary<string, AttendanceClosing> AttendanceClosings { get; init; } = Records.NewMap<AttendanceClosing>();
    public ImmutableSortedSet<string> CompanyHolidays { get; init; } = ImmutableSortedSet.Create<string>(StringComparer.Ordinal);

    // 工数
    public ImmutableSortedDictionary<string, WorkLog> WorkLogs { get; init; } = Records.NewMap<WorkLog>();

    // 売上
    public ImmutableSortedDictionary<string, Quotation> Quotations { get; init; } = Records.NewMap<Quotation>();
    public ImmutableSortedDictionary<string, SalesOrder> SalesOrders { get; init; } = Records.NewMap<SalesOrder>();
    public ImmutableSortedDictionary<string, Shipment> Shipments { get; init; } = Records.NewMap<Shipment>();
    public ImmutableSortedDictionary<string, Invoice> Invoices { get; init; } = Records.NewMap<Invoice>();
    public ImmutableSortedDictionary<string, MoneyReceipt> Receipts { get; init; } = Records.NewMap<MoneyReceipt>();

    // 購買
    public ImmutableSortedDictionary<string, PurchaseOrder> PurchaseOrders { get; init; } = Records.NewMap<PurchaseOrder>();
    public ImmutableSortedDictionary<string, GoodsReceipt> GoodsReceipts { get; init; } = Records.NewMap<GoodsReceipt>();
    public ImmutableSortedDictionary<string, MoneyPayment> Payments { get; init; } = Records.NewMap<MoneyPayment>();

    // 倉庫
    public ImmutableSortedDictionary<string, StockBalance> StockBalances { get; init; } = Records.NewMap<StockBalance>();
    public ImmutableSortedDictionary<string, StockMovement> StockMovements { get; init; } = Records.NewMap<StockMovement>();
    public ImmutableSortedDictionary<string, StockCount> StockCounts { get; init; } = Records.NewMap<StockCount>();

    // 経費
    public ImmutableSortedDictionary<string, ExpenseClaim> ExpenseClaims { get; init; } = Records.NewMap<ExpenseClaim>();

    /// <summary>会社全体の累計。取り消しでも減らない値なので、専用の型で守っている。</summary>
    public CompanyTotals Totals { get; init; } = CompanyTotals.Empty;

    /// <summary>明細をどこまで細かく持つかの設定。</summary>
    public SummarySettings Summary { get; init; } = SummarySettings.Default;

    public static BusinessState Empty => new();

    // ---------- 取り出し ----------

    public Employee RequireEmployee(string id)
        => Employees.TryGetValue(id, out var v) ? v : throw new BusinessRuleException($"社員 {id} が登録されていません。");

    public Partner RequirePartner(string id)
        => Partners.TryGetValue(id, out var v) ? v : throw new BusinessRuleException($"取引先 {id} が登録されていません。");

    public Product RequireProduct(string id)
        => Products.TryGetValue(id, out var v) ? v : throw new BusinessRuleException($"商品 {id} が登録されていません。");

    public Warehouse RequireWarehouse(string id)
        => Warehouses.TryGetValue(id, out var v) ? v : throw new BusinessRuleException($"倉庫 {id} が登録されていません。");

    public Project RequireProject(string id)
        => Projects.TryGetValue(id, out var v) ? v : throw new BusinessRuleException($"案件 {id} が登録されていません。");

    public SalesOrder RequireSalesOrder(string id)
        => SalesOrders.TryGetValue(id, out var v) ? v : throw new BusinessRuleException($"受注 {id} が見つかりません。");

    public PurchaseOrder RequirePurchaseOrder(string id)
        => PurchaseOrders.TryGetValue(id, out var v) ? v : throw new BusinessRuleException($"発注 {id} が見つかりません。");

    public Invoice RequireInvoice(string id)
        => Invoices.TryGetValue(id, out var v) ? v : throw new BusinessRuleException($"請求 {id} が見つかりません。");

    public Quotation RequireQuotation(string id)
        => Quotations.TryGetValue(id, out var v) ? v : throw new BusinessRuleException($"見積 {id} が見つかりません。");

    public ExpenseClaim RequireExpenseClaim(string id)
        => ExpenseClaims.TryGetValue(id, out var v) ? v : throw new BusinessRuleException($"経費申請 {id} が見つかりません。");

    public LeaveRequest RequireLeaveRequest(string id)
        => LeaveRequests.TryGetValue(id, out var v) ? v : throw new BusinessRuleException($"休暇申請 {id} が見つかりません。");

    public WorkLog RequireWorkLog(string id)
        => WorkLogs.TryGetValue(id, out var v) ? v : throw new BusinessRuleException($"工数 {id} が見つかりません。");

    /// <summary>その倉庫のその商品の在庫。まだ動きがなければ 0 の在庫を返す。</summary>
    public StockBalance StockOf(string warehouseId, string productId)
        => StockBalances.TryGetValue(Records.Key(warehouseId, productId), out var v)
            ? v
            : StockBalance.Empty(warehouseId, productId);

    /// <summary>その日が会社の休日か。</summary>
    public bool IsHoliday(DateOnly date) => CompanyHolidays.Contains(date.ToString("yyyy-MM-dd"));

    /// <summary>その社員のその月が締め済みか。</summary>
    public bool IsAttendanceClosed(string employeeId, DateOnly date)
        => AttendanceClosings.ContainsKey(Records.Key(employeeId, date.ToString("yyyy-MM")));
}

/// <summary>会社全体の累計。取り消しでは減らず、履歴からの組み立て直しでのみ変わる。</summary>
public sealed record CompanyTotals
{
    public RunningTotal SalesAmount { get; init; } = RunningTotal.Zero;
    public RunningTotal PurchaseAmount { get; init; } = RunningTotal.Zero;
    public RunningTotal ReceivedAmount { get; init; } = RunningTotal.Zero;
    public RunningTotal PaidAmount { get; init; } = RunningTotal.Zero;
    public RunningTotal WorkMinutes { get; init; } = RunningTotal.Zero;
    public RunningTotal ShippedQuantity { get; init; } = RunningTotal.Zero;
    public RunningTotal ExpenseAmount { get; init; } = RunningTotal.Zero;
    public RunningTotal OperationCount { get; init; } = RunningTotal.Zero;

    public static CompanyTotals Empty => new();

    public CompanyTotals CountOperation() => this with { OperationCount = OperationCount.Add(1) };
}

/// <summary>明細をどこまで細かく残すかの設定。</summary>
public sealed record SummarySettings
{
    /// <summary>この日より前の在庫の動きは、日次の要約にまとめる。</summary>
    public DateOnly? MovementSummaryBefore { get; init; }

    public static SummarySettings Default => new();
}
