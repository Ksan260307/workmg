using System.Collections.Immutable;
using WorkMg.Core;
using WorkMg.Domain;
using WorkMg.Domain.Modules;

namespace WorkMg.Application;

/// <summary>
/// 動作確認用の初期データ。
/// 日付や金額はすべて引数で決まるので、何度実行しても同じ結果になる。
/// </summary>
public static class SampleData
{
    /// <summary>基準日。ここを起点にサンプルの日付を組み立てる。</summary>
    public static readonly DateOnly BaseDate = new(2026, 4, 1);

    public static readonly DateTimeOffset BaseTime =
        new(2026, 4, 1, 9, 0, 0, TimeSpan.FromHours(9));

    /// <summary>台帳と一通りの取引を登録する。</summary>
    public static void Seed(BusinessService service)
    {
        var actor = "admin";
        var at = BaseTime;

        DateTimeOffset Next()
        {
            at = at.AddMinutes(1);
            return at;
        }

        // 伝票番号は登録した順に自動で決まるので、登録結果から受け取って使う。
        string Do(ChangeDetail detail, string prefix = "")
        {
            var record = service.Submit(detail, Next(), actor);
            return prefix.Length == 0 ? string.Empty : $"{prefix}-{record.Sequence:D8}";
        }

        // 台帳
        Do(new RegisterDepartment { Id = "D100", Name = "営業部" });
        Do(new RegisterDepartment { Id = "D200", Name = "開発部" });
        Do(new RegisterDepartment { Id = "D300", Name = "管理部" });

        Do(new RegisterEmployee
        {
            Id = "E001", Name = "山田 太郎", DepartmentId = "D100", HourlyCost = 4000,
            HireDate = new DateOnly(2020, 4, 1), Roles = [AccessPolicies.Sales],
        });
        Do(new RegisterEmployee
        {
            Id = "E002", Name = "佐藤 花子", DepartmentId = "D200", HourlyCost = 5000,
            HireDate = new DateOnly(2019, 4, 1), Roles = [AccessPolicies.Member],
        });
        Do(new RegisterEmployee
        {
            Id = "E003", Name = "鈴木 一郎", DepartmentId = "D300", HourlyCost = 3500,
            HireDate = new DateOnly(2022, 10, 1), Roles = [AccessPolicies.Accounting],
        });
        Do(new RegisterEmployee
        {
            Id = "E004", Name = "田中 二郎", DepartmentId = "D200", HourlyCost = 4500,
            StartTime = new TimeOnly(10, 0), EndTime = new TimeOnly(19, 0),
            HireDate = new DateOnly(2023, 4, 1), Roles = [AccessPolicies.Member],
        });

        Do(new RegisterPartner
        {
            Id = "C001", Name = "株式会社あおぞら商事", Kind = PartnerKind.得意先,
            ClosingDay = 31, PaymentTermDays = 30, CreditLimit = 10_000_000,
        });
        Do(new RegisterPartner
        {
            Id = "C002", Name = "みどり工業株式会社", Kind = PartnerKind.得意先,
            ClosingDay = 20, PaymentTermDays = 45, CreditLimit = 5_000_000,
        });
        Do(new RegisterPartner { Id = "S001", Name = "北山部品株式会社", Kind = PartnerKind.仕入先 });
        Do(new RegisterPartner { Id = "S002", Name = "西川マテリアル", Kind = PartnerKind.両方 });

        Do(new RegisterProduct
        {
            Id = "P001", Name = "標準ユニット A", Unit = "台",
            SalesPrice = 48_000, PurchasePrice = 30_000, SafetyStock = 20,
        });
        Do(new RegisterProduct
        {
            Id = "P002", Name = "標準ユニット B", Unit = "台",
            SalesPrice = 72_000, PurchasePrice = 45_000, SafetyStock = 10,
        });
        Do(new RegisterProduct
        {
            Id = "P003", Name = "交換部品セット", Unit = "式",
            SalesPrice = 12_000, PurchasePrice = 7_000, SafetyStock = 50,
        });

        Do(new RegisterWarehouse { Id = "W01", Name = "本社倉庫" });
        Do(new RegisterWarehouse { Id = "W02", Name = "西日本倉庫" });

        Do(new RegisterProject
        {
            Id = "PJ001", Name = "あおぞら商事 更新案件", PartnerId = "C001",
            BudgetAmount = 3_000_000, BudgetHours = 600,
            StartDate = BaseDate, EndDate = BaseDate.AddMonths(6),
        });
        Do(new RegisterProject
        {
            Id = "PJ002", Name = "社内基盤整備", BudgetAmount = 1_200_000, BudgetHours = 300,
            StartDate = BaseDate, EndDate = BaseDate.AddMonths(12),
        });

        // 購買 → 入荷（在庫を作る）
        var purchaseOrderId = Do(new PlacePurchaseOrder
        {
            PartnerId = "S001", WarehouseId = "W01",
            OrderDate = BaseDate, DueDate = BaseDate.AddDays(14),
            Lines =
            [
                new LineInput { ProductId = "P001", Quantity = 50 },
                new LineInput { ProductId = "P002", Quantity = 30 },
                new LineInput { ProductId = "P003", Quantity = 100 },
            ],
        }, "発注");
        Do(new ReceiveGoods
        {
            PurchaseOrderId = purchaseOrderId, Date = BaseDate.AddDays(10),
            Lines =
            [
                new LineInput { ProductId = "P001", Quantity = 50 },
                new LineInput { ProductId = "P002", Quantity = 30 },
                new LineInput { ProductId = "P003", Quantity = 100 },
            ],
        });
        Do(new RecordPayment
        {
            PurchaseOrderId = purchaseOrderId, Date = BaseDate.AddDays(40), Amount = 1_000_000,
        });

        // 売上（見積 → 受注 → 出荷 → 請求 → 入金）
        var quotationId = Do(new CreateQuotation
        {
            PartnerId = "C001", Date = BaseDate.AddDays(5), ValidUntil = BaseDate.AddDays(35),
            Lines =
            [
                new LineInput { ProductId = "P001", Quantity = 10 },
                new LineInput { ProductId = "P003", Quantity = 20 },
            ],
        }, "見積");
        Do(new DecideQuotation { QuotationId = quotationId, Accepted = true });
        var salesOrderId = Do(new PlaceSalesOrder
        {
            PartnerId = "C001", QuotationId = quotationId, ProjectId = "PJ001", WarehouseId = "W01",
            OrderDate = BaseDate.AddDays(12), DueDate = BaseDate.AddDays(30),
            Lines =
            [
                new LineInput { ProductId = "P001", Quantity = 10 },
                new LineInput { ProductId = "P003", Quantity = 20 },
            ],
        }, "受注");
        Do(new ShipSalesOrder
        {
            SalesOrderId = salesOrderId, Date = BaseDate.AddDays(20),
            Lines =
            [
                new LineInput { ProductId = "P001", Quantity = 6 },
                new LineInput { ProductId = "P003", Quantity = 20 },
            ],
        });
        var invoiceId = Do(new IssueInvoice { SalesOrderId = salesOrderId, Date = BaseDate.AddDays(21) }, "請求");
        Do(new RecordReceipt { InvoiceId = invoiceId, Date = BaseDate.AddDays(50), Amount = 300_000 });

        Do(new PlaceSalesOrder
        {
            PartnerId = "C002", WarehouseId = "W01",
            OrderDate = BaseDate.AddDays(15), DueDate = BaseDate.AddDays(45),
            Lines = [new LineInput { ProductId = "P002", Quantity = 5 }],
        });

        // 倉庫（倉庫間移動）
        Do(new TransferStock
        {
            FromWarehouseId = "W01", ToWarehouseId = "W02", ProductId = "P001", Quantity = 10,
        });

        // 勤怠
        for (var day = 0; day < 5; day++)
        {
            var date = BaseDate.AddDays(day);
            if (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                continue;
            }

            foreach (var employee in new[] { "E001", "E002", "E003" })
            {
                Do(new ClockIn { EmployeeId = employee, Date = date, Time = new TimeOnly(9, 0) });
                Do(new ClockOut
                {
                    EmployeeId = employee, Date = date,
                    Time = employee == "E002" ? new TimeOnly(20, 30) : new TimeOnly(18, 0),
                });
            }
        }

        Do(new GrantPaidLeave { EmployeeId = "E002", FiscalYear = 2026, Days = 20 });
        Do(new RequestLeave
        {
            EmployeeId = "E002", Kind = LeaveKind.年次有給,
            From = BaseDate.AddDays(21), To = BaseDate.AddDays(21), Reason = "私用のため",
        });

        // 工数
        for (var day = 0; day < 5; day++)
        {
            var date = BaseDate.AddDays(day);
            if (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                continue;
            }

            Do(new LogWork
            {
                EmployeeId = "E002", ProjectId = "PJ001", Date = date,
                TaskName = "設計・実装", Minutes = 300,
            });
            Do(new LogWork
            {
                EmployeeId = "E002", ProjectId = "PJ002", Date = date,
                TaskName = "社内整備", Minutes = 120, Billable = false,
            });
        }

        // 経費
        Do(new SubmitExpenseClaim
        {
            EmployeeId = "E001", Date = BaseDate.AddDays(6),
            Lines =
            [
                new ExpenseLine { Category = ExpenseCategory.交通費, Amount = 2_480, Note = "客先訪問" },
                new ExpenseLine { Category = ExpenseCategory.接待交際費, Amount = 18_000, Note = "打合せ会食" },
            ],
        });
    }

