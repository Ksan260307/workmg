using WorkMg.Application;
using WorkMg.Core;
using WorkMg.Domain;
using WorkMg.Domain.Modules;

namespace WorkMg.Tests;

/// <summary>
/// 互いに影響しない記録は、どの順で処理しても同じ結果になることの確認。
///
/// 処理をまとめたり分担したりすると処理順は変わる。
/// そこで結果が変わるようだと、同じ入力でも実行のたびに違う値が出てしまう。
/// </summary>
public class OrderIndependenceTests
{
    [Fact]
    public void 別々の社員の打刻は処理順を変えても同じ結果になる()
    {
        var world = new TestWorld().WithMasters();
        world.Do(new RegisterEmployee
        {
            Id = "E2", Name = "試験 次郎", DepartmentId = "D1", HourlyCost = 3500, HireDate = world.Today,
        });
        world.Do(new RegisterEmployee
        {
            Id = "E3", Name = "試験 三郎", DepartmentId = "D1", HourlyCost = 4000, HireDate = world.Today,
        });

        var rules = BusinessRules.Create();
        var baseState = world.State;
        var records = new[] { "E1", "E2", "E3" }
            .Select((id, index) => new ChangeRecord
            {
                Sequence = world.Service.LastSequence + index + 1,
                OccurredAt = world.Now,
                ActorId = "admin",
                Detail = new ClockIn { EmployeeId = id, Date = world.Today, Time = new TimeOnly(9, 0) },
            })
            .ToList();

        var result = OrderIndependenceCheck.Verify(rules, baseState, records, trials: 24);

        Assert.True(result.Consistent, result.Describe());
    }

    [Fact]
    public void 別々の商品の入庫は処理順を変えても同じ結果になる()
    {
        var world = new TestWorld().WithMasters();
        var rules = BusinessRules.Create();

        var records = new[]
            {
                new ReceiveStock { WarehouseId = "W1", ProductId = "P1", Quantity = 10, UnitCost = 600 },
                new ReceiveStock { WarehouseId = "W1", ProductId = "P2", Quantity = 20, UnitCost = 1200 },
                new ReceiveStock { WarehouseId = "W2", ProductId = "P1", Quantity = 30, UnitCost = 610 },
                new ReceiveStock { WarehouseId = "W2", ProductId = "P2", Quantity = 40, UnitCost = 1190 },
            }
            .Select((detail, index) => new ChangeRecord
            {
                Sequence = world.Service.LastSequence + index + 1,
                OccurredAt = world.Now,
                ActorId = "admin",
                Detail = detail,
            })
            .ToList();

        var result = OrderIndependenceCheck.Verify(rules, world.State, records, trials: 24);

        Assert.True(result.Consistent, result.Describe());
    }

    [Fact]
    public void 別々の案件への工数登録は処理順を変えても同じ結果になる()
    {
        var world = new TestWorld().WithMasters();
        world.Do(new RegisterProject
        {
            Id = "PJ2", Name = "案件2", BudgetAmount = 500_000, BudgetHours = 100,
            StartDate = world.Today, EndDate = world.Today.AddMonths(3),
        });

        var rules = BusinessRules.Create();
        var records = new[]
            {
                new LogWork { EmployeeId = "E1", ProjectId = "PJ1", Date = world.Today, TaskName = "設計", Minutes = 120 },
                new LogWork { EmployeeId = "E1", ProjectId = "PJ2", Date = world.Today, TaskName = "調査", Minutes = 90 },
            }
            .Select((detail, index) => new ChangeRecord
            {
                Sequence = world.Service.LastSequence + index + 1,
                OccurredAt = world.Now,
                ActorId = "admin",
                Detail = detail,
            })
            .ToList();

        var result = OrderIndependenceCheck.Verify(rules, world.State, records, trials: 16);

        Assert.True(result.Consistent, result.Describe());
    }

    [Fact]
    public void 合計は足す順を変えても同じ値になる()
    {
        var values = new[] { 0.1m, 0.2m, 12345.67m, 0.03m, 999999.99m, 0.001m, 7m };

        Assert.True(OrderIndependenceCheck.ReductionIsStable(values, v => v.Sum(), trials: 32));
    }

    [Fact]
    public void 合計は分割して計算しても同じ値になる()
    {
        var values = Enumerable.Range(1, 97).Select(i => i * 0.01m).ToList();

        Assert.True(OrderIndependenceCheck.PartitionedReductionIsStable(values, v => v.Sum()));
    }

    [Fact]
    public void 売上集計は明細の並び順に影響されない()
    {
        var world = new TestWorld();
        SampleData.Seed(world.Service);

        var invoices = world.State.Invoices.Values.ToList();
        var lines = invoices.SelectMany(i => i.Lines).ToList();

        Assert.True(OrderIndependenceCheck.ReductionIsStable(lines, ls => ls.Sum(l => l.Amount), trials: 32));
        Assert.True(OrderIndependenceCheck.PartitionedReductionIsStable(lines, ls => ls.Sum(l => l.Amount)));
    }

    [Fact]
    public void 一覧の並びは実行のたびに変わらない()
    {
        var world = new TestWorld();
        SampleData.Seed(world.Service);

        var first = world.Service.Report("在庫一覧", TestWorld.Admin);
        var second = world.Service.Report("在庫一覧", TestWorld.Admin);

        Assert.Equal(
            first.Rows.Select(r => r.Text("商品コード")),
            second.Rows.Select(r => r.Text("商品コード")));
    }
}
