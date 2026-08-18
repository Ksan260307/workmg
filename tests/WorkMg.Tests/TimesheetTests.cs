using WorkMg.Domain;
using WorkMg.Domain.Modules;

namespace WorkMg.Tests;

/// <summary>工数の登録・承認・原価計算。</summary>
public class TimesheetTests
{
    private static TestWorld Ready() => new TestWorld().WithMasters();

    [Fact]
    public void 工数を登録すると原価が計算される()
    {
        var world = Ready();
        var id = world.DoAndGetId(new LogWork
        {
            EmployeeId = "E1", ProjectId = "PJ1", Date = world.Today,
            TaskName = "設計", Minutes = 120,
        }, "工数");

        var log = world.State.WorkLogs[id];

        Assert.Equal(2m, log.Hours);
        Assert.Equal(6000m, log.Cost); // 3000 円/時 × 2 時間
        Assert.Equal(DocumentStatus.下書き, log.Status);
        Assert.True(log.Billable);
    }

    [Fact]
    public void 登録した工数を変更すると原価も直る()
    {
        var world = Ready();
        var id = world.DoAndGetId(new LogWork
        {
            EmployeeId = "E1", ProjectId = "PJ1", Date = world.Today, TaskName = "設計", Minutes = 120,
        }, "工数");

        world.Do(new UpdateWorkLog { WorkLogId = id, Minutes = 180, TaskName = "設計と実装" });

        var log = world.State.WorkLogs[id];
        Assert.Equal(9000m, log.Cost);
        Assert.Equal("設計と実装", log.TaskName);
    }

    [Fact]
    public void 工数を取り消せる()
    {
        var world = Ready();
        var id = world.DoAndGetId(new LogWork
        {
            EmployeeId = "E1", ProjectId = "PJ1", Date = world.Today, TaskName = "設計", Minutes = 60,
        }, "工数");

        world.Do(new DeleteWorkLog { WorkLogId = id, Reason = "重複登録のため" });

        Assert.False(world.State.WorkLogs.ContainsKey(id));
    }

