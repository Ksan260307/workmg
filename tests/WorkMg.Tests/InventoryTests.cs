using WorkMg.Domain;
using WorkMg.Domain.Modules;

namespace WorkMg.Tests;

/// <summary>倉庫（入出庫・移動・引当・棚卸・移動平均原価）。</summary>
public class InventoryTests
{
    private static TestWorld Ready() => new TestWorld().WithMasters();

    [Fact]
    public void 入庫すると在庫と原価が入る()
    {
        var world = Ready();
        world.Do(new ReceiveStock { WarehouseId = "W1", ProductId = "P1", Quantity = 100, UnitCost = 600 });

        var balance = world.State.StockOf("W1", "P1");

        Assert.Equal(100m, balance.Quantity);
        Assert.Equal(600m, balance.AverageCost);
        Assert.Equal(60000m, balance.Amount);
    }

    [Fact]
    public void 単価の違う入庫で移動平均原価が更新される()
    {
        var world = Ready();
        world.Do(new ReceiveStock { WarehouseId = "W1", ProductId = "P1", Quantity = 100, UnitCost = 600 });
        world.Do(new ReceiveStock { WarehouseId = "W1", ProductId = "P1", Quantity = 100, UnitCost = 800 });

        var balance = world.State.StockOf("W1", "P1");

        Assert.Equal(200m, balance.Quantity);
        Assert.Equal(700m, balance.AverageCost);
        Assert.Equal(140000m, balance.Amount);
    }

    [Fact]
    public void 出庫しても平均原価は変わらない()
    {
        var world = Ready().WithStock("P1", 100, 600);
        world.Do(new ReceiveStock { WarehouseId = "W1", ProductId = "P1", Quantity = 100, UnitCost = 800 });
        world.Do(new IssueStock { WarehouseId = "W1", ProductId = "P1", Quantity = 50 });

        var balance = world.State.StockOf("W1", "P1");

        Assert.Equal(150m, balance.Quantity);
        Assert.Equal(700m, balance.AverageCost);
    }

