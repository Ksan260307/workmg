using System.Collections.Immutable;
using WorkMg.Core;

namespace WorkMg.Domain.Modules;

// ---------- 売上の中身 ----------

/// <summary>見積。</summary>
public sealed record Quotation
{
    public required string Id { get; init; }
    public required string PartnerId { get; init; }
    public required DateOnly Date { get; init; }
    public required DateOnly ValidUntil { get; init; }
    public required ImmutableArray<DocumentLine> Lines { get; init; }
    public DocumentStatus Status { get; init; } = DocumentStatus.下書き;
    public ImmutableArray<ApprovalEntry> Trail { get; init; } = [];

    public decimal Subtotal => LineTotals.Subtotal(Lines);
    public decimal Tax => LineTotals.Tax(Lines);
    public decimal Total => Subtotal + Tax;
}

/// <summary>受注。</summary>
public sealed record SalesOrder
{
    public required string Id { get; init; }
    public required string PartnerId { get; init; }
    public string? QuotationId { get; init; }
    public string? ProjectId { get; init; }
    public required string WarehouseId { get; init; }
    public required DateOnly OrderDate { get; init; }
    public required DateOnly DueDate { get; init; }
    public required ImmutableArray<DocumentLine> Lines { get; init; }
    public DocumentStatus Status { get; init; } = DocumentStatus.承認済;
    public ImmutableArray<ApprovalEntry> Trail { get; init; } = [];

    public decimal Subtotal => LineTotals.Subtotal(Lines);
    public decimal Tax => LineTotals.Tax(Lines);
    public decimal Total => Subtotal + Tax;

    /// <summary>まだ出荷していない金額。</summary>
    public decimal RemainingAmount
        => Amounts.Money(Lines.Sum(l => l.RemainingQuantity * l.UnitPrice));

    public bool FullyShipped => Lines.All(l => l.RemainingQuantity <= 0);
}

/// <summary>出荷。</summary>
public sealed record Shipment
{
    public required string Id { get; init; }
    public required string SalesOrderId { get; init; }
    public required string WarehouseId { get; init; }
    public required DateOnly Date { get; init; }
    public required ImmutableArray<ShipmentLine> Lines { get; init; }
    public decimal CostAmount { get; init; }
}

public sealed record ShipmentLine
{
    public required string ProductId { get; init; }
    public required decimal Quantity { get; init; }
    public decimal UnitCost { get; init; }
}

/// <summary>請求。</summary>
public sealed record Invoice
{
    public required string Id { get; init; }
    public required string PartnerId { get; init; }
    public string? SalesOrderId { get; init; }
    public required DateOnly Date { get; init; }
    public required DateOnly DueDate { get; init; }
    public required ImmutableArray<DocumentLine> Lines { get; init; }
    public decimal PaidAmount { get; init; }
    public DocumentStatus Status { get; init; } = DocumentStatus.承認済;

    public decimal Subtotal => LineTotals.Subtotal(Lines);
    public decimal Tax => LineTotals.Tax(Lines);
    public decimal Total => Subtotal + Tax;

    /// <summary>未入金額。</summary>
    public decimal OutstandingAmount => Total - PaidAmount;
}

/// <summary>入金。</summary>
public sealed record MoneyReceipt
{
    public required string Id { get; init; }
    public required string PartnerId { get; init; }
    public required string InvoiceId { get; init; }
    public required DateOnly Date { get; init; }
    public required decimal Amount { get; init; }
    public string Method { get; init; } = "振込";
}

/// <summary>伝票を作るときの明細入力。</summary>
public sealed record LineInput
{
    public required string ProductId { get; init; }
    public required decimal Quantity { get; init; }

    /// <summary>単価。省略すると商品台帳の単価を使う。</summary>
    public decimal? UnitPrice { get; init; }
}

// ---------- 操作 ----------

public sealed record CreateQuotation : ChangeDetail
{
    public required string PartnerId { get; init; }
    public required DateOnly Date { get; init; }
    public required DateOnly ValidUntil { get; init; }
    public required ImmutableArray<LineInput> Lines { get; init; }
}

public sealed record DecideQuotation : ChangeDetail
{
    public required string QuotationId { get; init; }
    public required bool Accepted { get; init; }
    public string? Comment { get; init; }
}

public sealed record PlaceSalesOrder : ChangeDetail
{
    public required string PartnerId { get; init; }
    public string? QuotationId { get; init; }
    public string? ProjectId { get; init; }
    public required string WarehouseId { get; init; }
    public required DateOnly OrderDate { get; init; }
    public required DateOnly DueDate { get; init; }
    public required ImmutableArray<LineInput> Lines { get; init; }
}

public sealed record CancelSalesOrder : ChangeDetail
{
    public required string SalesOrderId { get; init; }
    public required string Reason { get; init; }
}