    [Fact]
    public void 一日の合計が上限を超える登録はできない()
    {
        var world = Ready();
        world.Do(new LogWork
        {
            EmployeeId = "E1", ProjectId = "PJ1", Date = world.Today, TaskName = "作業1", Minutes = 1000,
        });

        var error = world.Rejects(new LogWork
        {
            EmployeeId = "E1", ProjectId = "PJ1", Date = world.Today, TaskName = "作業2", Minutes = 500,
        });

        Assert.Contains("1 日の上限", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 案件の期間外には登録できない()
    {
        var world = Ready();
        var error = world.Rejects(new LogWork
        {
            EmployeeId = "E1", ProjectId = "PJ1", Date = world.Today.AddYears(1),
            TaskName = "設計", Minutes = 60,
        });

        Assert.Contains("案件期間", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 終了した案件には登録できない()
    {
        var world = Ready();
        world.Do(new CloseProject { ProjectId = "PJ1" });

        Assert.Contains("終了している",
            world.Rejects(new LogWork
            {
                EmployeeId = "E1", ProjectId = "PJ1", Date = world.Today, TaskName = "設計", Minutes = 60,
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 作業時間が0以下や1日を超える値は受け付けない()
    {
        var world = Ready();

        world.Rejects(new LogWork
        {
            EmployeeId = "E1", ProjectId = "PJ1", Date = world.Today, TaskName = "設計", Minutes = 0,
        });
        world.Rejects(new LogWork
        {
            EmployeeId = "E1", ProjectId = "PJ1", Date = world.Today, TaskName = "設計", Minutes = 1441,
        });
    }

    [Fact]
    public void 月の工数をまとめて申請して承認できる()
    {
        var world = Ready();
        var month = world.Today.ToString("yyyy-MM");

        for (var i = 0; i < 3; i++)
        {
            world.Do(new LogWork
            {
                EmployeeId = "E1", ProjectId = "PJ1", Date = world.Today.AddDays(i),
                TaskName = $"作業{i}", Minutes = 240,
            });
        }

        world.Do(new SubmitTimesheet { EmployeeId = "E1", Month = month }, actor: "E1");
        Assert.All(world.State.WorkLogs.Values, l => Assert.Equal(DocumentStatus.申請中, l.Status));

        world.Do(new DecideTimesheet { EmployeeId = "E1", Month = month, Approve = true }, actor: "上長A");
        Assert.All(world.State.WorkLogs.Values, l => Assert.Equal(DocumentStatus.承認済, l.Status));
        Assert.All(world.State.WorkLogs.Values, l => Assert.Contains(l.Trail, t => t.ActorId == "上長A"));
    }

    [Fact]
    public void 承認済みの工数は変更も取消もできない()
    {
        var world = Ready();
        var month = world.Today.ToString("yyyy-MM");
        var id = world.DoAndGetId(new LogWork
        {
            EmployeeId = "E1", ProjectId = "PJ1", Date = world.Today, TaskName = "設計", Minutes = 60,
        }, "工数");

        world.Do(new SubmitTimesheet { EmployeeId = "E1", Month = month });
        world.Do(new DecideTimesheet { EmployeeId = "E1", Month = month, Approve = true });

        Assert.Contains("承認済み", world.Rejects(new UpdateWorkLog { WorkLogId = id, Minutes = 90 }).Message,
            StringComparison.Ordinal);
        Assert.Throws<WorkMg.Core.BusinessRuleException>(() =>
            world.Do(new DeleteWorkLog { WorkLogId = id, Reason = "変更したい" }));
    }

    [Fact]
    public void 却下された工数は直して出し直せる()
    {
        var world = Ready();
        var month = world.Today.ToString("yyyy-MM");
        var id = world.DoAndGetId(new LogWork
        {
            EmployeeId = "E1", ProjectId = "PJ1", Date = world.Today, TaskName = "設計", Minutes = 60,
        }, "工数");

        world.Do(new SubmitTimesheet { EmployeeId = "E1", Month = month });
        world.Do(new DecideTimesheet { EmployeeId = "E1", Month = month, Approve = false, Comment = "内訳が不明" });

        Assert.Equal(DocumentStatus.却下, world.State.WorkLogs[id].Status);
        world.Do(new UpdateWorkLog { WorkLogId = id, TaskName = "設計（内訳追記）" });

        Assert.Equal("設計（内訳追記）", world.State.WorkLogs[id].TaskName);
    }

    [Fact]
    public void 申請できる工数がない月は申請できない()
    {
        var world = Ready();
        Assert.Contains("申請できる工数がありません",
            world.Rejects(new SubmitTimesheet { EmployeeId = "E1", Month = "2030-01" }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 承認待ちがない月は承認できない()
    {
        var world = Ready();
        Assert.Contains("承認待ちの工数がありません",
            world.Rejects(new DecideTimesheet { EmployeeId = "E1", Month = "2030-01", Approve = true }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 案件別の集計に予算消化率が出る()
    {
        var world = Ready();
        world.Do(new LogWork
        {
            EmployeeId = "E1", ProjectId = "PJ1", Date = world.Today, TaskName = "設計", Minutes = 600,
        });

        var table = world.Service.Report("案件別工数", TestWorld.Admin);
        var row = table.Rows.Single(r => r.Text("案件コード") == "PJ1");

        Assert.Equal(10m, row.Number("実績工数"));
        Assert.Equal(30000m, row.Number("実績原価"));
        Assert.Equal(200m, row.Number("予定工数"));
        Assert.Equal(5m, row.Number("工数消化率"));
        Assert.Equal(3m, row.Number("予算消化率"));
    }

    [Fact]
    public void 工数と勤怠の差を確認できる()
    {
        var world = Ready();
        world.Do(new ClockIn { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(9, 0) });
        world.Do(new ClockOut { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(18, 0) });
        world.Do(new LogWork
        {
            EmployeeId = "E1", ProjectId = "PJ1", Date = world.Today, TaskName = "設計", Minutes = 300,
        });

        var table = world.Service.Report("工数と勤怠の差", TestWorld.Admin);
        var row = table.Rows.Single(r => r.Text("社員コード") == "E1");

        Assert.Equal(8m, row.Number("勤怠の労働時間"));
        Assert.Equal(5m, row.Number("工数の合計時間"));
        Assert.Equal(-3m, row.Number("差"));
    }
}