    [Fact]
    public void 在庫より多くは出庫できない()
    {
        var world = Ready().WithStock("P1", 10, 600);

        Assert.Contains("在庫が足りません",
            world.Rejects(new IssueStock { WarehouseId = "W1", ProductId = "P1", Quantity = 11 }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 在庫の動きが1件ずつ記録される()
    {
        var world = Ready().WithStock("P1", 100, 600);
        world.Do(new IssueStock { WarehouseId = "W1", ProductId = "P1", Quantity = 30, Reference = "出荷001" });

        var movements = world.State.StockMovements.Values.Where(m => m.ProductId == "P1").ToList();

        Assert.Equal(2, movements.Count);
        var issue = movements.Single(m => m.Kind == StockMovementKind.出庫);
        Assert.Equal(30m, issue.Quantity);
        Assert.Equal(70m, issue.BalanceAfter);
        Assert.Equal("出荷001", issue.Reference);
        Assert.Equal(18000m, issue.Amount);
    }

    [Fact]
    public void 倉庫間の移動は原価を持ったまま動く()
    {
        var world = Ready().WithStock("P1", 100, 600);
        world.Do(new TransferStock
        {
            FromWarehouseId = "W1", ToWarehouseId = "W2", ProductId = "P1", Quantity = 40,
        });

        Assert.Equal(60m, world.State.StockOf("W1", "P1").Quantity);
        Assert.Equal(40m, world.State.StockOf("W2", "P1").Quantity);
        Assert.Equal(600m, world.State.StockOf("W2", "P1").AverageCost);
    }

    [Fact]
    public void 同じ倉庫へは移動できない()
    {
        var world = Ready().WithStock();

        Assert.Contains("同じ倉庫",
            world.Rejects(new TransferStock
            {
                FromWarehouseId = "W1", ToWarehouseId = "W1", ProductId = "P1", Quantity = 1,
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 在庫を押さえると引当可能数が減る()
    {
        var world = Ready().WithStock("P1", 100, 600);
        world.Do(new ReserveStock { WarehouseId = "W1", ProductId = "P1", Quantity = 30 });

        var balance = world.State.StockOf("W1", "P1");

        Assert.Equal(100m, balance.Quantity);
        Assert.Equal(30m, balance.ReservedQuantity);
        Assert.Equal(70m, balance.AvailableQuantity);
    }

    [Fact]
    public void 引当可能数を超えて押さえられない()
    {
        var world = Ready().WithStock("P1", 100, 600);
        world.Do(new ReserveStock { WarehouseId = "W1", ProductId = "P1", Quantity = 80 });

        Assert.Contains("引き当てられる在庫が足りません",
            world.Rejects(new ReserveStock { WarehouseId = "W1", ProductId = "P1", Quantity = 30 }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 押さえた在庫を戻せる()
    {
        var world = Ready().WithStock("P1", 100, 600);
        world.Do(new ReserveStock { WarehouseId = "W1", ProductId = "P1", Quantity = 30 });
        world.Do(new ReleaseStockReservation { WarehouseId = "W1", ProductId = "P1", Quantity = 30 });

        Assert.Equal(0m, world.State.StockOf("W1", "P1").ReservedQuantity);
    }

    [Fact]
    public void 廃棄すると在庫が減り理由が残る()
    {
        var world = Ready().WithStock("P1", 100, 600);
        world.Do(new ScrapStock { WarehouseId = "W1", ProductId = "P1", Quantity = 5, Reason = "破損のため" });

        Assert.Equal(95m, world.State.StockOf("W1", "P1").Quantity);
        Assert.Contains(world.State.StockMovements.Values,
            m => m.Kind == StockMovementKind.廃棄出庫 && m.Reference == "破損のため");
    }

    [Fact]
    public void 棚卸で差異を確定すると在庫が実地数量になる()
    {
        var world = Ready().WithStock("P1", 100, 600);
        var id = world.DoAndGetId(new StartStockCount { WarehouseId = "W1", Date = world.Today }, "棚卸");

        world.Do(new RecordStockCountResult { StockCountId = id, ProductId = "P1", ActualQuantity = 97 });
        world.Do(new CompleteStockCount { StockCountId = id });

        Assert.Equal(97m, world.State.StockOf("W1", "P1").Quantity);
        Assert.Equal(DocumentStatus.完了, world.State.StockCounts[id].Status);
        Assert.Contains(world.State.StockMovements.Values,
            m => m.Kind == StockMovementKind.棚卸調整 && m.Quantity == 3m);
    }

    [Fact]
    public void 棚卸の帳簿数量は開始時点で控えられる()
    {
        var world = Ready().WithStock("P1", 100, 600);
        var id = world.DoAndGetId(new StartStockCount { WarehouseId = "W1", Date = world.Today }, "棚卸");

        Assert.Equal(100m, world.State.StockCounts[id].Lines.Single(l => l.ProductId == "P1").BookQuantity);
    }

    [Fact]
    public void 同じ倉庫で棚卸を二重に始められない()
    {
        var world = Ready().WithStock();
        world.Do(new StartStockCount { WarehouseId = "W1", Date = world.Today });

        Assert.Contains("進行中の棚卸",
            world.Rejects(new StartStockCount { WarehouseId = "W1", Date = world.Today }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 確定した棚卸には入力できない()
    {
        var world = Ready().WithStock();
        var id = world.DoAndGetId(new StartStockCount { WarehouseId = "W1", Date = world.Today }, "棚卸");
        world.Do(new CompleteStockCount { StockCountId = id });

        Assert.Contains("確定済み",
            world.Rejects(new RecordStockCountResult
            {
                StockCountId = id, ProductId = "P1", ActualQuantity = 50,
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 安全在庫を下回ると発注推奨に出る()
    {
        var world = Ready().WithStock("P1", 3, 600); // 安全在庫は 5

        var table = world.Service.Report("発注推奨", TestWorld.Admin);
        var row = table.Rows.Single(r => r.Text("商品コード") == "P1");

        Assert.Equal(2m, row.Number("不足数"));
        Assert.Equal(1200m, row.Number("推奨発注金額"));
    }

    [Fact]
    public void 古い入出庫を要約にまとめても在庫数は変わらない()
    {
        var world = Ready();
        for (var i = 0; i < 5; i++)
        {
            world.Do(new ReceiveStock
            {
                WarehouseId = "W1", ProductId = "P1", Quantity = 10, UnitCost = 600, Reference = $"入庫{i}",
            });
        }

        var 在庫数 = world.State.StockOf("W1", "P1").Quantity;
        var 明細件数 = world.State.StockMovements.Count;

        world.Do(new SummarizeStockMovements { Before = world.Today.AddDays(1) });

        Assert.Equal(在庫数, world.State.StockOf("W1", "P1").Quantity);
        Assert.True(world.State.StockMovements.Count < 明細件数);
        Assert.Contains(world.State.StockMovements.Values, m => m.IsSummary && m.Quantity == 50m);
    }

    [Fact]
    public void 要約にまとめる基準日は記録に残るので何度でも同じ結果になる()
    {
        var world = Ready();
        for (var i = 0; i < 3; i++)
        {
            world.Do(new ReceiveStock { WarehouseId = "W1", ProductId = "P1", Quantity = 10, UnitCost = 600 });
        }

        world.Do(new SummarizeStockMovements { Before = world.Today.AddDays(1) });

        var report = world.Service.CheckIntegrity();
        Assert.True(report.RebuildMatches, report.Describe());
        Assert.Equal(world.Today.AddDays(1), world.State.Summary.MovementSummaryBefore);
    }

    [Fact]
    public void 登録していない倉庫や商品は扱えない()
    {
        var world = Ready();

        world.Rejects(new ReceiveStock { WarehouseId = "無い倉庫", ProductId = "P1", Quantity = 1, UnitCost = 1 });
        world.Rejects(new ReceiveStock { WarehouseId = "W1", ProductId = "無い商品", Quantity = 1, UnitCost = 1 });
    }

    [Fact]
    public void 数量に0以下は指定できない()
    {
        var world = Ready().WithStock();

        world.Rejects(new ReceiveStock { WarehouseId = "W1", ProductId = "P1", Quantity = 0, UnitCost = 600 });
        world.Rejects(new IssueStock { WarehouseId = "W1", ProductId = "P1", Quantity = -1 });
    }
}
