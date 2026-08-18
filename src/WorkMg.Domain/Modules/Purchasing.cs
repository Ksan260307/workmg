using System.Collections.Immutable;
using WorkMg.Core;

namespace WorkMg.Domain.Modules;

// ---------- 購買の中身 ----------

/// <summary>発注。</summary>
public sealed record PurchaseOrder
{
    public required string Id { get; init; }
    public required string PartnerId { get; init; }
    public required string WarehouseId { get; init; }
    public required DateOnly OrderDate { get; init; }
    public required DateOnly DueDate { get; init; }
    public required ImmutableArray<DocumentLine> Lines { get; init; }
    public DocumentStatus Status { get; init; } = DocumentStatus.承認済;

    /// <summary>入荷して仕入に計上した金額。</summary>
    public decimal ReceivedAmount { get; init; }

    /// <summary>支払済みの金額。</summary>
    public decimal PaidAmount { get; init; }

    public ImmutableArray<ApprovalEntry> Trail { get; init; } = [];

    public decimal Subtotal => LineTotals.Subtotal(Lines);
    public decimal Tax => LineTotals.Tax(Lines);
    public decimal Total => Subtotal + Tax;

    /// <summary>未払額。</summary>
    public decimal OutstandingAmount => ReceivedAmount - PaidAmount;

    public bool FullyReceived => Lines.All(l => l.RemainingQuantity <= 0);
}

/// <summary>入荷。</summary>
public sealed record GoodsReceipt
{
    public required string Id { get; init; }
    public required string PurchaseOrderId { get; init; }
    public required string WarehouseId { get; init; }
    public required DateOnly Date { get; init; }
    public required ImmutableArray<ShipmentLine> Lines { get; init; }
    public decimal Amount { get; init; }
}

/// <summary>支払。</summary>
public sealed record MoneyPayment
{
    public required string Id { get; init; }
    public required string PartnerId { get; init; }
    public string? PurchaseOrderId { get; init; }
    public required DateOnly Date { get; init; }
    public required decimal Amount { get; init; }
    public string Method { get; init; } = "振込";
}

// ---------- 操作 ----------

public sealed record PlacePurchaseOrder : ChangeDetail
{
    public required string PartnerId { get; init; }
    public required string WarehouseId { get; init; }
    public required DateOnly OrderDate { get; init; }
    public required DateOnly DueDate { get; init; }
    public required ImmutableArray<LineInput> Lines { get; init; }
}

public sealed record CancelPurchaseOrder : ChangeDetail
{
    public required string PurchaseOrderId { get; init; }
    public required string Reason { get; init; }
}

public sealed record ReceiveGoods : ChangeDetail
{
    public required string PurchaseOrderId { get; init; }
    public required DateOnly Date { get; init; }
    public required ImmutableArray<LineInput> Lines { get; init; }
}

public sealed record RecordPayment : ChangeDetail
{
    public required string PurchaseOrderId { get; init; }
    public required DateOnly Date { get; init; }
    public required decimal Amount { get; init; }
    public string Method { get; init; } = "振込";
}

// ---------- 業務ルール ----------

