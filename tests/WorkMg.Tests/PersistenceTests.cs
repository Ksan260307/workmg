using WorkMg.Application;
using WorkMg.Core;
using WorkMg.Domain;
using WorkMg.Domain.Modules;
using WorkMg.Infrastructure;

namespace WorkMg.Tests;

/// <summary>履歴ファイルへの保存と読み込み。</summary>
public class PersistenceTests : IDisposable
{
    private readonly string _folder = Path.Combine(
        Path.GetTempPath(), "workmg-test-" + Guid.NewGuid().ToString("N"));

    private string PathFor(string name) => Path.Combine(_folder, name);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>履歴ファイルを開く。使い終わったら必ず閉じること。</summary>
    private static BusinessService Open(string path)
    {
        var rules = BusinessRules.Create();
        var store = FileRecordStore.OpenOrCreate(
            path, rules.Compatibility, AuditInfo.Create("1.0.0", SampleData.BaseTime));
        var engine = RecordEngine<BusinessState>.Open(rules, store, new InMemorySnapshotStore<BusinessState>(20));
        return new BusinessService(engine, rules);
    }

    [Fact]
    public void 保存して開き直すと同じ状態になる()
    {
        var path = PathFor("履歴.jsonl");

        string fingerprint;
        {
            using var service = Open(path);
            SampleData.Seed(service);
            fingerprint = StateFingerprint.Of(service.State);
        }

        using var reopened = Open(path);

        Assert.Equal(fingerprint, StateFingerprint.Of(reopened.State));
        Assert.True(reopened.LastSequence > 0);
    }

    [Fact]
    public void 開き直したあとも続けて記録できる()
    {
        var path = PathFor("履歴.jsonl");

        {
            using var service = Open(path);
            SampleData.SeedMasters(service);
        }

        long next;
        WorkMg.Core.ChangeRecord record;
        using (var reopened = Open(path))
        {
            next = reopened.LastSequence + 1;
            record = reopened.Submit(
                new RegisterProduct { Id = "P9", Name = "追加商品", SalesPrice = 500 },
                SampleData.BaseTime.AddHours(1),
                "admin");
        }

        using var verified = Open(path);

        Assert.Equal(next, record.Sequence);
        Assert.True(verified.State.Products.ContainsKey("P9"));
    }

    [Fact]
    public void 保存した内容を読み戻しても値が変わらない()
    {
        var path = PathFor("履歴.jsonl");

        {
            using var service = Open(path);
            SampleData.SeedMasters(service);
            service.Submit(
                new SubmitExpenseClaim
                {
                    EmployeeId = "E1", Date = SampleData.BaseDate,
                    Lines =
                    [
                        new ExpenseLine
                        {
                            Category = ExpenseCategory.接待交際費, Amount = 2_345.67m,
                            TaxRate = 0.08m, Note = "改行と\"引用符\"と、区切り", HasReceipt = false,
                        },
                    ],
                },
                SampleData.BaseTime.AddHours(1),
                "E1");
        }

        using var reopened = Open(path);
        var claim = reopened.State.ExpenseClaims.Values.Single();
        var line = claim.Lines.Single();

        Assert.Equal(ExpenseCategory.接待交際費, line.Category);
        Assert.Equal(2_345.67m, line.Amount);
        Assert.Equal(0.08m, line.TaxRate);
        Assert.Equal("改行と\"引用符\"と、区切り", line.Note);
        Assert.False(line.HasReceipt);
    }

    [Fact]
    public void 記録に付けた外部の値も保存される()
    {
        var path = PathFor("履歴.jsonl");

        {
            using var service = Open(path);
            service.Submit(
                new RegisterDepartment { Id = "D1", Name = "本部" },
                SampleData.BaseTime,
                "admin",
                note: "備考つき",
                externalValues: new Dictionary<string, string> { ["為替レート"] = "150.25" });
        }

        using var reopened = Open(path);
        var record = reopened.History.ReadAll().Single();

        Assert.Equal("備考つき", record.Note);
        Assert.Equal("150.25", record.ExternalValues["為替レート"]);
    }

    [Fact]
    public void 版が違う履歴ファイルは読み込みを拒否する()
    {
        var path = PathFor("履歴.jsonl");
        var 旧版 = CompatibilityKey.Exact("0.9", "0.9", "0.9", Amounts.Handling);

        using (FileRecordStore.OpenOrCreate(path, 旧版, AuditInfo.Create("0.9.0", SampleData.BaseTime)))
        {
            // 旧版の履歴ファイルを作るだけ。
        }

        var rules = BusinessRules.Create();
        using var store = FileRecordStore.OpenOrCreate(path, rules.Compatibility, AuditInfo.Create("1.0.0", SampleData.BaseTime));

        Assert.Throws<IncompatibleHistoryException>(() => RecordEngine<BusinessState>.Open(rules, store));
    }

