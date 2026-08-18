using System.Collections.Immutable;
using WorkMg.Core;

namespace WorkMg.Domain.Modules;

// ---------- 経費の中身 ----------

/// <summary>経費の 1 行。</summary>
public sealed record ExpenseLine
{
    public required ExpenseCategory Category { get; init; }
    public required decimal Amount { get; init; }
    public decimal TaxRate { get; init; } = 0.10m;
    public string? Note { get; init; }

    /// <summary>領収書の有無。</summary>
    public bool HasReceipt { get; init; } = true;
}

/// <summary>経費申請。</summary>
public sealed record ExpenseClaim
{
    public required string Id { get; init; }
    public required string EmployeeId { get; init; }
    public required DateOnly Date { get; init; }
    public required ImmutableArray<ExpenseLine> Lines { get; init; }
    public DocumentStatus Status { get; init; } = DocumentStatus.申請中;
    public DateOnly? SettledOn { get; init; }
    public ImmutableArray<ApprovalEntry> Trail { get; init; } = [];

    public decimal Total
    {
        get
        {
            var total = 0m;
            foreach (var line in Lines)
            {
                total += Amounts.Money(line.Amount);
            }

            return total;
        }
    }
}

// ---------- 操作 ----------

public sealed record SubmitExpenseClaim : ChangeDetail
{
    public required string EmployeeId { get; init; }
    public required DateOnly Date { get; init; }
    public required ImmutableArray<ExpenseLine> Lines { get; init; }
}

public sealed record DecideExpenseClaim : ChangeDetail
{
    public required string ExpenseClaimId { get; init; }
    public required bool Approve { get; init; }
    public string? Comment { get; init; }
}

public sealed record SettleExpenseClaim : ChangeDetail
{
    public required string ExpenseClaimId { get; init; }
    public required DateOnly Date { get; init; }
}

// ---------- 業務ルール ----------

public static class ExpenseRules
{
    /// <summary>領収書なしで申請できる 1 行あたりの上限額。</summary>
    public const decimal ReceiptFreeLimit = 3000m;

    public static RuleSet<BusinessState> Register(RuleSet<BusinessState> rules) => rules
        .On<SubmitExpenseClaim>((state, detail, context) =>
        {
            state.RequireEmployee(detail.EmployeeId);

            if (detail.Lines.IsDefaultOrEmpty)
            {
                throw new BusinessRuleException("経費の明細を 1 行以上入力してください。");
            }

            foreach (var line in detail.Lines)
            {
                Guard.Positive(line.Amount, "経費金額");
                if (!line.HasReceipt && line.Amount > ReceiptFreeLimit)
                {
                    throw new BusinessRuleException(
                        $"領収書がない明細は {ReceiptFreeLimit} 円までです（{line.Category} {line.Amount} 円）。");
                }
            }

            var id = context.NewId("経費");
            return state with
            {
                ExpenseClaims = state.ExpenseClaims.SetItem(id, new ExpenseClaim
                {
                    Id = id,
                    EmployeeId = detail.EmployeeId,
                    Date = detail.Date,
                    Lines = detail.Lines,
                    Status = DocumentStatus.申請中,
                    Trail =
                    [
                        new ApprovalEntry { ActorId = context.ActorId, Action = "申請", At = context.OccurredAt },
                    ],
                }),
            };
        })
        .On<DecideExpenseClaim>((state, detail, context) =>
        {
            var claim = state.RequireExpenseClaim(detail.ExpenseClaimId);
            if (claim.Status != DocumentStatus.申請中)
            {
                throw new BusinessRuleException($"経費申請 {claim.Id} は既に {claim.Status} です。");
            }

            if (string.Equals(claim.EmployeeId, context.ActorId, StringComparison.Ordinal))
            {
                throw new BusinessRuleException("自分が申請した経費は自分では承認できません。");
            }

            return state with
            {
                ExpenseClaims = state.ExpenseClaims.SetItem(claim.Id, claim with
                {
                    Status = detail.Approve ? DocumentStatus.承認済 : DocumentStatus.却下,
                    Trail = claim.Trail.Add(new ApprovalEntry
                    {
                        ActorId = context.ActorId,
                        Action = detail.Approve ? "承認" : "却下",
                        At = context.OccurredAt,
                        Comment = detail.Comment,
                    }),
                }),
            };
        })
        .On<SettleExpenseClaim>((state, detail, context) =>
        {
            var claim = state.RequireExpenseClaim(detail.ExpenseClaimId);
            if (claim.Status != DocumentStatus.承認済)
            {
                throw new BusinessRuleException($"経費申請 {claim.Id} は承認されていないため精算できません。");
            }

            return state with
            {
                ExpenseClaims = state.ExpenseClaims.SetItem(claim.Id, claim with
                {
                    Status = DocumentStatus.完了,
                    SettledOn = detail.Date,
                    Trail = claim.Trail.Add(new ApprovalEntry
                    {
                        ActorId = context.ActorId,
                        Action = "精算",
                        At = context.OccurredAt,
                    }),
                }),
                Totals = state.Totals with { ExpenseAmount = state.Totals.ExpenseAmount.Add(claim.Total) },
            };
        });
}
