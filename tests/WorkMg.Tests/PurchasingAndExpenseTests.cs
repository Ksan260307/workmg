using WorkMg.Core;
using WorkMg.Domain;
using WorkMg.Domain.Modules;

namespace WorkMg.Tests;

/// <summary>購買（発注 → 入荷 → 支払）。</summary>
public class PurchasingTests
{
    private static TestWorld Ready() => new TestWorld().WithMasters();

    private static string PlaceOrder(TestWorld world, decimal quantity = 100)
        => world.DoAndGetId(new PlacePurchaseOrder
        {
            PartnerId = "S1", WarehouseId = "W1",
            OrderDate = world.Today, DueDate = world.Today.AddDays(14),
            Lines = TestWorld.Lines(("P1", quantity)),
        }, "発注");

    [Fact]
    public void 発注すると台帳の仕入単価が使われる()
    {
        var world = Ready();
        var id = PlaceOrder(world, 100);
        var order = world.State.PurchaseOrders[id];

        Assert.Equal(600m, order.Lines.Single().UnitPrice);
        Assert.Equal(60000m, order.Subtotal);
        Assert.Equal(66000m, order.Total);
    }

    [Fact]
    public void 入荷すると在庫が増えて未払が立つ()
    {
        var world = Ready();
        var id = PlaceOrder(world, 100);

        world.Do(new ReceiveGoods
        {
            PurchaseOrderId = id, Date = world.Today.AddDays(7), Lines = TestWorld.Lines(("P1", 100)),
        });

        var order = world.State.PurchaseOrders[id];

        Assert.Equal(100m, world.State.StockOf("W1", "P1").Quantity);
        Assert.Equal(600m, world.State.StockOf("W1", "P1").AverageCost);
        Assert.Equal(66000m, order.ReceivedAmount);
        Assert.Equal(66000m, order.OutstandingAmount);
        Assert.Equal(DocumentStatus.完了, order.Status);
    }

