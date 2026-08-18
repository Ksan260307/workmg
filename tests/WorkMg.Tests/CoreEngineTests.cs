using WorkMg.Core;
using WorkMg.Domain;
using WorkMg.Domain.Modules;

namespace WorkMg.Tests;

/// <summary>記録の受け付けと組み立て直しの基本動作。</summary>
public class CoreEngineTests
{
    [Fact]
    public void 記録すると通し番号が1から順に振られる()
    {
        var world = new TestWorld();

        var first = world.Do(new RegisterDepartment { Id = "D1", Name = "本部" });
        var second = world.Do(new RegisterDepartment { Id = "D2", Name = "支社" });

        Assert.Equal(1, first.Sequence);
        Assert.Equal(2, second.Sequence);
        Assert.Equal(2, world.Service.LastSequence);
    }

    [Fact]
    public void 業務ルールに弾かれた操作は履歴に残らない()
    {
        var world = new TestWorld().WithMasters();
        var before = world.Service.History.ReadAll().Count;

        world.Rejects(new RegisterEmployee
        {
            Id = "E9", Name = "存在しない部門の人", DepartmentId = "無い部門", HireDate = world.Today,
        });

        Assert.Equal(before, world.Service.History.ReadAll().Count);
        Assert.False(world.State.Employees.ContainsKey("E9"));
    }

    [Fact]
    public void 弾かれた操作のあとも状態は壊れない()
    {
        var world = new TestWorld().WithMasters();
        var before = world.Fingerprint();

        world.Rejects(new RegisterProduct { Id = "", Name = "コード無し" });

        Assert.Equal(before, world.Fingerprint());
    }

    [Fact]
    public void 登録していない操作は受け付けない()
    {
        var rules = new RuleSet<BusinessState>(BusinessRules.CurrentKey, () => BusinessState.Empty);
        var record = new ChangeRecord
        {
            Sequence = 1,
            OccurredAt = DateTimeOffset.UnixEpoch,
            ActorId = "admin",
            Detail = new RegisterDepartment { Id = "D1", Name = "本部" },
        };

        var error = Assert.Throws<UnknownOperationException>(() => rules.Apply(BusinessState.Empty, record));
        Assert.Equal(nameof(RegisterDepartment), error.OperationName);
    }

    [Fact]
    public void 通し番号が飛んだ記録は追記できない()
    {
        var rules = BusinessRules.Create();
        var store = new InMemoryRecordStore(new LogHeader
        {
            Compatibility = rules.Compatibility,
            Audit = AuditInfo.Create("1.0.0", DateTimeOffset.UnixEpoch),
        });

        Assert.Throws<InvalidOperationException>(() => store.Append(new ChangeRecord
        {
            Sequence = 5,
            OccurredAt = DateTimeOffset.UnixEpoch,
            ActorId = "admin",
            Detail = new RegisterDepartment { Id = "D1", Name = "本部" },
        }));
    }

    [Fact]
    public void 実行者は必須()
    {
        var world = new TestWorld();
        Assert.Throws<ArgumentException>(() =>
            world.Service.Submit(new RegisterDepartment { Id = "D1", Name = "本部" }, world.Now, "  "));
    }

    [Fact]
    public void 伝票番号は通し番号から決まるので何度組み立て直しても同じ()
    {
        var world = new TestWorld().WithMasters();
        var id = world.DoAndGetId(new StartStockCount { WarehouseId = "W1", Date = world.Today }, "棚卸");

        Assert.True(world.State.StockCounts.ContainsKey(id));
        Assert.True(world.Service.StateAt(world.Service.LastSequence).StockCounts.ContainsKey(id));
    }

    [Fact]
    public void 記録の外部値は業務ルールから読める()
    {
        var world = new TestWorld().WithMasters();
        var record = world.Service.Submit(
            new RegisterProduct { Id = "P9", Name = "為替連動品", SalesPrice = 100 },
            world.Advance(),
            "admin",
            note: "参考レートつき",
            externalValues: new Dictionary<string, string> { ["為替レート"] = "150.25" });

        Assert.Equal("150.25", record.ExternalValues["為替レート"]);
        Assert.Equal("参考レートつき", record.Note);
    }

    [Fact]
    public void 全操作にルールと入力欄の説明がそろっている()
    {
        var rules = BusinessRules.Create();

        foreach (var (name, type, area, label) in OperationCatalog.Entries)
        {
            Assert.True(rules.Handles(type), $"操作 {name} のルールが登録されていません。");
            Assert.False(string.IsNullOrWhiteSpace(area), $"操作 {name} の区分が空です。");
            Assert.False(string.IsNullOrWhiteSpace(label), $"操作 {name} の表示名が空です。");
            Assert.Equal(name, WorkMg.Application.OperationSchemas.Find(name).Name);
        }
    }

    [Fact]
    public void 操作の名前に重複がない()
    {
        var names = OperationCatalog.Entries.Select(e => e.Name).ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
    }
}