    /// <summary>試験で使う、最小構成の台帳だけを登録する。</summary>
    public static void SeedMasters(BusinessService service, string actor = "admin")
    {
        var at = BaseTime;
        DateTimeOffset Next()
        {
            at = at.AddMinutes(1);
            return at;
        }

        void Do(ChangeDetail detail) => service.Submit(detail, Next(), actor);

        Do(new RegisterDepartment { Id = "D1", Name = "本部" });
        Do(new RegisterEmployee
        {
            Id = "E1", Name = "試験 太郎", DepartmentId = "D1", HourlyCost = 3000,
            HireDate = BaseDate,
        });
        Do(new RegisterPartner { Id = "C1", Name = "得意先1", Kind = PartnerKind.得意先 });
        Do(new RegisterPartner { Id = "S1", Name = "仕入先1", Kind = PartnerKind.仕入先 });
        Do(new RegisterProduct
        {
            Id = "P1", Name = "商品1", SalesPrice = 1000, PurchasePrice = 600, SafetyStock = 5,
        });
        Do(new RegisterProduct
        {
            Id = "P2", Name = "商品2", SalesPrice = 2000, PurchasePrice = 1200,
        });
        Do(new RegisterWarehouse { Id = "W1", Name = "倉庫1" });
        Do(new RegisterWarehouse { Id = "W2", Name = "倉庫2" });
        Do(new RegisterProject
        {
            Id = "PJ1", Name = "案件1", PartnerId = "C1",
            BudgetAmount = 1_000_000, BudgetHours = 200,
            StartDate = BaseDate, EndDate = BaseDate.AddMonths(6),
        });
    }
}
