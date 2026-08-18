using WorkMg.Application;
using WorkMg.Core;
using WorkMg.Domain.Modules;

namespace WorkMg.Tests;

/// <summary>
/// 役割ごとの公開設定が、画面にもファイル書き出しにも同じように効くことの確認。
/// </summary>
public class AccessPolicyTests
{
    private static TestWorld Seeded()
    {
        var world = new TestWorld();
        SampleData.Seed(world.Service);
        return world;
    }

    [Fact]
    public void 許可していない項目は既定で見えない()
    {
        var policy = AccessPolicy.Create().Allow("閲覧", "台帳", "社員コード").Build();
        var viewer = Viewer.Of("u1", "閲覧");

        Assert.True(policy.CanSee(viewer, "台帳", "社員コード"));
        Assert.False(policy.CanSee(viewer, "台帳", "時間あたり原価"));
        Assert.False(policy.CanSee(viewer, "売上", "社員コード"));
    }

    [Fact]
    public void 管理者はすべての項目を見られる()
    {
        var policy = AccessPolicy.Create().Build();
        Assert.True(policy.CanSee(Viewer.Administrator(), "何かの区分", "何かの項目"));
    }

    [Fact]
    public void 倉庫担当には在庫の原価と金額を見せない()
    {
        var world = Seeded();
        var viewer = Viewer.Of("E003", AccessPolicies.Warehouse);

        var table = world.Service.Report("在庫一覧", viewer);

        Assert.Contains("在庫数", table.Columns);
        Assert.DoesNotContain("平均原価", table.Columns);
        Assert.DoesNotContain("在庫金額", table.Columns);
    }