    [Fact]
    public void 分割入荷すると一部完了になる()
    {
        var world = Ready();
        var id = PlaceOrder(world, 100);

        world.Do(new ReceiveGoods
        {
            PurchaseOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 40)),
        });

        Assert.Equal(DocumentStatus.一部完了, world.State.PurchaseOrders[id].Status);
        Assert.Equal(60m, world.State.PurchaseOrders[id].Lines.Single().RemainingQuantity);
    }

    [Fact]
    public void 発注残を超えて入荷できない()
    {
        var world = Ready();
        var id = PlaceOrder(world, 10);

        Assert.Contains("発注残を超えています",
            world.Rejects(new ReceiveGoods
            {
                PurchaseOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 11)),
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 入荷単価を指定すると移動平均原価に反映される()
    {
        var world = Ready().WithStock("P1", 100, 600);
        var id = PlaceOrder(world, 100);

        world.Do(new ReceiveGoods
        {
            PurchaseOrderId = id, Date = world.Today,
            Lines = TestWorld.Lines("P1", 100, 800),
        });

        Assert.Equal(200m, world.State.StockOf("W1", "P1").Quantity);
        Assert.Equal(700m, world.State.StockOf("W1", "P1").AverageCost);
    }

    [Fact]
    public void 支払を登録すると未払が減る()
    {
        var world = Ready();
        var id = PlaceOrder(world, 100);
        world.Do(new ReceiveGoods
        {
            PurchaseOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 100)),
        });

        world.Do(new RecordPayment { PurchaseOrderId = id, Date = world.Today.AddDays(30), Amount = 30000 });

        Assert.Equal(36000m, world.State.PurchaseOrders[id].OutstandingAmount);
        Assert.Equal(30000m, world.State.Payments.Values.Single().Amount);
    }

    [Fact]
    public void 未払額を超える支払は登録できない()
    {
        var world = Ready();
        var id = PlaceOrder(world, 100);
        world.Do(new ReceiveGoods
        {
            PurchaseOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 100)),
        });

        Assert.Contains("未払額を超えています",
            world.Rejects(new RecordPayment
            {
                PurchaseOrderId = id, Date = world.Today, Amount = 66001,
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 入荷前は支払えない()
    {
        var world = Ready();
        var id = PlaceOrder(world, 100);

        Assert.Contains("未払の残高がありません",
            world.Rejects(new RecordPayment { PurchaseOrderId = id, Date = world.Today, Amount = 1 }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 入荷前の発注は取り消せる()
    {
        var world = Ready();
        var id = PlaceOrder(world, 100);

        world.Do(new CancelPurchaseOrder { PurchaseOrderId = id, Reason = "計画変更" });

        Assert.Equal(DocumentStatus.取消, world.State.PurchaseOrders[id].Status);
    }

    [Fact]
    public void 入荷済みの発注は取り消せない()
    {
        var world = Ready();
        var id = PlaceOrder(world, 100);
        world.Do(new ReceiveGoods
        {
            PurchaseOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 10)),
        });

        Assert.Contains("入荷済みのため取り消せません",
            world.Rejects(new CancelPurchaseOrder { PurchaseOrderId = id, Reason = "計画変更" }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 取消済みの発注には入荷できない()
    {
        var world = Ready();
        var id = PlaceOrder(world, 100);
        world.Do(new CancelPurchaseOrder { PurchaseOrderId = id, Reason = "計画変更" });

        Assert.Contains("取消済みのため入荷できません",
            world.Rejects(new ReceiveGoods
            {
                PurchaseOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 1)),
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 得意先には発注できない()
    {
        var world = Ready();

        Assert.Contains("得意先のため",
            world.Rejects(new PlacePurchaseOrder
            {
                PartnerId = "C1", WarehouseId = "W1",
                OrderDate = world.Today, DueDate = world.Today.AddDays(7),
                Lines = TestWorld.Lines(("P1", 1)),
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 買掛残を取引先ごとに集計できる()
    {
        var world = Ready();
        var id = PlaceOrder(world, 100);
        world.Do(new ReceiveGoods
        {
            PurchaseOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 100)),
        });

        Assert.Equal(66000m, PurchasingRules.OutstandingPayable(world.State, "S1"));
        Assert.Equal(0m, PurchasingRules.OutstandingPayable(world.State, "C1"));
    }
}

/// <summary>経費（申請 → 承認 → 精算）。</summary>
public class ExpenseTests
{
    private static TestWorld Ready() => new TestWorld().WithMasters();

    private static string Submit(TestWorld world, decimal amount = 5000, bool hasReceipt = true)
        => world.DoAndGetId(new SubmitExpenseClaim
        {
            EmployeeId = "E1", Date = world.Today,
            Lines =
            [
                new ExpenseLine
                {
                    Category = ExpenseCategory.交通費, Amount = amount, HasReceipt = hasReceipt, Note = "客先訪問",
                },
            ],
        }, "経費", actor: "E1");

    [Fact]
    public void 経費を申請すると合計が計算される()
    {
        var world = Ready();
        var id = world.DoAndGetId(new SubmitExpenseClaim
        {
            EmployeeId = "E1", Date = world.Today,
            Lines =
            [
                new ExpenseLine { Category = ExpenseCategory.交通費, Amount = 1_280 },
                new ExpenseLine { Category = ExpenseCategory.宿泊費, Amount = 9_800 },
            ],
        }, "経費", actor: "E1");

        var claim = world.State.ExpenseClaims[id];

        Assert.Equal(11_080m, claim.Total);
        Assert.Equal(DocumentStatus.申請中, claim.Status);
        Assert.Equal(2, claim.Lines.Length);
    }

    [Fact]
    public void 承認して精算まで進められる()
    {
        var world = Ready();
        var id = Submit(world);

        world.Do(new DecideExpenseClaim { ExpenseClaimId = id, Approve = true }, actor: "上長A");
        Assert.Equal(DocumentStatus.承認済, world.State.ExpenseClaims[id].Status);

        world.Do(new SettleExpenseClaim { ExpenseClaimId = id, Date = world.Today.AddDays(10) }, actor: "経理B");

        var claim = world.State.ExpenseClaims[id];
        Assert.Equal(DocumentStatus.完了, claim.Status);
        Assert.Equal(world.Today.AddDays(10), claim.SettledOn);
        Assert.Equal(5000m, world.State.Totals.ExpenseAmount.Value);
    }

    [Fact]
    public void 自分の申請は自分では承認できない()
    {
        var world = Ready();
        var id = Submit(world);

        Assert.Contains("自分では承認できません",
            world.Rejects(new DecideExpenseClaim { ExpenseClaimId = id, Approve = true }, actor: "E1").Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 承認前は精算できない()
    {
        var world = Ready();
        var id = Submit(world);

        Assert.Contains("承認されていないため精算できません",
            world.Rejects(new SettleExpenseClaim { ExpenseClaimId = id, Date = world.Today }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 却下した経費は精算できない()
    {
        var world = Ready();
        var id = Submit(world);
        world.Do(new DecideExpenseClaim { ExpenseClaimId = id, Approve = false, Comment = "対象外" }, actor: "上長A");

        Assert.Equal(DocumentStatus.却下, world.State.ExpenseClaims[id].Status);
        Assert.Throws<BusinessRuleException>(() =>
            world.Do(new SettleExpenseClaim { ExpenseClaimId = id, Date = world.Today }));
    }

    [Fact]
    public void 領収書がない高額の経費は申請できない()
    {
        var world = Ready();

        Assert.Contains("領収書がない明細",
            Assert.Throws<BusinessRuleException>(() => Submit(world, 5000, hasReceipt: false)).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 領収書がなくても少額なら申請できる()
    {
        var world = Ready();
        var id = Submit(world, 2500, hasReceipt: false);

        Assert.Equal(2500m, world.State.ExpenseClaims[id].Total);
    }

    [Fact]
    public void 明細が空だと申請できない()
    {
        var world = Ready();

        Assert.Contains("1 行以上",
            world.Rejects(new SubmitExpenseClaim
            {
                EmployeeId = "E1", Date = world.Today, Lines = [],
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 二重に承認できない()
    {
        var world = Ready();
        var id = Submit(world);
        world.Do(new DecideExpenseClaim { ExpenseClaimId = id, Approve = true }, actor: "上長A");

        Assert.Throws<BusinessRuleException>(() =>
            world.Do(new DecideExpenseClaim { ExpenseClaimId = id, Approve = true }, actor: "上長B"));
    }

    [Fact]
    public void 科目ごとに集計できる()
    {
        var world = Ready();
        world.Do(new SubmitExpenseClaim
        {
            EmployeeId = "E1", Date = world.Today,
            Lines =
            [
                new ExpenseLine { Category = ExpenseCategory.交通費, Amount = 1000 },
                new ExpenseLine { Category = ExpenseCategory.交通費, Amount = 2000 },
                new ExpenseLine { Category = ExpenseCategory.消耗品費, Amount = 500 },
            ],
        }, actor: "E1");

        var table = world.Service.Report("科目別経費", TestWorld.Admin);

        Assert.Equal(3000m, table.Rows.Single(r => r.Text("科目") == "交通費").Number("合計金額"));
        Assert.Equal(500m, table.Rows.Single(r => r.Text("科目") == "消耗品費").Number("合計金額"));
    }

    [Fact]
    public void 承認の記録が残る()
    {
        var world = Ready();
        var id = Submit(world);
        world.Do(new DecideExpenseClaim { ExpenseClaimId = id, Approve = true, Comment = "確認済" }, actor: "上長A");

        var trail = world.State.ExpenseClaims[id].Trail;

        Assert.Equal(2, trail.Length);
        Assert.Equal("申請", trail[0].Action);
        Assert.Equal("承認", trail[1].Action);
        Assert.Equal("上長A", trail[1].ActorId);
        Assert.Equal("確認済", trail[1].Comment);
    }
}