public static class PurchasingRules
{
    public static RuleSet<BusinessState> Register(RuleSet<BusinessState> rules) => rules
        .On<PlacePurchaseOrder>((state, detail, context) =>
        {
            var partner = state.RequirePartner(detail.PartnerId);
            if (partner.Kind == PartnerKind.得意先)
            {
                throw new BusinessRuleException($"取引先 {partner.Id} は得意先のため発注の相手になりません。");
            }

            state.RequireWarehouse(detail.WarehouseId);
            if (detail.DueDate < detail.OrderDate)
            {
                throw new BusinessRuleException("納期は発注日以降にしてください。");
            }

            var lines = SalesRules.BuildLines(state, detail.Lines, useSalesPrice: false);
            var id = context.NewId("発注");

            return state with
            {
                PurchaseOrders = state.PurchaseOrders.SetItem(id, new PurchaseOrder
                {
                    Id = id,
                    PartnerId = detail.PartnerId,
                    WarehouseId = detail.WarehouseId,
                    OrderDate = detail.OrderDate,
                    DueDate = detail.DueDate,
                    Lines = lines,
                    Status = DocumentStatus.承認済,
                    Trail =
                    [
                        new ApprovalEntry { ActorId = context.ActorId, Action = "発注", At = context.OccurredAt },
                    ],
                }),
            };
        })
        .On<CancelPurchaseOrder>((state, detail, context) =>
        {
            var order = state.RequirePurchaseOrder(detail.PurchaseOrderId);
            Guard.Text(detail.Reason, "取消理由");

            if (order.Status == DocumentStatus.取消)
            {
                throw new BusinessRuleException($"発注 {order.Id} は既に取り消されています。");
            }

            if (order.Lines.Any(l => l.CompletedQuantity > 0))
            {
                throw new BusinessRuleException($"発注 {order.Id} は入荷済みのため取り消せません。");
            }

            return state with
            {
                PurchaseOrders = state.PurchaseOrders.SetItem(order.Id, order with
                {
                    Status = DocumentStatus.取消,
                    Trail = order.Trail.Add(new ApprovalEntry
                    {
                        ActorId = context.ActorId,
                        Action = "取消",
                        At = context.OccurredAt,
                        Comment = detail.Reason,
                    }),
                }),
            };
        })
        .On<ReceiveGoods>((state, detail, context) =>
        {
            var order = state.RequirePurchaseOrder(detail.PurchaseOrderId);
            if (order.Status == DocumentStatus.取消)
            {
                throw new BusinessRuleException($"発注 {order.Id} は取消済みのため入荷できません。");
            }

            if (detail.Lines.IsDefaultOrEmpty)
            {
                throw new BusinessRuleException("入荷する明細を指定してください。");
            }

            var next = state;
            var lines = order.Lines;
            var receiptLines = ImmutableArray.CreateBuilder<ShipmentLine>();
            var amount = 0m;
            var subIndex = 0;

            foreach (var input in detail.Lines.OrderBy(l => l.ProductId, StringComparer.Ordinal))
            {
                Guard.Positive(input.Quantity, "入荷数量");

                var index = SalesRules.IndexOfProduct(lines, input.ProductId);
                if (index < 0)
                {
                    throw new BusinessRuleException($"発注 {order.Id} に商品 {input.ProductId} の明細がありません。");
                }

                var line = lines[index];
                if (input.Quantity > line.RemainingQuantity)
                {
                    throw new BusinessRuleException(
                        $"入荷数量が発注残を超えています（商品 {input.ProductId}: 発注残 {line.RemainingQuantity} / 入荷 {input.Quantity}）。");
                }

                var unitCost = input.UnitPrice ?? line.UnitPrice;
                next = InventoryRules.Increase(next, context, order.WarehouseId, input.ProductId,
                    input.Quantity, unitCost, StockMovementKind.入庫, order.Id, subIndex++);

                lines = lines.SetItem(index, line with
                {
                    CompletedQuantity = line.CompletedQuantity + input.Quantity,
                    InvoicedQuantity = line.CompletedQuantity + input.Quantity,
                });

                receiptLines.Add(new ShipmentLine
                {
                    ProductId = input.ProductId,
                    Quantity = input.Quantity,
                    UnitCost = unitCost,
                });

                var lineAmount = Amounts.Money(input.Quantity * unitCost);
                amount += lineAmount + Amounts.Money(lineAmount * line.TaxRate);
            }

            var updated = order with
            {
                Lines = lines,
                ReceivedAmount = order.ReceivedAmount + amount,
            };
            updated = updated with { Status = updated.FullyReceived ? DocumentStatus.完了 : DocumentStatus.一部完了 };

            var receiptId = context.NewId("入荷");
            return next with
            {
                PurchaseOrders = next.PurchaseOrders.SetItem(order.Id, updated),
                GoodsReceipts = next.GoodsReceipts.SetItem(receiptId, new GoodsReceipt
                {
                    Id = receiptId,
                    PurchaseOrderId = order.Id,
                    WarehouseId = order.WarehouseId,
                    Date = detail.Date,
                    Lines = receiptLines.ToImmutable(),
                    Amount = amount,
                }),
                Totals = next.Totals with { PurchaseAmount = next.Totals.PurchaseAmount.Add(amount) },
            };
        })
        .On<RecordPayment>((state, detail, context) =>
        {
            var order = state.RequirePurchaseOrder(detail.PurchaseOrderId);
            Guard.Positive(detail.Amount, "支払額");

            if (order.OutstandingAmount <= 0)
            {
                throw new BusinessRuleException($"発注 {order.Id} に未払の残高がありません。");
            }

            if (detail.Amount > order.OutstandingAmount)
            {
                throw new BusinessRuleException(
                    $"支払額が未払額を超えています（未払 {order.OutstandingAmount} / 支払 {detail.Amount}）。");
            }

            var paymentId = context.NewId("支払");
            return state with
            {
                PurchaseOrders = state.PurchaseOrders.SetItem(order.Id, order with
                {
                    PaidAmount = order.PaidAmount + detail.Amount,
                }),
                Payments = state.Payments.SetItem(paymentId, new MoneyPayment
                {
                    Id = paymentId,
                    PartnerId = order.PartnerId,
                    PurchaseOrderId = order.Id,
                    Date = detail.Date,
                    Amount = detail.Amount,
                    Method = detail.Method,
                }),
                Totals = state.Totals with { PaidAmount = state.Totals.PaidAmount.Add(detail.Amount) },
            };
        });

    /// <summary>その取引先の未払額。</summary>
    public static decimal OutstandingPayable(BusinessState state, string partnerId)
    {
        var total = 0m;
        foreach (var order in state.PurchaseOrders.Values)
        {
            if (order.PartnerId == partnerId)
            {
                total += order.OutstandingAmount;
            }
        }

        return total;
    }
}
