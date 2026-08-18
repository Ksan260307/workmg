using WorkMg.Application;
using WorkMg.Core;
using WorkMg.Domain;
using WorkMg.Domain.Modules;

namespace WorkMg.Tests;

/// <summary>
/// 同じ履歴からは必ず同じ状態になること（再現性）の確認。
/// これが崩れると、同じ操作をしたのに金額が違う、という事態になる。
/// </summary>
public class ReproducibilityTests
{
    [Fact]
    public void 履歴から組み立て直した状態は今の状態と一致する()
    {
        var world = new TestWorld();
        SampleData.Seed(world.Service);

        var report = world.Service.CheckIntegrity();

        Assert.True(report.RebuildMatches, report.Describe());
        Assert.Equal(report.CurrentFingerprint, report.RebuiltFingerprint);
    }

    [Fact]
    public void 同じ手順を別の環境で流しても同じ状態になる()
    {
        var first = new TestWorld();
        SampleData.Seed(first.Service);

        var second = new TestWorld();
        SampleData.Seed(second.Service);

        Assert.Equal(first.Fingerprint(), second.Fingerprint());
    }

    [Fact]
    public void 何度組み立て直しても結果が揺れない()
    {
        var world = new TestWorld();
        SampleData.Seed(world.Service);

        var results = Enumerable.Range(0, 5)
            .Select(_ => StateFingerprint.Of(world.Service.StateAt(world.Service.LastSequence)))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.Single(results);
    }

    [Fact]
    public void 途中の時点まで巻き戻して状態を見られる()
    {
        var world = new TestWorld().WithMasters();
        var 巻き戻し先 = world.Service.LastSequence;

        world.Do(new RegisterProduct { Id = "P9", Name = "あとから追加した商品", SalesPrice = 100 });

        Assert.True(world.State.Products.ContainsKey("P9"));
        Assert.False(world.Service.StateAt(巻き戻し先).Products.ContainsKey("P9"));
    }

    [Fact]
    public void 巻き戻しても現在の状態は変わらない()
    {
        var world = new TestWorld();
        SampleData.Seed(world.Service);
        var before = world.Fingerprint();

        world.Service.StateAt(5);
        world.Service.StateAt(1);

        Assert.Equal(before, world.Fingerprint());
    }

    [Fact]
    public void 業務ルールは実行中の現在時刻を参照しない()
    {
        // 同じ内容・同じ記録日時で 2 回流し、実時間の経過が結果に影響しないことを見る。
        var first = new TestWorld().WithMasters();
        first.Do(new ClockIn { EmployeeId = "E1", Date = first.Today, Time = new TimeOnly(9, 0) });
        first.Do(new ClockOut { EmployeeId = "E1", Date = first.Today, Time = new TimeOnly(18, 30) });
        var a = first.Fingerprint();

        Thread.Sleep(20);

        var second = new TestWorld().WithMasters();
        second.Do(new ClockIn { EmployeeId = "E1", Date = second.Today, Time = new TimeOnly(9, 0) });
        second.Do(new ClockOut { EmployeeId = "E1", Date = second.Today, Time = new TimeOnly(18, 30) });

        Assert.Equal(a, second.Fingerprint());
    }

    [Fact]
    public void 金額計算に誤差が出ない()
    {
        // 0.1 を 10 回足したら必ず 1 になる（小数の誤差が出ない計算方式を使っている確認）。
        var total = 0m;
        for (var i = 0; i < 10; i++)
        {
            total += 0.1m;
        }

        Assert.Equal(1m, total);
        Assert.True(BusinessRules.CurrentKey.GuaranteesIdenticalResults);
    }

    [Fact]
    public void 種を決めた乱数は同じ並びを返す()
    {
        var first = new DeterministicRandom(12345);
        var second = new DeterministicRandom(12345);

        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(first.NextUInt64(), second.NextUInt64());
        }
    }
}