public sealed record ShipSalesOrder : ChangeDetail
{
    public required string SalesOrderId { get; init; }
    public required DateOnly Date { get; init; }
    public required ImmutableArray<LineInput> Lines { get; init; }
}

public sealed record IssueInvoice : ChangeDetail
{
    public required string SalesOrderId { get; init; }
    public required DateOnly Date { get; init; }
}

public sealed record RecordReceipt : ChangeDetail
{
    public required string InvoiceId { get; init; }
    public required DateOnly Date { get; init; }
    public required decimal Amount { get; init; }
    public string Method { get; init; } = "振込";
}

// ---------- 業務ルール ----------

public static class SalesRules
{
    public static RuleSet<BusinessState> Register(RuleSet<BusinessState> rules) => rules
        .On<CreateQuotation>((state, detail, context) =>
        {
            var partner = state.RequirePartner(detail.PartnerId);
            RequireCustomer(partner);

            if (detail.ValidUntil < detail.Date)
            {
                throw new BusinessRuleException("有効期限は見積日以降にしてください。");
            }

            var lines = BuildLines(state, detail.Lines, useSalesPrice: true);
            var id = context.NewId("見積");

            return state with
            {
                Quotations = state.Quotations.SetItem(id, new Quotation
                {
                    Id = id,
                    PartnerId = detail.PartnerId,
                    Date = detail.Date,
                    ValidUntil = detail.ValidUntil,
                    Lines = lines,
                    Status = DocumentStatus.申請中,
                    Trail =
                    [
                        new ApprovalEntry { ActorId = context.ActorId, Action = "作成", At = context.OccurredAt },
                    ],
                }),
            };
        })
        .On<DecideQuotation>((state, detail, context) =>
        {
            var quotation = state.RequireQuotation(detail.QuotationId);
            if (quotation.Status is DocumentStatus.完了 or DocumentStatus.却下)
            {
                throw new BusinessRuleException($"見積 {quotation.Id} は既に {quotation.Status} です。");
            }

            return state with
            {
                Quotations = state.Quotations.SetItem(quotation.Id, quotation with
                {
                    Status = detail.Accepted ? DocumentStatus.完了 : DocumentStatus.却下,
                    Trail = quotation.Trail.Add(new ApprovalEntry
                    {
                        ActorId = context.ActorId,
                        Action = detail.Accepted ? "受注" : "失注",
                        At = context.OccurredAt,
                        Comment = detail.Comment,
                    }),
                }),
            };
        })
        .On<PlaceSalesOrder>((state, detail, context) =>
        {
            var partner = state.RequirePartner(detail.PartnerId);
            RequireCustomer(partner);
            state.RequireWarehouse(detail.WarehouseId);

            if (detail.ProjectId is { } projectId)
            {
                state.RequireProject(projectId);
            }

            if (detail.QuotationId is { } quotationId)
            {
                state.RequireQuotation(quotationId);
            }

            if (detail.DueDate < detail.OrderDate)
            {
                throw new BusinessRuleException("納期は受注日以降にしてください。");
            }

            var lines = BuildLines(state, detail.Lines, useSalesPrice: true);
            var total = LineTotals.Total(lines);

            if (partner.CreditLimit > 0)
            {
                var outstanding = OutstandingReceivable(state, partner.Id);
                if (outstanding + total > partner.CreditLimit)
                {
                    throw new BusinessRuleException(
                        $"与信限度額を超えます（未回収 {outstanding} ＋ 今回 {total} > 限度 {partner.CreditLimit}）。");
                }
            }

            var id = context.NewId("受注");
            var next = state with
            {
                SalesOrders = state.SalesOrders.SetItem(id, new SalesOrder
                {
                    Id = id,
                    PartnerId = detail.PartnerId,
                    QuotationId = detail.QuotationId,
                    ProjectId = detail.ProjectId,
                    WarehouseId = detail.WarehouseId,
                    OrderDate = detail.OrderDate,
                    DueDate = detail.DueDate,
                    Lines = lines,
                    Status = DocumentStatus.承認済,
                    Trail =
                    [
                        new ApprovalEntry { ActorId = context.ActorId, Action = "受注", At = context.OccurredAt },
                    ],
                }),
            };

            // 在庫がある分だけ押さえておく。足りなくても受注自体は受け付ける。
            foreach (var line in lines.OrderBy(l => l.ProductId, StringComparer.Ordinal))
            {
                var balance = next.StockOf(detail.WarehouseId, line.ProductId);
                var reserve = Math.Min(balance.AvailableQuantity, line.Quantity);
                if (reserve > 0)
                {
                    next = next with
                    {
                        StockBalances = next.StockBalances.SetItem(balance.Key, balance with
                        {
                            ReservedQuantity = balance.ReservedQuantity + reserve,
                        }),
                    };
                }
            }

            return next;
        })
        .On<CancelSalesOrder>((state, detail, context) =>
        {
            var order = state.RequireSalesOrder(detail.SalesOrderId);
            Guard.Text(detail.Reason, "取消理由");

            if (order.Status == DocumentStatus.取消)
            {
                throw new BusinessRuleException($"受注 {order.Id} は既に取り消されています。");
            }

            if (order.Lines.Any(l => l.CompletedQuantity > 0))
            {
                throw new BusinessRuleException($"受注 {order.Id} は出荷済みのため取り消せません。");
            }

            var next = state;
            foreach (var line in order.Lines.OrderBy(l => l.ProductId, StringComparer.Ordinal))
            {
                var balance = next.StockOf(order.WarehouseId, line.ProductId);
                var release = Math.Min(balance.ReservedQuantity, line.Quantity);
                if (release > 0)
                {
                    next = next with
                    {
                        StockBalances = next.StockBalances.SetItem(balance.Key, balance with
                        {
                            ReservedQuantity = balance.ReservedQuantity - release,
                        }),
                    };
                }
            }

            return next with
            {
                SalesOrders = next.SalesOrders.SetItem(order.Id, order with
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
        .On<ShipSalesOrder>((state, detail, context) =>
        {
            var order = state.RequireSalesOrder(detail.SalesOrderId);
            if (order.Status == DocumentStatus.取消)
            {
                throw new BusinessRuleException($"受注 {order.Id} は取消済みのため出荷できません。");
            }

            if (detail.Lines.IsDefaultOrEmpty)
            {
                throw new BusinessRuleException("出荷する明細を指定してください。");
            }

            var next = state;
            var lines = order.Lines;
            var shipmentLines = ImmutableArray.CreateBuilder<ShipmentLine>();
            var costTotal = 0m;
            var shippedQuantity = 0m;
            var subIndex = 0;

            foreach (var input in detail.Lines.OrderBy(l => l.ProductId, StringComparer.Ordinal))
            {
                Guard.Positive(input.Quantity, "出荷数量");

                var index = IndexOfProduct(lines, input.ProductId);
                if (index < 0)
                {
                    throw new BusinessRuleException($"受注 {order.Id} に商品 {input.ProductId} の明細がありません。");
                }

                var line = lines[index];
                if (input.Quantity > line.RemainingQuantity)
                {
                    throw new BusinessRuleException(
                        $"出荷数量が受注残を超えています（商品 {input.ProductId}: 受注残 {line.RemainingQuantity} / 出荷 {input.Quantity}）。");
                }

                // 押さえてあった分を解放してから在庫を減らす。
                var balance = next.StockOf(order.WarehouseId, input.ProductId);
                var release = Math.Min(balance.ReservedQuantity, input.Quantity);
                var unitCost = balance.AverageCost;
                next = next with
                {
                    StockBalances = next.StockBalances.SetItem(balance.Key, balance with
                    {
                        ReservedQuantity = balance.ReservedQuantity - release,
                    }),
                };

                next = InventoryRules.Decrease(next, context, order.WarehouseId, input.ProductId,
                    input.Quantity, StockMovementKind.出庫, order.Id, subIndex++);

                lines = lines.SetItem(index, line with { CompletedQuantity = line.CompletedQuantity + input.Quantity });
                shipmentLines.Add(new ShipmentLine
                {
                    ProductId = input.ProductId,
                    Quantity = input.Quantity,
                    UnitCost = unitCost,
                });

                costTotal += Amounts.Money(input.Quantity * unitCost);
                shippedQuantity += input.Quantity;
            }

            var updatedOrder = order with { Lines = lines };
            updatedOrder = updatedOrder with
            {
                Status = updatedOrder.FullyShipped ? DocumentStatus.完了 : DocumentStatus.一部完了,
            };

            var shipmentId = context.NewId("出荷");
            return next with
            {
                SalesOrders = next.SalesOrders.SetItem(order.Id, updatedOrder),
                Shipments = next.Shipments.SetItem(shipmentId, new Shipment
                {
                    Id = shipmentId,
                    SalesOrderId = order.Id,
                    WarehouseId = order.WarehouseId,
                    Date = detail.Date,
                    Lines = shipmentLines.ToImmutable(),
                    CostAmount = costTotal,
                }),
                Totals = next.Totals with
                {
                    ShippedQuantity = next.Totals.ShippedQuantity.Add(shippedQuantity),
                },
            };
        })
        .On<IssueInvoice>((state, detail, context) =>
        {
            var order = state.RequireSalesOrder(detail.SalesOrderId);
            var partner = state.RequirePartner(order.PartnerId);

            var billable = order.Lines
                .Where(l => l.UninvoicedQuantity > 0)
                .OrderBy(l => l.ProductId, StringComparer.Ordinal)
                .Select(l => new DocumentLine
                {
                    ProductId = l.ProductId,
                    Quantity = l.UninvoicedQuantity,
                    UnitPrice = l.UnitPrice,
                    TaxRate = l.TaxRate,
                })
                .ToImmutableArray();

            if (billable.Length == 0)
            {
                throw new BusinessRuleException($"受注 {order.Id} に請求できる出荷済みの数量がありません。");
            }

            var lines = order.Lines;
            foreach (var line in billable)
            {
                var index = IndexOfProduct(lines, line.ProductId);
                lines = lines.SetItem(index, lines[index] with
                {
                    InvoicedQuantity = lines[index].CompletedQuantity,
                });
            }

            var invoiceId = context.NewId("請求");
            var total = LineTotals.Total(billable);

            return state with
            {
                SalesOrders = state.SalesOrders.SetItem(order.Id, order with { Lines = lines }),
                Invoices = state.Invoices.SetItem(invoiceId, new Invoice
                {
                    Id = invoiceId,
                    PartnerId = order.PartnerId,
                    SalesOrderId = order.Id,
                    Date = detail.Date,
                    DueDate = detail.Date.AddDays(partner.PaymentTermDays),
                    Lines = billable,
                    Status = DocumentStatus.承認済,
                }),
                Totals = state.Totals with { SalesAmount = state.Totals.SalesAmount.Add(total) },
            };
        })
        .On<RecordReceipt>((state, detail, context) =>
        {
            var invoice = state.RequireInvoice(detail.InvoiceId);
            Guard.Positive(detail.Amount, "入金額");

            if (invoice.OutstandingAmount <= 0)
            {
                throw new BusinessRuleException($"請求 {invoice.Id} は既に全額入金済みです。");
            }

            if (detail.Amount > invoice.OutstandingAmount)
            {
                throw new BusinessRuleException(
                    $"入金額が未入金額を超えています（未入金 {invoice.OutstandingAmount} / 入金 {detail.Amount}）。");
            }

            var paid = invoice.PaidAmount + detail.Amount;
            var receiptId = context.NewId("入金");

            return state with
            {
                Invoices = state.Invoices.SetItem(invoice.Id, invoice with
                {
                    PaidAmount = paid,
                    Status = paid >= invoice.Total ? DocumentStatus.完了 : DocumentStatus.一部完了,
                }),
                Receipts = state.Receipts.SetItem(receiptId, new MoneyReceipt
                {
                    Id = receiptId,
                    PartnerId = invoice.PartnerId,
                    InvoiceId = invoice.Id,
                    Date = detail.Date,
                    Amount = detail.Amount,
                    Method = detail.Method,
                }),
                Totals = state.Totals with { ReceivedAmount = state.Totals.ReceivedAmount.Add(detail.Amount) },
            };
        });

    /// <summary>その取引先の未回収額。</summary>
    public static decimal OutstandingReceivable(BusinessState state, string partnerId)
    {
        var total = 0m;
        foreach (var invoice in state.Invoices.Values)
        {
            if (invoice.PartnerId == partnerId)
            {
                total += invoice.OutstandingAmount;
            }
        }

        return total;
    }

    internal static ImmutableArray<DocumentLine> BuildLines(
        BusinessState state, ImmutableArray<LineInput> inputs, bool useSalesPrice)
    {
        if (inputs.IsDefaultOrEmpty)
        {
            throw new BusinessRuleException("明細を 1 行以上指定してください。");
        }

        var builder = ImmutableArray.CreateBuilder<DocumentLine>();
        foreach (var input in inputs.OrderBy(l => l.ProductId, StringComparer.Ordinal))
        {
            var product = state.RequireProduct(input.ProductId);
            Guard.Positive(input.Quantity, "数量");

            var unitPrice = input.UnitPrice ?? (useSalesPrice ? product.SalesPrice : product.PurchasePrice);
            Guard.NotNegative(unitPrice, "単価");

            if (builder.Any(l => l.ProductId == input.ProductId))
            {
                throw new BusinessRuleException($"商品 {input.ProductId} が明細に重複しています。");
            }

            builder.Add(new DocumentLine
            {
                ProductId = input.ProductId,
                Quantity = input.Quantity,
                UnitPrice = unitPrice,
                TaxRate = product.TaxRate,
            });
        }

        return builder.ToImmutable();
    }

    internal static int IndexOfProduct(ImmutableArray<DocumentLine> lines, string productId)
    {
        for (var i = 0; i < lines.Length; i++)
        {
            if (string.Equals(lines[i].ProductId, productId, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private static void RequireCustomer(Partner partner)
    {
        if (partner.Kind == PartnerKind.仕入先)
        {
            throw new BusinessRuleException($"取引先 {partner.Id} は仕入先のため売上の相手になりません。");
        }
    }
}
