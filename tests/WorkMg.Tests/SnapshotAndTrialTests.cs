using WorkMg.Application;
using WorkMg.Core;
using WorkMg.Domain;
using WorkMg.Domain.Modules;

namespace WorkMg.Tests;

/// <summary>
/// 保存点は「速く読み込むための控え」でしかなく、捨てても正しさが変わらないことの確認。
/// </summary>
public class SnapshotTests
{
    private static (RecordEngine<BusinessState> Engine, InMemorySnapshotStore<BusinessState> Snapshots) Build(int interval)
    {
        var rules = BusinessRules.Create();
        var store = new InMemoryRecordStore(new LogHeader
        {
            Compatibility = rules.Compatibility,
            Audit = AuditInfo.Create("1.0.0", SampleData.BaseTime),
        });

        var snapshots = new InMemorySnapshotStore<BusinessState>(interval);
        return (RecordEngine<BusinessState>.Open(rules, store, snapshots), snapshots);
    }

    private static void Fill(RecordEngine<BusinessState> engine, int count)
    {
        var at = SampleData.BaseTime;
        engine.Record(new RegisterDepartment { Id = "D1", Name = "本部" }, at, "admin");

        for (var i = 0; i < count; i++)
        {
            at = at.AddMinutes(1);
            engine.Record(
                new RegisterProduct { Id = $"P{i:D3}", Name = $"商品{i}", SalesPrice = 100 + i, PurchasePrice = 60 + i },
                at, "admin");
        }
    }

    [Fact]
    public void 保存点から再開しても履歴だけの計算と同じ結果になる()
    {
        var (engine, _) = Build(interval: 10);
        Fill(engine, 45);

        var withSnapshots = StateFingerprint.Of(engine.RebuildUsingSnapshots(engine.LastSequence));
        var fromHistory = StateFingerprint.Of(engine.RebuildFromHistory(engine.LastSequence));

        Assert.Equal(fromHistory, withSnapshots);
    }

    [Fact]
    public void 保存点を捨てても正しい状態に戻せる()
    {
        var (engine, _) = Build(interval: 10);
        Fill(engine, 45);
        var before = engine.Fingerprint();

        engine.DiscardSnapshots();
        engine.ReloadFromHistory();

        Assert.Equal(before, engine.Fingerprint());
    }

    [Fact]
    public void 版が合わない保存点は捨てられる()
    {
        var (engine, snapshots) = Build(interval: 10);
        Fill(engine, 20);
        var 正しい状態 = engine.Fingerprint();

        // 別の版で作られた保存点が混ざっている状況を作る。
        snapshots.Save(new Snapshot<BusinessState>
        {
            Sequence = engine.LastSequence,
            State = BusinessState.Empty,
            Compatibility = CompatibilityKey.Exact("9.9", "9.9", "9.9", "別の桁"),
        });

        var rebuilt = StateFingerprint.Of(engine.RebuildUsingSnapshots(engine.LastSequence));

        Assert.Equal(正しい状態, rebuilt);
    }

    [Fact]
    public void 保存点を作らない設定でも動く()
    {
        var (engine, _) = Build(interval: 0);
        Fill(engine, 12);

        Assert.Equal(
            StateFingerprint.Of(engine.RebuildFromHistory(engine.LastSequence)),
            engine.Fingerprint());
    }

    [Fact]
    public void 保存点の間隔に負の値は指定できない()
        => Assert.Throws<ArgumentOutOfRangeException>(() => new InMemorySnapshotStore<BusinessState>(-1));
}

/// <summary>
/// 試算（もしこうしたらどうなるか）が、本番の履歴と状態に一切触れないことの確認。
/// </summary>
public class TrialRunTests
{
    [Fact]
    public void 試算しても本番の状態は変わらない()
    {
        var world = new TestWorld().WithMasters().WithStock();
        var before = world.Fingerprint();
        var beforeCount = world.Service.History.ReadAll().Count;

        var result = world.Service.Trial(
            [
                new PlaceSalesOrder
                {
                    PartnerId = "C1", WarehouseId = "W1",
                    OrderDate = world.Today, DueDate = world.Today.AddDays(30),
                    Lines = TestWorld.Lines(("P1", 10)),
                },
            ],
            world.Now,
            "admin");

        Assert.Equal(1, result.AppliedCount);
        Assert.Equal(before, world.Fingerprint());
        Assert.Equal(beforeCount, world.Service.History.ReadAll().Count);
    }

    [Fact]
    public void 試算した結果は試算用の状態にだけ反映される()
    {
        var world = new TestWorld().WithMasters().WithStock();

        var result = world.Service.Trial(
            [
                new PlaceSalesOrder
                {
                    PartnerId = "C1", WarehouseId = "W1",
                    OrderDate = world.Today, DueDate = world.Today.AddDays(30),
                    Lines = TestWorld.Lines(("P1", 10)),
                },
            ],
            world.Now,
            "admin");

        Assert.Single(result.State.SalesOrders);
        Assert.Empty(world.State.SalesOrders);
    }

    [Fact]
    public void 上限を超えた分は次回へ持ち越す()
    {
        var world = new TestWorld().WithMasters();

        var details = Enumerable.Range(0, 20)
            .Select(i => (ChangeDetail)new RegisterProduct
            {
                Id = $"X{i:D3}", Name = $"試算商品{i}", SalesPrice = 100, PurchasePrice = 50,
            })
            .ToList();

        var result = world.Service.Trial(
            details, world.Now, "admin", new TrialBudget { MaxRecords = 5 });

        Assert.Equal(5, result.AppliedCount);
        Assert.True(result.BudgetReached);
        Assert.Equal(15, result.Carried.Count);
    }

    [Fact]
    public void 時間の上限に達したら止まる()
    {
        var world = new TestWorld().WithMasters();
        var details = Enumerable.Range(0, 50)
            .Select(i => (ChangeDetail)new RegisterProduct { Id = $"Y{i:D3}", Name = $"商品{i}" })
            .ToList();

        var elapsed = TimeSpan.Zero;
        var records = details.Select((d, i) => new ChangeRecord
        {
            Sequence = i + 1,
            OccurredAt = world.Now,
            ActorId = "admin",
            Detail = d,
        });

        var result = TrialRun.Run(
            BusinessRules.Create(),
            world.State,
            records,
            new TrialBudget { MaxRecords = 1000, MaxDuration = TimeSpan.FromMilliseconds(10) },
            elapsed: () => elapsed += TimeSpan.FromMilliseconds(2));

        Assert.True(result.AppliedCount < 50);
        Assert.True(result.BudgetReached);
    }

    [Fact]
    public void 試算でも業務ルールは同じように働く()
    {
        var world = new TestWorld().WithMasters();

        Assert.Throws<BusinessRuleException>(() => world.Service.Trial(
            [new IssueStock { WarehouseId = "W1", ProductId = "P1", Quantity = 1 }],
            world.Now,
            "admin"));
    }
}
