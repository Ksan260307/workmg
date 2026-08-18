using System.Collections.Immutable;
using WorkMg.Core;

namespace WorkMg.Domain.Modules;

// ---------- 台帳（マスタ）の中身 ----------

/// <summary>部門。</summary>
public sealed record Department
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? ParentId { get; init; }
    public bool Active { get; init; } = true;
}

/// <summary>社員。</summary>
public sealed record Employee
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string DepartmentId { get; init; }

    /// <summary>1 時間あたりの社内原価。工数の原価計算に使う。</summary>
    public decimal HourlyCost { get; init; }

    /// <summary>始業時刻。</summary>
    public TimeOnly StartTime { get; init; } = new(9, 0);

    /// <summary>終業時刻。</summary>
    public TimeOnly EndTime { get; init; } = new(18, 0);

    /// <summary>所定の休憩時間（分）。</summary>
    public int StandardBreakMinutes { get; init; } = 60;

    /// <summary>所定労働時間（分）。これを超えた分を時間外として集計する。</summary>
    public int StandardWorkMinutes { get; init; } = 480;

    public DateOnly HireDate { get; init; }
    public bool Retired { get; init; }

    /// <summary>画面で何を見られるかを決める役割。</summary>
    public ImmutableArray<string> Roles { get; init; } = [];
}

/// <summary>取引先（得意先・仕入先）。</summary>
public sealed record Partner
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public PartnerKind Kind { get; init; } = PartnerKind.得意先;

    /// <summary>締め日（31 は月末）。</summary>
    public int ClosingDay { get; init; } = 31;

    /// <summary>締めてから支払・入金までの日数。</summary>
    public int PaymentTermDays { get; init; } = 30;

    /// <summary>与信限度額。0 なら無制限。</summary>
    public decimal CreditLimit { get; init; }

    public bool Active { get; init; } = true;
}

/// <summary>商品。</summary>
public sealed record Product
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Unit { get; init; } = "個";
    public decimal SalesPrice { get; init; }
    public decimal PurchasePrice { get; init; }
    public decimal TaxRate { get; init; } = 0.10m;

    /// <summary>これを下回ったら発注を促す数量。</summary>
    public decimal SafetyStock { get; init; }

    public bool Active { get; init; } = true;
}

/// <summary>倉庫。</summary>
public sealed record Warehouse
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public bool Active { get; init; } = true;
}

/// <summary>案件（プロジェクト）。</summary>
public sealed record Project
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? PartnerId { get; init; }
    public decimal BudgetAmount { get; init; }
    public decimal BudgetHours { get; init; }
    public DateOnly StartDate { get; init; }
    public DateOnly EndDate { get; init; }
    public DocumentStatus Status { get; init; } = DocumentStatus.承認済;
}

// ---------- 操作 ----------

public sealed record RegisterDepartment : ChangeDetail
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? ParentId { get; init; }
}

public sealed record RegisterEmployee : ChangeDetail
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string DepartmentId { get; init; }
    public decimal HourlyCost { get; init; }
    public TimeOnly StartTime { get; init; } = new(9, 0);
    public TimeOnly EndTime { get; init; } = new(18, 0);
    public int StandardBreakMinutes { get; init; } = 60;
    public int StandardWorkMinutes { get; init; } = 480;
    public DateOnly HireDate { get; init; }
    public ImmutableArray<string> Roles { get; init; } = [];
}

public sealed record RetireEmployee : ChangeDetail
{
    public required string EmployeeId { get; init; }
    public required DateOnly RetireDate { get; init; }
}

public sealed record RegisterPartner : ChangeDetail
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public PartnerKind Kind { get; init; } = PartnerKind.得意先;
    public int ClosingDay { get; init; } = 31;
    public int PaymentTermDays { get; init; } = 30;
    public decimal CreditLimit { get; init; }
}

public sealed record RegisterProduct : ChangeDetail
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Unit { get; init; } = "個";
    public decimal SalesPrice { get; init; }
    public decimal PurchasePrice { get; init; }
    public decimal TaxRate { get; init; } = 0.10m;
    public decimal SafetyStock { get; init; }
}

public sealed record RegisterWarehouse : ChangeDetail
{
    public required string Id { get; init; }
    public required string Name { get; init; }
}

public sealed record RegisterProject : ChangeDetail
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? PartnerId { get; init; }
    public decimal BudgetAmount { get; init; }
    public decimal BudgetHours { get; init; }
    public DateOnly StartDate { get; init; }
    public DateOnly EndDate { get; init; }
}

public sealed record CloseProject : ChangeDetail
{
    public required string ProjectId { get; init; }
}

// ---------- 業務ルール ----------

