using WorkMg.Core;
using WorkMg.Domain;
using WorkMg.Domain.Modules;

namespace WorkMg.Tests;

/// <summary>
/// 用意されているすべての操作を、実際に一度ずつ通す確認。
/// 新しい操作を足したのに誰も使っていない、という取りこぼしをここで検出する。
/// </summary>
public class FullCoverageTests
{
    /// <summary>すべての操作を順番に実行する。</summary>
    private static TestWorld RunEverything()
    {
        var world = new TestWorld();
        var 今日 = world.Today;

        // ---- 台帳 ----
        world.Do(new RegisterDepartment { Id = "D1", Name = "本部" });
        world.Do(new RegisterEmployee
        {
            Id = "E1", Name = "山田 太郎", DepartmentId = "D1", HourlyCost = 3000, HireDate = 今日,
        });
        world.Do(new RegisterEmployee
        {
            Id = "E2", Name = "佐藤 花子", DepartmentId = "D1", HourlyCost = 4000, HireDate = 今日,
        });
        world.Do(new RegisterPartner { Id = "C1", Name = "得意先1", Kind = PartnerKind.得意先 });
        world.Do(new RegisterPartner { Id = "S1", Name = "仕入先1", Kind = PartnerKind.仕入先 });
        world.Do(new RegisterProduct
        {
            Id = "P1", Name = "商品1", SalesPrice = 1000, PurchasePrice = 600, SafetyStock = 10,
        });
        world.Do(new RegisterProduct { Id = "P2", Name = "商品2", SalesPrice = 2000, PurchasePrice = 1200 });
        world.Do(new RegisterWarehouse { Id = "W1", Name = "倉庫1" });
        world.Do(new RegisterWarehouse { Id = "W2", Name = "倉庫2" });
        world.Do(new RegisterProject
        {
            Id = "PJ1", Name = "案件1", PartnerId = "C1",
            BudgetAmount = 1_000_000, BudgetHours = 200,
            StartDate = 今日, EndDate = 今日.AddMonths(6),
        });

        // ---- 購買 ----
        var 発注 = world.DoAndGetId(new PlacePurchaseOrder
        {
            PartnerId = "S1", WarehouseId = "W1",
            OrderDate = 今日, DueDate = 今日.AddDays(14),
            Lines = TestWorld.Lines(("P1", 100)),
        }, "発注");
        world.Do(new ReceiveGoods
        {
            PurchaseOrderId = 発注, Date = 今日.AddDays(7), Lines = TestWorld.Lines(("P1", 100)),
        });
        world.Do(new RecordPayment { PurchaseOrderId = 発注, Date = 今日.AddDays(30), Amount = 30_000 });

        var 取消発注 = world.DoAndGetId(new PlacePurchaseOrder
        {
            PartnerId = "S1", WarehouseId = "W1",
            OrderDate = 今日, DueDate = 今日.AddDays(14),
            Lines = TestWorld.Lines(("P2", 10)),
        }, "発注");
        world.Do(new CancelPurchaseOrder { PurchaseOrderId = 取消発注, Reason = "計画変更のため" });

        // ---- 倉庫 ----
        world.Do(new ReceiveStock
        {
            WarehouseId = "W1", ProductId = "P1", Quantity = 50, UnitCost = 700, Reference = "追加仕入",
        });
        world.Do(new IssueStock { WarehouseId = "W1", ProductId = "P1", Quantity = 10, Reference = "見本出庫" });
        world.Do(new ScrapStock { WarehouseId = "W1", ProductId = "P1", Quantity = 5, Reason = "破損のため" });
        world.Do(new TransferStock
        {
            FromWarehouseId = "W1", ToWarehouseId = "W2", ProductId = "P1", Quantity = 20,
        });
        world.Do(new ReserveStock { WarehouseId = "W1", ProductId = "P1", Quantity = 10, Reference = "予備確保" });
        world.Do(new ReleaseStockReservation { WarehouseId = "W1", ProductId = "P1", Quantity = 10 });

        // ---- 売上 ----
        var 見積 = world.DoAndGetId(new CreateQuotation
        {
            PartnerId = "C1", Date = 今日, ValidUntil = 今日.AddDays(30),
            Lines = TestWorld.Lines(("P1", 30)),
        }, "見積");
        world.Do(new DecideQuotation { QuotationId = 見積, Accepted = true });

        var 受注 = world.DoAndGetId(new PlaceSalesOrder
        {
            PartnerId = "C1", QuotationId = 見積, ProjectId = "PJ1", WarehouseId = "W1",
            OrderDate = 今日, DueDate = 今日.AddDays(30),
            Lines = TestWorld.Lines(("P1", 30)),
        }, "受注");
        world.Do(new ShipSalesOrder
        {
            SalesOrderId = 受注, Date = 今日.AddDays(10), Lines = TestWorld.Lines(("P1", 30)),
        });
        var 請求 = world.DoAndGetId(new IssueInvoice { SalesOrderId = 受注, Date = 今日.AddDays(11) }, "請求");
        world.Do(new RecordReceipt { InvoiceId = 請求, Date = 今日.AddDays(40), Amount = 10_000 });

        var 取消受注 = world.DoAndGetId(new PlaceSalesOrder
        {
            PartnerId = "C1", WarehouseId = "W1",
            OrderDate = 今日, DueDate = 今日.AddDays(30),
            Lines = TestWorld.Lines(("P2", 5)),
        }, "受注");
        world.Do(new CancelSalesOrder { SalesOrderId = 取消受注, Reason = "先方都合のため" });

        // ---- 棚卸と要約 ----
        var 棚卸 = world.DoAndGetId(new StartStockCount { WarehouseId = "W1", Date = 今日 }, "棚卸");
        world.Do(new RecordStockCountResult { StockCountId = 棚卸, ProductId = "P1", ActualQuantity = 84 });
        world.Do(new CompleteStockCount { StockCountId = 棚卸 });
        world.Do(new SummarizeStockMovements { Before = 今日.AddDays(1) });

        // ---- 勤怠 ----
        world.Do(new RegisterCompanyHoliday { Date = new DateOnly(2026, 4, 29) });
        world.Do(new ClockIn { EmployeeId = "E1", Date = 今日, Time = new TimeOnly(9, 0) });
        world.Do(new RecordBreak { EmployeeId = "E1", Date = 今日, Minutes = 45 });
        world.Do(new ClockOut { EmployeeId = "E1", Date = 今日, Time = new TimeOnly(19, 0) });
        world.Do(new CorrectWorkDay
        {
            EmployeeId = "E1", Date = 今日, End = new TimeOnly(18, 30), Reason = "退勤時刻の打刻誤り",
        }, actor: "上長A");

        world.Do(new GrantPaidLeave { EmployeeId = "E1", FiscalYear = 2026, Days = 5 });
        var 休暇 = world.DoAndGetId(new RequestLeave
        {
            EmployeeId = "E1", Kind = LeaveKind.年次有給,
            From = 今日.AddDays(7), To = 今日.AddDays(7), Reason = "私用のため",
        }, "休暇", actor: "E1");
        world.Do(new DecideLeave { LeaveRequestId = 休暇, Approve = true, Comment = "了承" }, actor: "上長A");

        world.Do(new CloseMonthlyAttendance { EmployeeId = "E1", Month = "2026-04" }, actor: "人事B");
        world.Do(new ReopenMonthlyAttendance
        {
            EmployeeId = "E1", Month = "2026-04", Reason = "打刻漏れが判明したため",
        }, actor: "人事B");

        // ---- 工数 ----
        var 工数A = world.DoAndGetId(new LogWork
        {
            EmployeeId = "E1", ProjectId = "PJ1", Date = 今日, TaskName = "設計", Minutes = 240,
        }, "工数", actor: "E1");
        var 工数B = world.DoAndGetId(new LogWork
        {
            EmployeeId = "E1", ProjectId = "PJ1", Date = 今日, TaskName = "打合せ", Minutes = 60,
        }, "工数", actor: "E1");
        world.Do(new UpdateWorkLog { WorkLogId = 工数A, Minutes = 300, TaskName = "設計と実装" }, actor: "E1");
        world.Do(new DeleteWorkLog { WorkLogId = 工数B, Reason = "重複のため" }, actor: "E1");
        world.Do(new SubmitTimesheet { EmployeeId = "E1", Month = "2026-04" }, actor: "E1");
        world.Do(new DecideTimesheet
        {
            EmployeeId = "E1", Month = "2026-04", Approve = true, Comment = "確認済",
        }, actor: "上長A");

        // ---- 経費 ----
        var 経費 = world.DoAndGetId(new SubmitExpenseClaim
        {
            EmployeeId = "E1", Date = 今日,
            Lines =
            [
                new ExpenseLine { Category = ExpenseCategory.交通費, Amount = 1_480, Note = "客先訪問" },
                new ExpenseLine { Category = ExpenseCategory.書籍研修費, Amount = 3_300 },
            ],
        }, "経費", actor: "E1");
        world.Do(new DecideExpenseClaim { ExpenseClaimId = 経費, Approve = true }, actor: "上長A");
        world.Do(new SettleExpenseClaim { ExpenseClaimId = 経費, Date = 今日.AddDays(20) }, actor: "経理C");

        // ---- 締めくくり ----
        world.Do(new CloseProject { ProjectId = "PJ1" });
        world.Do(new RetireEmployee { EmployeeId = "E2", RetireDate = 今日.AddMonths(1) });

        return world;
    }

