using WorkMg.Domain;
using WorkMg.Domain.Modules;

namespace WorkMg.Tests;

/// <summary>売上（見積 → 受注 → 出荷 → 請求 → 入金）。</summary>
public class SalesTests
{
    private static TestWorld Ready() => new TestWorld().WithMasters().WithStock("P1", 100, 600);

    private static string PlaceOrder(TestWorld world, decimal quantity = 10)
        => world.DoAndGetId(new PlaceSalesOrder
        {
            PartnerId = "C1", WarehouseId = "W1",
            OrderDate = world.Today, DueDate = world.Today.AddDays(30),
            Lines = TestWorld.Lines(("P1", quantity)),
        }, "受注");

    [Fact]
    public void 見積を作ると合計と消費税が計算される()
    {
        var world = Ready();
        var id = world.DoAndGetId(new CreateQuotation
        {
            PartnerId = "C1", Date = world.Today, ValidUntil = world.Today.AddDays(30),
            Lines = TestWorld.Lines(("P1", 10)),
        }, "見積");

        var quotation = world.State.Quotations[id];

        Assert.Equal(10000m, quotation.Subtotal);
        Assert.Equal(1000m, quotation.Tax);
        Assert.Equal(11000m, quotation.Total);
        Assert.Equal(DocumentStatus.申請中, quotation.Status);
    }

    [Fact]
    public void 見積の受注と失注を登録できる()
    {
        var world = Ready();
        var 受注分 = world.DoAndGetId(new CreateQuotation
        {
            PartnerId = "C1", Date = world.Today, ValidUntil = world.Today.AddDays(30),
            Lines = TestWorld.Lines(("P1", 1)),
        }, "見積");
        var 失注分 = world.DoAndGetId(new CreateQuotation
        {
            PartnerId = "C1", Date = world.Today, ValidUntil = world.Today.AddDays(30),
            Lines = TestWorld.Lines(("P2", 1)),
        }, "見積");

        world.Do(new DecideQuotation { QuotationId = 受注分, Accepted = true });
        world.Do(new DecideQuotation { QuotationId = 失注分, Accepted = false, Comment = "他社に決定" });

        Assert.Equal(DocumentStatus.完了, world.State.Quotations[受注分].Status);
        Assert.Equal(DocumentStatus.却下, world.State.Quotations[失注分].Status);
    }

    [Fact]
    public void 有効期限が見積日より前だと作れない()
    {
        var world = Ready();
        Assert.Contains("有効期限",
            world.Rejects(new CreateQuotation
            {
                PartnerId = "C1", Date = world.Today, ValidUntil = world.Today.AddDays(-1),
                Lines = TestWorld.Lines(("P1", 1)),
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 受注すると在庫が押さえられる()
    {
        var world = Ready();
        PlaceOrder(world, 30);

        var balance = world.State.StockOf("W1", "P1");
        Assert.Equal(30m, balance.ReservedQuantity);
        Assert.Equal(70m, balance.AvailableQuantity);
        Assert.Equal(100m, balance.Quantity);
    }

    [Fact]
    public void 在庫が足りなくても受注はできる()
    {
        var world = Ready();
        PlaceOrder(world, 250);

        var balance = world.State.StockOf("W1", "P1");
        Assert.Equal(100m, balance.ReservedQuantity);
        Assert.Equal(250m, world.State.SalesOrders.Values.Single().Lines.Single().Quantity);
    }

    [Fact]
    public void 出荷すると在庫が減り受注残も減る()
    {
        var world = Ready();
        var id = PlaceOrder(world, 30);

        world.Do(new ShipSalesOrder
        {
            SalesOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 20)),
        });

        var order = world.State.SalesOrders[id];
        var balance = world.State.StockOf("W1", "P1");

        Assert.Equal(DocumentStatus.一部完了, order.Status);
        Assert.Equal(10m, order.Lines.Single().RemainingQuantity);
        Assert.Equal(80m, balance.Quantity);
        Assert.Equal(10m, balance.ReservedQuantity);
    }

    [Fact]
    public void 全部出荷すると受注が完了になる()
    {
        var world = Ready();
        var id = PlaceOrder(world, 30);

        world.Do(new ShipSalesOrder
        {
            SalesOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 30)),
        });

        Assert.Equal(DocumentStatus.完了, world.State.SalesOrders[id].Status);
        Assert.Equal(0m, world.State.StockOf("W1", "P1").ReservedQuantity);
    }