public static class MasterRules
{
    public static RuleSet<BusinessState> Register(RuleSet<BusinessState> rules) => rules
        .On<RegisterDepartment>((state, detail, _) =>
        {
            Guard.Text(detail.Id, "部門コード");
            Guard.Text(detail.Name, "部門名");
            if (detail.ParentId is { } parent && !state.Departments.ContainsKey(parent))
            {
                throw new BusinessRuleException($"上位部門 {parent} が登録されていません。");
            }

            return state with
            {
                Departments = state.Departments.SetItem(detail.Id, new Department
                {
                    Id = detail.Id,
                    Name = detail.Name,
                    ParentId = detail.ParentId,
                }),
            };
        })
        .On<RegisterEmployee>((state, detail, _) =>
        {
            Guard.Text(detail.Id, "社員コード");
            Guard.Text(detail.Name, "氏名");
            if (!state.Departments.ContainsKey(detail.DepartmentId))
            {
                throw new BusinessRuleException($"部門 {detail.DepartmentId} が登録されていません。");
            }

            Guard.NotNegative(detail.HourlyCost, "時間あたり原価");
            if (detail.EndTime <= detail.StartTime)
            {
                throw new BusinessRuleException("終業時刻は始業時刻より後にしてください。");
            }

            if (detail.StandardWorkMinutes is < 0 or > 1440)
            {
                throw new BusinessRuleException("所定労働時間は 0〜1440 分で指定してください。");
            }

            return state with
            {
                Employees = state.Employees.SetItem(detail.Id, new Employee
                {
                    Id = detail.Id,
                    Name = detail.Name,
                    DepartmentId = detail.DepartmentId,
                    HourlyCost = detail.HourlyCost,
                    StartTime = detail.StartTime,
                    EndTime = detail.EndTime,
                    StandardBreakMinutes = detail.StandardBreakMinutes,
                    StandardWorkMinutes = detail.StandardWorkMinutes,
                    HireDate = detail.HireDate,
                    Roles = detail.Roles,
                }),
            };
        })
        .On<RetireEmployee>((state, detail, _) =>
        {
            var employee = state.RequireEmployee(detail.EmployeeId);
            return state with
            {
                Employees = state.Employees.SetItem(employee.Id, employee with { Retired = true }),
            };
        })
        .On<RegisterPartner>((state, detail, _) =>
        {
            Guard.Text(detail.Id, "取引先コード");
            Guard.Text(detail.Name, "取引先名");
            if (detail.ClosingDay is < 1 or > 31)
            {
                throw new BusinessRuleException("締め日は 1〜31 で指定してください（31 は月末扱い）。");
            }

            Guard.NotNegative(detail.CreditLimit, "与信限度額");

            return state with
            {
                Partners = state.Partners.SetItem(detail.Id, new Partner
                {
                    Id = detail.Id,
                    Name = detail.Name,
                    Kind = detail.Kind,
                    ClosingDay = detail.ClosingDay,
                    PaymentTermDays = detail.PaymentTermDays,
                    CreditLimit = detail.CreditLimit,
                }),
            };
        })
        .On<RegisterProduct>((state, detail, _) =>
        {
            Guard.Text(detail.Id, "商品コード");
            Guard.Text(detail.Name, "商品名");
            Guard.NotNegative(detail.SalesPrice, "販売単価");
            Guard.NotNegative(detail.PurchasePrice, "仕入単価");
            Guard.NotNegative(detail.SafetyStock, "安全在庫");
            if (detail.TaxRate is < 0 or > 1)
            {
                throw new BusinessRuleException("税率は 0〜1 の範囲で指定してください（10% なら 0.1）。");
            }

            return state with
            {
                Products = state.Products.SetItem(detail.Id, new Product
                {
                    Id = detail.Id,
                    Name = detail.Name,
                    Unit = detail.Unit,
                    SalesPrice = detail.SalesPrice,
                    PurchasePrice = detail.PurchasePrice,
                    TaxRate = detail.TaxRate,
                    SafetyStock = detail.SafetyStock,
                }),
            };
        })
        .On<RegisterWarehouse>((state, detail, _) =>
        {
            Guard.Text(detail.Id, "倉庫コード");
            Guard.Text(detail.Name, "倉庫名");
            return state with
            {
                Warehouses = state.Warehouses.SetItem(detail.Id, new Warehouse
                {
                    Id = detail.Id,
                    Name = detail.Name,
                }),
            };
        })
        .On<RegisterProject>((state, detail, _) =>
        {
            Guard.Text(detail.Id, "案件コード");
            Guard.Text(detail.Name, "案件名");
            if (detail.PartnerId is { } partner && !state.Partners.ContainsKey(partner))
            {
                throw new BusinessRuleException($"取引先 {partner} が登録されていません。");
            }

            if (detail.EndDate < detail.StartDate)
            {
                throw new BusinessRuleException("終了日は開始日以降にしてください。");
            }

            Guard.NotNegative(detail.BudgetAmount, "予算金額");
            Guard.NotNegative(detail.BudgetHours, "予定工数");

            return state with
            {
                Projects = state.Projects.SetItem(detail.Id, new Project
                {
                    Id = detail.Id,
                    Name = detail.Name,
                    PartnerId = detail.PartnerId,
                    BudgetAmount = detail.BudgetAmount,
                    BudgetHours = detail.BudgetHours,
                    StartDate = detail.StartDate,
                    EndDate = detail.EndDate,
                }),
            };
        })
        .On<CloseProject>((state, detail, _) =>
        {
            var project = state.RequireProject(detail.ProjectId);
            return state with
            {
                Projects = state.Projects.SetItem(project.Id, project with { Status = DocumentStatus.完了 }),
            };
        });
}

/// <summary>入力の妥当性を確かめる共通処理。</summary>
public static class Guard
{
    public static void Text(string value, string label)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new BusinessRuleException($"{label}は必須です。");
        }
    }

    public static void NotNegative(decimal value, string label)
    {
        if (value < 0)
        {
            throw new BusinessRuleException($"{label}に負の値は指定できません（{value}）。");
        }
    }

    public static void Positive(decimal value, string label)
    {
        if (value <= 0)
        {
            throw new BusinessRuleException($"{label}は 0 より大きい値を指定してください（{value}）。");
        }
    }
}