    [Fact]
    public void 見せない項目はファイル書き出しにも出ない()
    {
        var world = Seeded();
        var viewer = Viewer.Of("E003", AccessPolicies.Warehouse);

        var csv = world.Service.ExportCsv("在庫一覧", viewer);

        Assert.Contains("在庫数", csv, StringComparison.Ordinal);
        Assert.DoesNotContain("平均原価", csv, StringComparison.Ordinal);
        Assert.DoesNotContain("在庫金額", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void 見せない項目の値そのものも出てこない()
    {
        var world = Seeded();
        var 原価 = world.State.StockOf("W01", "P001").AverageCost;
        Assert.True(原価 > 0, "確認のため在庫原価が入っている前提");

        var viewer = Viewer.Of("E003", AccessPolicies.Warehouse);
        var table = world.Service.Report("在庫一覧", viewer);
        var csv = world.Service.ExportCsv("在庫一覧", viewer);

        foreach (var row in table.Rows)
        {
            Assert.DoesNotContain("平均原価", row.Values.Keys);
            Assert.DoesNotContain("在庫金額", row.Values.Keys);
        }

        Assert.DoesNotContain(原価.ToString("0.####"), csv, StringComparison.Ordinal);
    }

    [Fact]
    public void 人事には社員の原価単価を見せない()
    {
        var world = Seeded();
        var table = world.Service.Report("社員一覧", Viewer.Of("E003", AccessPolicies.HumanResources));

        Assert.Contains("氏名", table.Columns);
        Assert.DoesNotContain("時間あたり原価", table.Columns);
    }

    [Fact]
    public void 一般社員には工数の原価を見せない()
    {
        var world = Seeded();
        var table = world.Service.Report("工数明細", Viewer.Of("E002", AccessPolicies.Member));

        Assert.Contains("時間", table.Columns);
        Assert.DoesNotContain("原価", table.Columns);
    }

    [Fact]
    public void 一般社員は自分の分だけ見える()
    {
        var world = Seeded();
        var table = world.Service.Report("勤怠日次", Viewer.Of("E002", AccessPolicies.Member));

        Assert.NotEmpty(table.Rows);
        Assert.All(table.Rows, row => Assert.Equal("E002", row.Text("社員コード")));
    }

    [Fact]
    public void 人事は全員の勤怠を見られる()
    {
        var world = Seeded();
        var table = world.Service.Report("勤怠日次", Viewer.Of("E003", AccessPolicies.HumanResources));

        Assert.True(table.Rows.Select(r => r.Text("社員コード")).Distinct(StringComparer.Ordinal).Count() > 1);
    }

    [Fact]
    public void 権限のない区分は空になる()
    {
        var world = Seeded();
        var table = world.Service.Report("請求一覧", Viewer.Of("E002", AccessPolicies.Member));

        Assert.Empty(table.Rows);
        Assert.Empty(table.Columns);
    }

    [Fact]
    public void 使える一覧は役割によって変わる()
    {
        var world = Seeded();

        var 一般 = world.Service.AvailableReports(Viewer.Of("E002", AccessPolicies.Member)).Count;
        var 経営 = world.Service.AvailableReports(Viewer.Of("E001", AccessPolicies.Executive)).Count;

        Assert.True(一般 < 経営);
        Assert.Equal(ReportCatalog.All.Count, 経営);
    }

    [Fact]
    public void 公開設定は状態を変えない()
    {
        var world = Seeded();
        var before = world.Fingerprint();

        foreach (var role in AccessPolicies.AllRoles)
        {
            foreach (var report in world.Service.AvailableReports(Viewer.Of("E001", role)))
            {
                world.Service.Report(report.Name, Viewer.Of("E001", role));
            }
        }

        Assert.Equal(before, world.Fingerprint());
    }
}

/// <summary>
/// 画面の見せ方の設定が、業務の結果に影響しないことの確認。
/// </summary>
public class DisplaySeparationTests
{
    [Fact]
    public void 並び順やページを変えても状態は変わらない()
    {
        var world = new TestWorld();
        SampleData.Seed(world.Service);
        var before = world.Fingerprint();

        foreach (var options in new[]
                 {
                     new DisplayOptions { Page = 1, PageSize = 5 },
                     new DisplayOptions { Page = 3, PageSize = 5, SortBy = "在庫数", Descending = true },
                     new DisplayOptions { PageSize = 1000, Keyword = "ユニット" },
                 })
        {
            world.Service.Report("在庫一覧", TestWorld.Admin, null, options);
        }

        Assert.Equal(before, world.Fingerprint());
    }

    [Fact]
    public void 並び順を変えても各行の値は変わらない()
    {
        var world = new TestWorld();
        SampleData.Seed(world.Service);

        var 昇順 = world.Service.Report("在庫一覧", TestWorld.Admin, null,
            new DisplayOptions { SortBy = "在庫数", PageSize = 1000 });
        var 降順 = world.Service.Report("在庫一覧", TestWorld.Admin, null,
            new DisplayOptions { SortBy = "在庫数", Descending = true, PageSize = 1000 });

        Assert.Equal(昇順.TotalCount, 降順.TotalCount);
        Assert.Equal(
            昇順.Rows.Sum(r => r.Number("在庫金額")),
            降順.Rows.Sum(r => r.Number("在庫金額")));
    }

    [Fact]
    public void ページを分けても合計件数は同じ()
    {
        var world = new TestWorld();
        SampleData.Seed(world.Service);

        var 全件 = world.Service.Report("在庫の動き", TestWorld.Admin, null, new DisplayOptions { PageSize = 1000 });
        var 一部 = world.Service.Report("在庫の動き", TestWorld.Admin, null, new DisplayOptions { PageSize = 2 });

        Assert.Equal(全件.TotalCount, 一部.TotalCount);
        Assert.True(一部.Rows.Length <= 2);
    }

    [Fact]
    public void 表示上の絞り込みは件数だけを変える()
    {
        var world = new TestWorld();
        SampleData.Seed(world.Service);

        var 全件 = world.Service.Report("商品一覧", TestWorld.Admin, null, new DisplayOptions { PageSize = 1000 });
        var 絞り込み = world.Service.Report("商品一覧", TestWorld.Admin, null,
            new DisplayOptions { PageSize = 1000, Keyword = "交換部品" });

        Assert.True(絞り込み.TotalCount < 全件.TotalCount);
        Assert.All(絞り込み.Rows, row => Assert.Contains("交換部品", row.Text("商品名"), StringComparison.Ordinal));
    }

    [Fact]
    public void 表示設定は操作の内容に含まれていない()
    {
        // 表示設定を業務ルールへ渡す経路が無いことを、型の上で確かめる。
        var properties = typeof(ChangeRecord).GetProperties().Select(p => p.PropertyType).ToList();

        Assert.DoesNotContain(typeof(DisplayOptions), properties);
    }
}