    [Fact]
    public void 受注残を超えて出荷できない()
    {
        var world = Ready();
        var id = PlaceOrder(world, 10);

        Assert.Contains("受注残を超えています",
            world.Rejects(new ShipSalesOrder
            {
                SalesOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 11)),
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 受注にない商品は出荷できない()
    {
        var world = Ready();
        var id = PlaceOrder(world);

        Assert.Contains("明細がありません",
            world.Rejects(new ShipSalesOrder
            {
                SalesOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P2", 1)),
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 出荷には原価が記録される()
    {
        var world = Ready();
        var id = PlaceOrder(world, 10);
        world.Do(new ShipSalesOrder
        {
            SalesOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 10)),
        });

        var shipment = world.State.Shipments.Values.Single();
        Assert.Equal(6000m, shipment.CostAmount);
        Assert.Equal(600m, shipment.Lines.Single().UnitCost);
    }

    [Fact]
    public void 出荷済みの受注は取り消せない()
    {
        var world = Ready();
        var id = PlaceOrder(world, 10);
        world.Do(new ShipSalesOrder
        {
            SalesOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 5)),
        });

        Assert.Contains("出荷済みのため取り消せません",
            world.Rejects(new CancelSalesOrder { SalesOrderId = id, Reason = "先方都合" }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 受注を取り消すと押さえた在庫が戻る()
    {
        var world = Ready();
        var id = PlaceOrder(world, 30);

        world.Do(new CancelSalesOrder { SalesOrderId = id, Reason = "先方都合" });

        Assert.Equal(DocumentStatus.取消, world.State.SalesOrders[id].Status);
        Assert.Equal(0m, world.State.StockOf("W1", "P1").ReservedQuantity);
    }

    [Fact]
    public void 出荷した分だけ請求できる()
    {
        var world = Ready();
        var id = PlaceOrder(world, 30);
        world.Do(new ShipSalesOrder
        {
            SalesOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 20)),
        });

        var invoiceId = world.DoAndGetId(new IssueInvoice { SalesOrderId = id, Date = world.Today }, "請求");
        var invoice = world.State.Invoices[invoiceId];

        Assert.Equal(20m, invoice.Lines.Single().Quantity);
        Assert.Equal(20000m, invoice.Subtotal);
        Assert.Equal(22000m, invoice.Total);
        Assert.Equal(22000m, invoice.OutstandingAmount);
    }

    [Fact]
    public void 同じ出荷分を二重に請求できない()
    {
        var world = Ready();
        var id = PlaceOrder(world, 10);
        world.Do(new ShipSalesOrder
        {
            SalesOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 10)),
        });
        world.Do(new IssueInvoice { SalesOrderId = id, Date = world.Today });

        Assert.Contains("請求できる出荷済みの数量がありません",
            world.Rejects(new IssueInvoice { SalesOrderId = id, Date = world.Today }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 追加で出荷した分は次の請求に載る()
    {
        var world = Ready();
        var id = PlaceOrder(world, 30);

        world.Do(new ShipSalesOrder
        {
            SalesOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 10)),
        });
        world.Do(new IssueInvoice { SalesOrderId = id, Date = world.Today });

        world.Do(new ShipSalesOrder
        {
            SalesOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 20)),
        });
        var second = world.DoAndGetId(new IssueInvoice { SalesOrderId = id, Date = world.Today }, "請求");

        Assert.Equal(20m, world.State.Invoices[second].Lines.Single().Quantity);
        Assert.Equal(2, world.State.Invoices.Count);
    }

