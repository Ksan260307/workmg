using WorkMg.Domain;
using WorkMg.Domain.Modules;

namespace WorkMg.Tests;

/// <summary>勤怠の登録と時間計算。</summary>
public class AttendanceTests
{
    private static TestWorld Ready() => new TestWorld().WithMasters();

    [Fact]
    public void 出退勤を打刻すると労働時間が計算される()
    {
        var world = Ready();
        world.Do(new ClockIn { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(9, 0) });
        world.Do(new ClockOut { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(18, 0) });

        var day = world.State.WorkDays[WorkDay.KeyOf("E1", world.Today)];

        Assert.Equal(60, day.BreakMinutes);
        Assert.Equal(480, day.WorkMinutes);
        Assert.Equal(0, day.OvertimeMinutes);
        Assert.False(day.LateArrival);
        Assert.False(day.EarlyLeave);
    }

    [Fact]
    public void 所定労働時間を超えた分が時間外になる()
    {
        var world = Ready();
        world.Do(new ClockIn { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(9, 0) });
        world.Do(new ClockOut { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(20, 30) });

        var day = world.State.WorkDays[WorkDay.KeyOf("E1", world.Today)];

        Assert.Equal(630, day.WorkMinutes);
        Assert.Equal(150, day.OvertimeMinutes);
    }

    [Fact]
    public void 夜間の勤務は深夜として集計される()
    {
        var world = Ready();
        world.Do(new ClockIn { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(9, 0) });
        world.Do(new ClockOut { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(23, 0) });

        var day = world.State.WorkDays[WorkDay.KeyOf("E1", world.Today)];

        Assert.Equal(60, day.LateNightMinutes);
    }

    [Fact]
    public void 日をまたいだ退勤も計算できる()
    {
        var world = Ready();
        world.Do(new ClockIn { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(21, 0) });
        world.Do(new ClockOut
        {
            EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(2, 0), NextDay = true,
        });

        var day = world.State.WorkDays[WorkDay.KeyOf("E1", world.Today)];

        Assert.Equal(300 - 60, day.WorkMinutes);

        // 22:00〜24:00 の 120 分と 24:00〜26:00 の 120 分で 240 分。
        Assert.Equal(240, day.LateNightMinutes);
    }

    [Fact]
    public void 遅刻と早退が記録される()
    {
        var world = Ready();
        world.Do(new ClockIn { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(9, 30) });
        world.Do(new ClockOut { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(17, 0) });

        var day = world.State.WorkDays[WorkDay.KeyOf("E1", world.Today)];

        Assert.True(day.LateArrival);
        Assert.True(day.EarlyLeave);
    }

    [Fact]
    public void 休日の勤務は休日労働として集計され時間外にはならない()
    {
        var world = Ready();
        var 土曜 = world.Today.AddDays(3);
        Assert.Equal(DayOfWeek.Saturday, 土曜.DayOfWeek);

        world.Do(new ClockIn { EmployeeId = "E1", Date = 土曜, Time = new TimeOnly(9, 0) });
        world.Do(new ClockOut { EmployeeId = "E1", Date = 土曜, Time = new TimeOnly(20, 0) });

        var day = world.State.WorkDays[WorkDay.KeyOf("E1", 土曜)];

        Assert.True(day.IsHoliday);
        Assert.Equal(0, day.OvertimeMinutes);
        Assert.Equal(600, day.HolidayWorkMinutes);
    }

    [Fact]
    public void 会社休日を登録するとその日は休日扱いになる()
    {
        var world = Ready();
        var 平日 = world.Today.AddDays(1);
        world.Do(new RegisterCompanyHoliday { Date = 平日 });

        world.Do(new ClockIn { EmployeeId = "E1", Date = 平日, Time = new TimeOnly(9, 0) });
        world.Do(new ClockOut { EmployeeId = "E1", Date = 平日, Time = new TimeOnly(18, 0) });

        Assert.True(world.State.WorkDays[WorkDay.KeyOf("E1", 平日)].IsHoliday);
    }

    [Fact]
    public void 休憩を登録すると労働時間から差し引かれる()
    {
        var world = Ready();
        world.Do(new ClockIn { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(9, 0) });
        world.Do(new RecordBreak { EmployeeId = "E1", Date = world.Today, Minutes = 90 });
        world.Do(new ClockOut { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(18, 0) });

        Assert.Equal(450, world.State.WorkDays[WorkDay.KeyOf("E1", world.Today)].WorkMinutes);
    }

