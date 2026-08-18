using WorkMg.Application;
using WorkMg.Core;
using WorkMg.Domain;
using WorkMg.Domain.Modules;

namespace WorkMg.Tests;

/// <summary>台帳（社員・部門・取引先・商品・倉庫・案件）。</summary>
public class MasterTests
{
    [Fact]
    public void 部門と社員を登録できる()
    {
        var world = new TestWorld();
        world.Do(new RegisterDepartment { Id = "D1", Name = "本部" });
        world.Do(new RegisterEmployee
        {
            Id = "E1", Name = "山田 太郎", DepartmentId = "D1", HourlyCost = 4000, HireDate = world.Today,
        });

        Assert.Equal("山田 太郎", world.State.Employees["E1"].Name);
        Assert.Equal("本部", world.State.Departments["D1"].Name);
    }

    [Fact]
    public void 上位部門を指定できる()
    {
        var world = new TestWorld();
        world.Do(new RegisterDepartment { Id = "D1", Name = "本部" });
        world.Do(new RegisterDepartment { Id = "D2", Name = "第一営業課", ParentId = "D1" });

        Assert.Equal("D1", world.State.Departments["D2"].ParentId);
    }

    [Fact]
    public void 存在しない上位部門は指定できない()
    {
        var world = new TestWorld();
        Assert.Contains("上位部門",
            world.Rejects(new RegisterDepartment { Id = "D2", Name = "課", ParentId = "無い" }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 存在しない部門には社員を登録できない()
    {
        var world = new TestWorld();
        Assert.Contains("登録されていません",
            world.Rejects(new RegisterEmployee
            {
                Id = "E1", Name = "山田", DepartmentId = "無い", HireDate = world.Today,
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void コードや名称が空だと登録できない()
    {
        var world = new TestWorld().WithMasters();

        Assert.Contains("必須", world.Rejects(new RegisterProduct { Id = "", Name = "商品" }).Message,
            StringComparison.Ordinal);
        Assert.Contains("必須", world.Rejects(new RegisterProduct { Id = "P9", Name = " " }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 単価や原価に負の値は入れられない()
    {
        var world = new TestWorld().WithMasters();

        world.Rejects(new RegisterProduct { Id = "P9", Name = "商品", SalesPrice = -1 });
        world.Rejects(new RegisterEmployee
        {
            Id = "E9", Name = "社員", DepartmentId = "D1", HourlyCost = -1, HireDate = world.Today,
        });
    }

    [Fact]
    public void 税率は0から1の範囲でしか指定できない()
    {
        var world = new TestWorld().WithMasters();

        Assert.Contains("税率は 0〜1",
            world.Rejects(new RegisterProduct { Id = "P9", Name = "商品", TaxRate = 10 }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 終業時刻は始業時刻より後でなければならない()
    {
        var world = new TestWorld().WithMasters();

        Assert.Contains("終業時刻",
            world.Rejects(new RegisterEmployee
            {
                Id = "E9", Name = "社員", DepartmentId = "D1",
                StartTime = new TimeOnly(18, 0), EndTime = new TimeOnly(9, 0), HireDate = world.Today,
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 締め日は1から31の範囲()
    {
        var world = new TestWorld();

        Assert.Contains("締め日",
            world.Rejects(new RegisterPartner { Id = "C9", Name = "得意先", ClosingDay = 32 }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 案件の終了日は開始日以降()
    {
        var world = new TestWorld().WithMasters();

        Assert.Contains("終了日は開始日以降",
            world.Rejects(new RegisterProject
            {
                Id = "PJ9", Name = "案件", StartDate = world.Today, EndDate = world.Today.AddDays(-1),
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 社員を退職にできる()
    {
        var world = new TestWorld().WithMasters();
        world.Do(new RetireEmployee { EmployeeId = "E1", RetireDate = world.Today });

        Assert.True(world.State.Employees["E1"].Retired);
    }

    [Fact]
    public void 同じコードで登録し直すと内容が置き換わる()
    {
        var world = new TestWorld().WithMasters();
        world.Do(new RegisterProduct { Id = "P1", Name = "商品1（改）", SalesPrice = 1500, PurchasePrice = 700 });

        Assert.Equal("商品1（改）", world.State.Products["P1"].Name);
        Assert.Equal(1500m, world.State.Products["P1"].SalesPrice);
    }

    [Fact]
    public void 案件を終了にできる()
    {
        var world = new TestWorld().WithMasters();
        world.Do(new CloseProject { ProjectId = "PJ1" });

        Assert.Equal(DocumentStatus.完了, world.State.Projects["PJ1"].Status);
    }
}

/// <summary>一覧・集計がすべて動くことの確認。</summary>
public class ReportTests
{
    private static TestWorld Seeded()
    {
        var world = new TestWorld();
        SampleData.Seed(world.Service);
        return world;
    }

    public static TheoryData<string> AllReportNames()
    {
        var data = new TheoryData<string>();
        foreach (var report in ReportCatalog.All)
        {
            data.Add(report.Name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AllReportNames))]
    public void すべての一覧が例外なく作れる(string name)
    {
        var world = Seeded();
        var table = world.Service.Report(name, TestWorld.Admin, null, new DisplayOptions { PageSize = 1000 });

        Assert.Equal(ReportCatalog.Find(name).Area, table.Area);
        Assert.All(table.Rows, row => Assert.Equal(table.Columns.Length, row.Values.Count));
    }

    [Theory]
    [MemberData(nameof(AllReportNames))]
    public void すべての一覧がCSVに書き出せる(string name)
    {
        var world = Seeded();
        var csv = world.Service.ExportCsv(name, TestWorld.Admin);

        Assert.False(string.IsNullOrWhiteSpace(csv));
    }

    [Theory]
    [MemberData(nameof(AllReportNames))]
    public void データが1件も無くても一覧は作れる(string name)
    {
        var world = new TestWorld();
        var table = world.Service.Report(name, TestWorld.Admin);

        Assert.NotNull(table);
    }

    [Fact]
    public void 用意していない一覧を指定すると分かるように失敗する()
    {
        var world = Seeded();
        Assert.Contains("用意されていません",
            Assert.Throws<BusinessRuleException>(() => world.Service.Report("存在しない一覧", TestWorld.Admin)).Message,
            StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(AllReportNames))]
    public void 一覧の列はデータの有無で変わらない(string name)
    {
        var world = Seeded();
        var 実データ = world.Service.Report(name, TestWorld.Admin, null, new DisplayOptions { PageSize = 1000 });

        Assert.Equal(ReportCatalog.ColumnsOf(name).ToArray(), 実データ.Columns.ToArray());
    }

    [Fact]
    public void 一覧の名前に重複がない()
    {
        var names = ReportCatalog.All.Select(r => r.Name).ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void 見せられる列がない一覧は選べる一覧に出てこない()
    {
        var world = Seeded();
        var viewer = Viewer.Of("E003", AccessPolicies.Warehouse);

        var 選べる一覧 = world.Service.AvailableReports(viewer).Select(r => r.Name).ToList();

        // 倉庫担当は在庫の数量は見られるが、請求や売上金額の一覧は 1 列も見せない。
        Assert.Contains("在庫一覧", 選べる一覧);
        Assert.Contains("入荷一覧", 選べる一覧);
        Assert.DoesNotContain("請求一覧", 選べる一覧);
        Assert.DoesNotContain("月別売上", 選べる一覧);
        Assert.DoesNotContain("商品別売上", 選べる一覧);
    }

    [Fact]
    public void 選べる一覧はどれも1列以上の中身がある()
    {
        var world = Seeded();

        foreach (var role in AccessPolicies.AllRoles)
        {
            var viewer = Viewer.Of("E001", role);
            foreach (var report in world.Service.AvailableReports(viewer))
            {
                var table = world.Service.Report(report.Name, viewer);
                Assert.True(table.Columns.Length > 0,
                    $"役割「{role}」で一覧「{report.Name}」の列が 1 つもありません。");
            }
        }
    }

    [Fact]
    public void 絞り込みが効く()
    {
        var world = Seeded();

        var 全件 = world.Service.Report("勤怠日次", TestWorld.Admin, null, new DisplayOptions { PageSize = 1000 });
        var 一人分 = world.Service.Report("勤怠日次", TestWorld.Admin,
            new Dictionary<string, string> { ["社員"] = "E002" },
            new DisplayOptions { PageSize = 1000 });

        Assert.True(一人分.TotalCount < 全件.TotalCount);
        Assert.All(一人分.Rows, row => Assert.Equal("E002", row.Text("社員コード")));
    }

    [Fact]
    public void 全体状況に主な数字が並ぶ()
    {
        var world = Seeded();
        var table = world.Service.Report("全体状況", TestWorld.Admin, null, new DisplayOptions { PageSize = 100 });
        var 項目 = table.Rows.Select(r => r.Text("項目")).ToList();

        Assert.Contains("売上累計", 項目);
        Assert.Contains("売掛残", 項目);
        Assert.Contains("買掛残", 項目);
        Assert.Contains("在庫金額", 項目);
        Assert.True(table.Rows.Single(r => r.Text("項目") == "処理した操作件数").Number("値") > 0);
    }

    [Fact]
    public void 月別売上と取引先別売上の合計が一致する()
    {
        var world = Seeded();
        var 月別 = world.Service.Report("月別売上", TestWorld.Admin, null, new DisplayOptions { PageSize = 1000 });
        var 取引先別 = world.Service.Report("取引先別売上", TestWorld.Admin, null, new DisplayOptions { PageSize = 1000 });

        Assert.Equal(月別.Rows.Sum(r => r.Number("合計")), 取引先別.Rows.Sum(r => r.Number("売上合計")));
    }

    [Fact]
    public void CSVに区切り文字や改行が含まれても壊れない()
    {
        var table = ReportTable.Create("試験", ["名前", "備考"],
        [
            ReportRow.Of(("名前", "株式会社A, B事業部"), ("備考", "1行目\n2行目")),
            ReportRow.Of(("名前", "\"引用符\"つき"), ("備考", null)),
        ]);

        var csv = CsvWriter.Write(table);
        var lines = csv.Split('\n');

        Assert.Contains("\"株式会社A, B事業部\"", csv, StringComparison.Ordinal);
        Assert.Contains("\"\"\"引用符\"\"つき\"", csv, StringComparison.Ordinal);
        Assert.Equal("名前,備考", lines[0].TrimEnd('\r'));
    }

    [Fact]
    public void CSVは表計算ソフト向けの印つきで書き出せる()
    {
        var table = ReportTable.Create("試験", ["名前"], [ReportRow.Of(("名前", "日本語"))]);
        var bytes = CsvWriter.WriteBytes(table);

        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
    }
}