    [Fact]
    public void 入金を登録すると未入金額が減る()
    {
        var world = Ready();
        var id = PlaceOrder(world, 10);
        world.Do(new ShipSalesOrder
        {
            SalesOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 10)),
        });
        var invoiceId = world.DoAndGetId(new IssueInvoice { SalesOrderId = id, Date = world.Today }, "請求");

        world.Do(new RecordReceipt { InvoiceId = invoiceId, Date = world.Today.AddDays(30), Amount = 5000 });

        var invoice = world.State.Invoices[invoiceId];
        Assert.Equal(5000m, invoice.PaidAmount);
        Assert.Equal(6000m, invoice.OutstandingAmount);
        Assert.Equal(DocumentStatus.一部完了, invoice.Status);
    }

    [Fact]
    public void 全額入金すると請求が完了になる()
    {
        var world = Ready();
        var id = PlaceOrder(world, 10);
        world.Do(new ShipSalesOrder
        {
            SalesOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 10)),
        });
        var invoiceId = world.DoAndGetId(new IssueInvoice { SalesOrderId = id, Date = world.Today }, "請求");

        world.Do(new RecordReceipt { InvoiceId = invoiceId, Date = world.Today, Amount = 11000 });

        Assert.Equal(DocumentStatus.完了, world.State.Invoices[invoiceId].Status);
        Assert.Equal(0m, world.State.Invoices[invoiceId].OutstandingAmount);
    }

    [Fact]
    public void 未入金額を超える入金は登録できない()
    {
        var world = Ready();
        var id = PlaceOrder(world, 10);
        world.Do(new ShipSalesOrder
        {
            SalesOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 10)),
        });
        var invoiceId = world.DoAndGetId(new IssueInvoice { SalesOrderId = id, Date = world.Today }, "請求");

        Assert.Contains("未入金額を超えています",
            world.Rejects(new RecordReceipt
            {
                InvoiceId = invoiceId, Date = world.Today, Amount = 11001,
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 与信限度額を超える受注はできない()
    {
        var world = new TestWorld().WithMasters().WithStock("P1", 1000, 600);
        world.Do(new RegisterPartner
        {
            Id = "C9", Name = "限度額つき得意先", Kind = PartnerKind.得意先, CreditLimit = 50_000,
        });

        Assert.Contains("与信限度額を超えます",
            world.Rejects(new PlaceSalesOrder
            {
                PartnerId = "C9", WarehouseId = "W1",
                OrderDate = world.Today, DueDate = world.Today.AddDays(30),
                Lines = TestWorld.Lines(("P1", 100)),
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 仕入先には売れない()
    {
        var world = Ready();

        Assert.Contains("仕入先のため",
            world.Rejects(new PlaceSalesOrder
            {
                PartnerId = "S1", WarehouseId = "W1",
                OrderDate = world.Today, DueDate = world.Today.AddDays(30),
                Lines = TestWorld.Lines(("P1", 1)),
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 納期が受注日より前だと受け付けない()
    {
        var world = Ready();

        Assert.Contains("納期は受注日以降",
            world.Rejects(new PlaceSalesOrder
            {
                PartnerId = "C1", WarehouseId = "W1",
                OrderDate = world.Today, DueDate = world.Today.AddDays(-1),
                Lines = TestWorld.Lines(("P1", 1)),
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 同じ商品を明細に重複させられない()
    {
        var world = Ready();

        Assert.Contains("重複しています",
            world.Rejects(new PlaceSalesOrder
            {
                PartnerId = "C1", WarehouseId = "W1",
                OrderDate = world.Today, DueDate = world.Today.AddDays(30),
                Lines = TestWorld.Lines(("P1", 1), ("P1", 2)),
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 明細が空だと受け付けない()
    {
        var world = Ready();

        Assert.Contains("明細を 1 行以上",
            world.Rejects(new PlaceSalesOrder
            {
                PartnerId = "C1", WarehouseId = "W1",
                OrderDate = world.Today, DueDate = world.Today.AddDays(30),
                Lines = [],
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 単価を指定すると台帳の単価より優先される()
    {
        var world = Ready();
        var id = world.DoAndGetId(new PlaceSalesOrder
        {
            PartnerId = "C1", WarehouseId = "W1",
            OrderDate = world.Today, DueDate = world.Today.AddDays(30),
            Lines = TestWorld.Lines("P1", 10, 900),
        }, "受注");

        Assert.Equal(9000m, world.State.SalesOrders[id].Subtotal);
    }

    [Fact]
    public void 売上の累計は入金や取消では減らない()
    {
        var world = Ready();
        var id = PlaceOrder(world, 10);
        world.Do(new ShipSalesOrder
        {
            SalesOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 10)),
        });
        world.Do(new IssueInvoice { SalesOrderId = id, Date = world.Today });

        var 累計 = world.State.Totals.SalesAmount.Value;
        Assert.Equal(11000m, 累計);

        var second = PlaceOrder(world, 5);
        world.Do(new CancelSalesOrder { SalesOrderId = second, Reason = "先方都合" });

        Assert.Equal(累計, world.State.Totals.SalesAmount.Value);
    }
}