    [Fact]
    public void 履歴ファイルは1件1行で追記される()
    {
        var path = PathFor("履歴.jsonl");
        long last;
        using (var service = Open(path))
        {
            SampleData.SeedMasters(service);
            last = service.LastSequence;
        }

        var lines = File.ReadAllLines(path);

        // 1 行目は版の情報、以降が記録。
        Assert.Equal(last + 1, lines.Length);
        Assert.Contains("互換キー", lines[0], StringComparison.Ordinal);
        Assert.Contains("\"操作\"", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void 通し番号が飛んでいる履歴ファイルは読み込まない()
    {
        var path = PathFor("履歴.jsonl");

        {
            using var service = Open(path);
            SampleData.SeedMasters(service);
        }

        var lines = File.ReadAllLines(path).ToList();
        lines.RemoveAt(2); // 記録を 1 件抜いて欠番を作る
        File.WriteAllLines(path, lines);

        var rules = BusinessRules.Create();
        var error = Assert.Throws<InvalidOperationException>(() =>
            FileRecordStore.OpenOrCreate(path, rules.Compatibility, AuditInfo.Create("1.0.0", SampleData.BaseTime)));

        Assert.Contains("通し番号が飛んでいます", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 保存先の場所が無ければ作る()
    {
        var path = Path.Combine(_folder, "深い", "階層", "履歴.jsonl");
        using var store = FileRecordStore.OpenOrCreate(
            path, BusinessRules.CurrentKey, AuditInfo.Create("1.0.0", SampleData.BaseTime));

        Assert.True(File.Exists(path));
    }

    [Fact]
    public void 保存された履歴から途中の時点も復元できる()
    {
        var path = PathFor("履歴.jsonl");

        {
            using var service = Open(path);
            SampleData.SeedMasters(service);
        }

        using var reopened = Open(path);
        var 途中 = reopened.StateAt(1);

        Assert.Single(途中.Departments);
        Assert.Empty(途中.Employees);
    }
}

/// <summary>累計値が取り消しで減らないことの確認。</summary>
public class RunningTotalTests
{
    [Fact]
    public void 累計は足せる()
    {
        var total = RunningTotal.Zero.Add(100).Add(50);
        Assert.Equal(150m, total.Value);
    }

    [Fact]
    public void 累計に負の値は足せない()
    {
        var error = Assert.Throws<BusinessRuleException>(() => RunningTotal.Zero.Add(100).Add(-1));
        Assert.Contains("累計値は減らせません", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 負の累計は作れない()
        => Assert.Throws<BusinessRuleException>(() => RunningTotal.Of(-1));

    [Fact]
    public void 累計は数値として扱える()
    {
        decimal value = RunningTotal.Of(1234.5m);
        Assert.Equal(1234.5m, value);
        Assert.Equal("1234.5", RunningTotal.Of(1234.5m).ToString());
    }

    [Fact]
    public void 処理した操作の件数は操作のたびに増える()
    {
        var world = new TestWorld();
        Assert.Equal(0m, world.State.Totals.OperationCount.Value);

        world.Do(new RegisterDepartment { Id = "D1", Name = "本部" });
        world.Do(new RegisterDepartment { Id = "D2", Name = "支社" });

        Assert.Equal(2m, world.State.Totals.OperationCount.Value);
    }

    [Fact]
    public void 取り消しても累計は減らず組み立て直しでのみ戻る()
    {
        var world = new TestWorld().WithMasters().WithStock("P1", 100, 600);
        var 巻き戻し先 = world.Service.LastSequence;

        var id = world.DoAndGetId(new PlaceSalesOrder
        {
            PartnerId = "C1", WarehouseId = "W1",
            OrderDate = world.Today, DueDate = world.Today.AddDays(30),
            Lines = TestWorld.Lines(("P1", 10)),
        }, "受注");
        world.Do(new ShipSalesOrder
        {
            SalesOrderId = id, Date = world.Today, Lines = TestWorld.Lines(("P1", 10)),
        });

        var 出荷累計 = world.State.Totals.ShippedQuantity.Value;
        Assert.Equal(10m, 出荷累計);

        // 取り消しを重ねても累計は減らない。
        world.Do(new IssueStock { WarehouseId = "W1", ProductId = "P1", Quantity = 1 });
        Assert.True(world.State.Totals.ShippedQuantity.Value >= 出荷累計);

        // 履歴から組み立て直せば、その時点の値に戻る。
        Assert.Equal(0m, world.Service.StateAt(巻き戻し先).Totals.ShippedQuantity.Value);
    }
}