    [Fact]
    public void 二重に出勤打刻はできない()
    {
        var world = Ready();
        world.Do(new ClockIn { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(9, 0) });

        var error = world.Rejects(new ClockIn { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(9, 5) });
        Assert.Contains("既に出勤打刻", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 出勤打刻なしに退勤打刻はできない()
    {
        var world = Ready();
        var error = world.Rejects(new ClockOut { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(18, 0) });
        Assert.Contains("出勤打刻がありません", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 勤怠を修正すると理由と担当者が残る()
    {
        var world = Ready();
        world.Do(new ClockIn { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(9, 0) });
        world.Do(new ClockOut { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(18, 0) });

        world.Do(new CorrectWorkDay
        {
            EmployeeId = "E1", Date = world.Today,
            Start = new TimeOnly(8, 30), Reason = "打刻漏れの修正",
        }, actor: "上長A");

        var day = world.State.WorkDays[WorkDay.KeyOf("E1", world.Today)];

        Assert.Equal(510, day.WorkMinutes);
        Assert.Single(day.Corrections);
        Assert.Equal("上長A", day.Corrections[0].ActorId);
        Assert.Equal("打刻漏れの修正", day.Corrections[0].Comment);
    }

    [Fact]
    public void 締めた月は打刻も修正もできない()
    {
        var world = Ready();
        world.Do(new ClockIn { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(9, 0) });
        world.Do(new ClockOut { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(18, 0) });
        world.Do(new CloseMonthlyAttendance { EmployeeId = "E1", Month = world.Today.ToString("yyyy-MM") });

        var error = world.Rejects(new ClockIn
        {
            EmployeeId = "E1", Date = world.Today.AddDays(1), Time = new TimeOnly(9, 0),
        });

        Assert.Contains("締め済み", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 締めを解除すればまた打刻できる()
    {
        var world = Ready();
        var month = world.Today.ToString("yyyy-MM");
        world.Do(new ClockIn { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(9, 0) });
        world.Do(new ClockOut { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(18, 0) });
        world.Do(new CloseMonthlyAttendance { EmployeeId = "E1", Month = month });
        world.Do(new ReopenMonthlyAttendance { EmployeeId = "E1", Month = month, Reason = "打刻漏れがあったため" });

        world.Do(new ClockIn { EmployeeId = "E1", Date = world.Today.AddDays(1), Time = new TimeOnly(9, 0) });

        Assert.True(world.State.WorkDays.ContainsKey(WorkDay.KeyOf("E1", world.Today.AddDays(1))));
    }

    [Fact]
    public void 月次を締めると集計値が確定する()
    {
        var world = Ready();
        var month = world.Today.ToString("yyyy-MM");

        for (var i = 0; i < 3; i++)
        {
            var date = world.Today.AddDays(i);
            world.Do(new ClockIn { EmployeeId = "E1", Date = date, Time = new TimeOnly(9, 0) });
            world.Do(new ClockOut { EmployeeId = "E1", Date = date, Time = new TimeOnly(19, 0) });
        }

        world.Do(new CloseMonthlyAttendance { EmployeeId = "E1", Month = month }, actor: "人事担当");

        var closing = world.State.AttendanceClosings[AttendanceClosing.KeyOf("E1", month)];

        Assert.Equal(3, closing.AttendedDays);
        Assert.Equal(540 * 3, closing.WorkMinutes);
        Assert.Equal(60 * 3, closing.OvertimeMinutes);
        Assert.Equal("人事担当", closing.ClosedBy);
    }

    [Fact]
    public void 同じ月を二重に締められない()
    {
        var world = Ready();
        var month = world.Today.ToString("yyyy-MM");
        world.Do(new CloseMonthlyAttendance { EmployeeId = "E1", Month = month });

        Assert.Contains("既に締め済み",
            world.Rejects(new CloseMonthlyAttendance { EmployeeId = "E1", Month = month }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 有給を申請して承認すると残日数が減る()
    {
        var world = Ready();
        world.Do(new GrantPaidLeave { EmployeeId = "E1", FiscalYear = 2026, Days = 20 });

        var id = world.DoAndGetId(new RequestLeave
        {
            EmployeeId = "E1", Kind = LeaveKind.年次有給,
            From = world.Today.AddDays(7), To = world.Today.AddDays(8), Reason = "私用",
        }, "休暇");

        world.Do(new DecideLeave { LeaveRequestId = id, Approve = true }, actor: "上長A");

        var balance = world.State.LeaveBalances[LeaveBalance.KeyOf("E1", 2026)];

        Assert.Equal(2m, balance.Used);
        Assert.Equal(18m, balance.Remaining);
        Assert.Equal(DocumentStatus.承認済, world.State.LeaveRequests[id].Status);
    }

    [Fact]
    public void 却下した休暇では残日数が減らない()
    {
        var world = Ready();
        world.Do(new GrantPaidLeave { EmployeeId = "E1", FiscalYear = 2026, Days = 10 });

        var id = world.DoAndGetId(new RequestLeave
        {
            EmployeeId = "E1", Kind = LeaveKind.年次有給,
            From = world.Today.AddDays(7), To = world.Today.AddDays(7),
        }, "休暇");

        world.Do(new DecideLeave { LeaveRequestId = id, Approve = false, Comment = "業務都合" });

        Assert.Equal(0m, world.State.LeaveBalances[LeaveBalance.KeyOf("E1", 2026)].Used);
        Assert.Equal(DocumentStatus.却下, world.State.LeaveRequests[id].Status);
    }

    [Fact]
    public void 残日数を超える有給は承認できない()
    {
        var world = Ready();
        world.Do(new GrantPaidLeave { EmployeeId = "E1", FiscalYear = 2026, Days = 1 });

        var id = world.DoAndGetId(new RequestLeave
        {
            EmployeeId = "E1", Kind = LeaveKind.年次有給,
            From = world.Today.AddDays(7), To = world.Today.AddDays(10),
        }, "休暇");

        Assert.Contains("有給残が足りません",
            world.Rejects(new DecideLeave { LeaveRequestId = id, Approve = true }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 休暇の日数は土日と会社休日を除いて数える()
    {
        var world = Ready();
        // 水曜から翌週月曜まで（土日を含む 6 日間）→ 勤務日は 4 日。
        var id = world.DoAndGetId(new RequestLeave
        {
            EmployeeId = "E1", Kind = LeaveKind.特別休暇,
            From = world.Today, To = world.Today.AddDays(5),
        }, "休暇");

        Assert.Equal(4m, world.State.LeaveRequests[id].Days);
    }

    [Fact]
    public void 勤務日を含まない期間は申請できない()
    {
        var world = Ready();
        var 土曜 = world.Today.AddDays(3);

        Assert.Contains("勤務日が含まれていません",
            world.Rejects(new RequestLeave
            {
                EmployeeId = "E1", Kind = LeaveKind.年次有給, From = 土曜, To = 土曜.AddDays(1),
            }).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void 処理済みの休暇申請は再度処理できない()
    {
        var world = Ready();
        world.Do(new GrantPaidLeave { EmployeeId = "E1", FiscalYear = 2026, Days = 5 });
        var id = world.DoAndGetId(new RequestLeave
        {
            EmployeeId = "E1", Kind = LeaveKind.年次有給,
            From = world.Today.AddDays(7), To = world.Today.AddDays(7),
        }, "休暇");

        world.Do(new DecideLeave { LeaveRequestId = id, Approve = true });

        Assert.Throws<WorkMg.Core.BusinessRuleException>(() =>
            world.Do(new DecideLeave { LeaveRequestId = id, Approve = false }));
    }

    [Fact]
    public void 年度は4月始まりで数える()
    {
        Assert.Equal(2026, AttendanceCalculator.FiscalYearOf(new DateOnly(2026, 4, 1)));
        Assert.Equal(2026, AttendanceCalculator.FiscalYearOf(new DateOnly(2027, 3, 31)));
        Assert.Equal(2025, AttendanceCalculator.FiscalYearOf(new DateOnly(2026, 3, 31)));
    }

    [Fact]
    public void 退勤が出勤より前だと受け付けない()
    {
        var world = Ready();
        world.Do(new ClockIn { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(18, 0) });

        Assert.Contains("退勤時刻は出勤時刻より後",
            world.Rejects(new ClockOut { EmployeeId = "E1", Date = world.Today, Time = new TimeOnly(9, 0) }).Message,
            StringComparison.Ordinal);
    }
}