    [Fact]
    public void 用意されている操作をすべて一度は実行している()
    {
        var world = RunEverything();

        var 使った操作 = world.Service.History.ReadAll()
            .Select(r => r.Detail.OperationName)
            .ToHashSet(StringComparer.Ordinal);

        var 未使用 = OperationCatalog.Entries
            .Select(e => e.Name)
            .Where(name => !使った操作.Contains(name))
            .ToList();

        Assert.True(未使用.Count == 0, $"一度も実行していない操作があります: {string.Join(", ", 未使用)}");
    }

    [Fact]
    public void 全操作を通した履歴からも同じ状態に組み立て直せる()
    {
        var world = RunEverything();
        var report = world.Service.CheckIntegrity();

        Assert.True(report.RebuildMatches, report.Describe());
        Assert.True(report.SnapshotMatches, "保存点を使った結果が履歴だけの結果と一致しません。");
    }

    [Fact]
    public void 全操作を通しても各業務の数字がつじつまの合う値になる()
    {
        var world = RunEverything();
        var state = world.State;

        // 在庫: 入荷100 + 追加仕入50 - 出庫10 - 廃棄5 - 移動20 - 出荷30 = 85 → 棚卸で 84 に確定
        Assert.Equal(84m, state.StockOf("W1", "P1").Quantity);
        Assert.Equal(20m, state.StockOf("W2", "P1").Quantity);
        Assert.Equal(0m, state.StockOf("W1", "P1").ReservedQuantity);

        // 売上: 30 個 × 1000 円 ＋ 消費税
        var invoice = state.Invoices.Values.Single();
        Assert.Equal(30_000m, invoice.Subtotal);
        Assert.Equal(33_000m, invoice.Total);
        Assert.Equal(23_000m, invoice.OutstandingAmount);

        // 購買: 100 個 × 600 円 ＋ 消費税 － 支払 30,000 円
        var purchase = state.PurchaseOrders.Values.Single(o => o.Status == DocumentStatus.完了);
        Assert.Equal(66_000m, purchase.ReceivedAmount);
        Assert.Equal(36_000m, purchase.OutstandingAmount);

        // 勤怠: 9:00〜18:30 から休憩 45 分 → 525 分、時間外 45 分
        var day = state.WorkDays[WorkDay.KeyOf("E1", world.Today)];
        Assert.Equal(525, day.WorkMinutes);
        Assert.Equal(45, day.OvertimeMinutes);

        // 有給: 5 日付与、1 日取得
        Assert.Equal(4m, state.LeaveBalances[LeaveBalance.KeyOf("E1", 2026)].Remaining);

        // 工数: 300 分 → 5 時間 × 3000 円
        var log = state.WorkLogs.Values.Single();
        Assert.Equal(5m, log.Hours);
        Assert.Equal(15_000m, log.Cost);
        Assert.Equal(DocumentStatus.承認済, log.Status);

        // 経費: 1,480 ＋ 3,300
        Assert.Equal(4_780m, state.ExpenseClaims.Values.Single().Total);
        Assert.Equal(4_780m, state.Totals.ExpenseAmount.Value);
    }

    [Fact]
    public void 全操作を通したあとも全部の一覧が作れる()
    {
        var world = RunEverything();

        foreach (var report in WorkMg.Application.ReportCatalog.All)
        {
            var table = world.Service.Report(report.Name, TestWorld.Admin, null,
                new DisplayOptions { PageSize = 1000 });
            Assert.NotNull(table);
        }
    }

    [Fact]
    public void 全操作を同じ手順で流すと必ず同じ状態になる()
    {
        Assert.Equal(RunEverything().Fingerprint(), RunEverything().Fingerprint());
    }
}
