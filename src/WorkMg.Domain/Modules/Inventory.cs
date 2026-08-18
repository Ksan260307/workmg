using System.Collections.Immutable;
using WorkMg.Core;

namespace WorkMg.Domain.Modules;

// ---------- 倉庫の中身 ----------

/// <summary>倉庫ごと・商品ごとの在庫。</summary>
public sealed record StockBalance
{
    public required string WarehouseId { get; init; }
    public required string ProductId { get; init; }

    /// <summary>実際にある数量。</summary>
    public decimal Quantity { get; init; }

    /// <summary>受注などで押さえてある数量。</summary>
    public decimal ReservedQuantity { get; init; }

    /// <summary>移動平均で求めた 1 個あたりの原価。</summary>
    public decimal AverageCost { get; init; }

    /// <summary>出荷に回せる数量。</summary>
    public decimal AvailableQuantity => Quantity - ReservedQuantity;

    /// <summary>在庫金額。</summary>
    public decimal Amount => Amounts.Money(Quantity * AverageCost);

    public static StockBalance Empty(string warehouseId, string productId) => new()
    {
        WarehouseId = warehouseId,
        ProductId = productId,
    };

    public static string KeyOf(string warehouseId, string productId) => Records.Key(warehouseId, productId);

    public string Key => KeyOf(WarehouseId, ProductId);
}

/// <summary>在庫が動いた記録 1 件。</summary>
public sealed record StockMovement
{
    public required string Id { get; init; }
    public required DateOnly Date { get; init; }
    public required string WarehouseId { get; init; }
    public required string ProductId { get; init; }
    public required StockMovementKind Kind { get; init; }

    /// <summary>動いた数量（常に正の値。増減の向きは種類で決まる）。</summary>
    public required decimal Quantity { get; init; }

    public decimal UnitCost { get; init; }
    public decimal Amount { get; init; }

    /// <summary>関連する伝票番号。</summary>
    public string? Reference { get; init; }

    /// <summary>この動きの後の在庫数。</summary>
    public decimal BalanceAfter { get; init; }

    /// <summary>日次の要約にまとめた行か。</summary>
    public bool IsSummary { get; init; }
}

/// <summary>棚卸の 1 行。</summary>
public sealed record StockCountLine
{
    public required string ProductId { get; init; }
    public required decimal BookQuantity { get; init; }
    public decimal? ActualQuantity { get; init; }
    public decimal Difference => (ActualQuantity ?? BookQuantity) - BookQuantity;
}

/// <summary>棚卸。</summary>
public sealed record StockCount
{
    public required string Id { get; init; }
    public required string WarehouseId { get; init; }
    public required DateOnly Date { get; init; }
    public required ImmutableArray<StockCountLine> Lines { get; init; }
    public DocumentStatus Status { get; init; } = DocumentStatus.下書き;
    public ImmutableArray<ApprovalEntry> Trail { get; init; } = [];
}

// ---------- 操作 ----------

public sealed record ReceiveStock : ChangeDetail
{
    public required string WarehouseId { get; init; }
    public required string ProductId { get; init; }
    public required decimal Quantity { get; init; }
    public required decimal UnitCost { get; init; }
    public string? Reference { get; init; }
}

public sealed record IssueStock : ChangeDetail
{
    public required string WarehouseId { get; init; }
    public required string ProductId { get; init; }
    public required decimal Quantity { get; init; }
    public string? Reference { get; init; }
}

public sealed record ScrapStock : ChangeDetail
{
    public required string WarehouseId { get; init; }
    public required string ProductId { get; init; }
    public required decimal Quantity { get; init; }
    public required string Reason { get; init; }
}

public sealed record TransferStock : ChangeDetail
{
    public required string FromWarehouseId { get; init; }
    public required string ToWarehouseId { get; init; }
    public required string ProductId { get; init; }
    public required decimal Quantity { get; init; }
}

public sealed record ReserveStock : ChangeDetail
{
    public required string WarehouseId { get; init; }
    public required string ProductId { get; init; }
    public required decimal Quantity { get; init; }
    public string? Reference { get; init; }
}

public sealed record ReleaseStockReservation : ChangeDetail
{
    public required string WarehouseId { get; init; }
    public required string ProductId { get; init; }
    public required decimal Quantity { get; init; }
}

public sealed record StartStockCount : ChangeDetail
{
    public required string WarehouseId { get; init; }
    public required DateOnly Date { get; init; }
}

public sealed record RecordStockCountResult : ChangeDetail
{
    public required string StockCountId { get; init; }
    public required string ProductId { get; init; }
    public required decimal ActualQuantity { get; init; }
}

public sealed record CompleteStockCount : ChangeDetail
{
    public required string StockCountId { get; init; }
}

/// <summary>
/// 指定日より前の在庫の動きを、1 日 1 行の要約にまとめる。
/// まとめる基準日は操作として記録するため、いつ実行しても同じ結果になる。
/// 処理の速さや空き容量といった実行時の状況では判断しない。
/// </summary>
public sealed record SummarizeStockMovements : ChangeDetail
{
    public required DateOnly Before { get; init; }
}

// ---------- 業務ルール ----------

public static class InventoryRules
{
    public static RuleSet<BusinessState> Register(RuleSet<BusinessState> rules) => rules
        .On<ReceiveStock>((state, detail, context) =>
        {
            state.RequireWarehouse(detail.WarehouseId);
            state.RequireProduct(detail.ProductId);
            Guard.Positive(detail.Quantity, "入庫数量");
            Guard.NotNegative(detail.UnitCost, "入庫単価");

            return Increase(state, context, detail.WarehouseId, detail.ProductId,
                detail.Quantity, detail.UnitCost, StockMovementKind.入庫, detail.Reference, 0);
        })
        .On<IssueStock>((state, detail, context) =>
        {
            state.RequireWarehouse(detail.WarehouseId);
            state.RequireProduct(detail.ProductId);
            Guard.Positive(detail.Quantity, "出庫数量");

            return Decrease(state, context, detail.WarehouseId, detail.ProductId,
                detail.Quantity, StockMovementKind.出庫, detail.Reference, 0);
        })
        .On<ScrapStock>((state, detail, context) =>
        {
            state.RequireWarehouse(detail.WarehouseId);
            state.RequireProduct(detail.ProductId);
            Guard.Positive(detail.Quantity, "廃棄数量");
            Guard.Text(detail.Reason, "廃棄理由");

            return Decrease(state, context, detail.WarehouseId, detail.ProductId,
                detail.Quantity, StockMovementKind.廃棄出庫, detail.Reason, 0);
        })
        .On<TransferStock>((state, detail, context) =>
        {
            state.RequireWarehouse(detail.FromWarehouseId);
            state.RequireWarehouse(detail.ToWarehouseId);
            state.RequireProduct(detail.ProductId);
            Guard.Positive(detail.Quantity, "移動数量");

            if (detail.FromWarehouseId == detail.ToWarehouseId)
            {
                throw new BusinessRuleException("移動元と移動先が同じ倉庫です。");
            }

            var unitCost = state.StockOf(detail.FromWarehouseId, detail.ProductId).AverageCost;
            var afterOut = Decrease(state, context, detail.FromWarehouseId, detail.ProductId,
                detail.Quantity, StockMovementKind.倉庫間移動出, detail.ToWarehouseId, 0);

            return Increase(afterOut, context, detail.ToWarehouseId, detail.ProductId,
                detail.Quantity, unitCost, StockMovementKind.倉庫間移動入, detail.FromWarehouseId, 1);
        })
        .On<ReserveStock>((state, detail, _) =>
        {
            state.RequireWarehouse(detail.WarehouseId);
            state.RequireProduct(detail.ProductId);
            Guard.Positive(detail.Quantity, "引当数量");

            var balance = state.StockOf(detail.WarehouseId, detail.ProductId);
            if (balance.AvailableQuantity < detail.Quantity)
            {
                throw new BusinessRuleException(
                    $"引き当てられる在庫が足りません（引当可能 {balance.AvailableQuantity} / 要求 {detail.Quantity}）。");
            }

            return state with
            {
                StockBalances = state.StockBalances.SetItem(
                    balance.Key,
                    balance with { ReservedQuantity = balance.ReservedQuantity + detail.Quantity }),
            };
        })
        .On<ReleaseStockReservation>((state, detail, _) =>
        {
            var balance = state.StockOf(detail.WarehouseId, detail.ProductId);
            var released = Math.Min(balance.ReservedQuantity, detail.Quantity);
            return state with
            {
                StockBalances = state.StockBalances.SetItem(
                    balance.Key,
                    balance with { ReservedQuantity = balance.ReservedQuantity - released }),
            };
        })
        .On<StartStockCount>((state, detail, context) =>
        {
            state.RequireWarehouse(detail.WarehouseId);

            if (state.StockCounts.Values.Any(c =>
                    c.WarehouseId == detail.WarehouseId && c.Status == DocumentStatus.下書き))
            {
                throw new BusinessRuleException($"倉庫 {detail.WarehouseId} には進行中の棚卸があります。");
            }

            var lines = state.StockBalances.Values
                .Where(b => b.WarehouseId == detail.WarehouseId)
                .OrderBy(b => b.ProductId, StringComparer.Ordinal)
                .Select(b => new StockCountLine { ProductId = b.ProductId, BookQuantity = b.Quantity })
                .ToImmutableArray();

            var id = context.NewId("棚卸");
            return state with
            {
                StockCounts = state.StockCounts.SetItem(id, new StockCount
                {
                    Id = id,
                    WarehouseId = detail.WarehouseId,
                    Date = detail.Date,
                    Lines = lines,
                    Status = DocumentStatus.下書き,
                }),
            };
        })
        .On<RecordStockCountResult>((state, detail, _) =>
        {
            if (!state.StockCounts.TryGetValue(detail.StockCountId, out var count))
            {
                throw new BusinessRuleException($"棚卸 {detail.StockCountId} が見つかりません。");
            }

            if (count.Status != DocumentStatus.下書き)
            {
                throw new BusinessRuleException($"棚卸 {count.Id} は確定済みのため入力できません。");
            }

            Guard.NotNegative(detail.ActualQuantity, "実地数量");

            var index = count.Lines.IndexOf(count.Lines.FirstOrDefault(l => l.ProductId == detail.ProductId)!);
            var lines = index >= 0
                ? count.Lines.SetItem(index, count.Lines[index] with { ActualQuantity = detail.ActualQuantity })
                : count.Lines.Add(new StockCountLine
                {
                    ProductId = detail.ProductId,
                    BookQuantity = state.StockOf(count.WarehouseId, detail.ProductId).Quantity,
                    ActualQuantity = detail.ActualQuantity,
                });

            return state with { StockCounts = state.StockCounts.SetItem(count.Id, count with { Lines = lines }) };
        })
        .On<CompleteStockCount>((state, detail, context) =>
        {
            if (!state.StockCounts.TryGetValue(detail.StockCountId, out var count))
            {
                throw new BusinessRuleException($"棚卸 {detail.StockCountId} が見つかりません。");
            }

            if (count.Status != DocumentStatus.下書き)
            {
                throw new BusinessRuleException($"棚卸 {count.Id} は既に確定しています。");
            }

            var next = state;
            var index = 0;
            foreach (var line in count.Lines.Where(l => l.ActualQuantity is not null && l.Difference != 0)
                         .OrderBy(l => l.ProductId, StringComparer.Ordinal))
            {
                var balance = next.StockOf(count.WarehouseId, line.ProductId);
                var actual = line.ActualQuantity!.Value;
                var movement = BuildMovement(context, index++, count.Date, count.WarehouseId, line.ProductId,
                    StockMovementKind.棚卸調整, Math.Abs(line.Difference), balance.AverageCost, count.Id, actual);

                next = next with
                {
                    StockBalances = next.StockBalances.SetItem(balance.Key, balance with { Quantity = actual }),
                    StockMovements = next.StockMovements.SetItem(movement.Id, movement),
                };
            }

            return next with
            {
                StockCounts = next.StockCounts.SetItem(count.Id, count with
                {
                    Status = DocumentStatus.完了,
                    Trail = count.Trail.Add(new ApprovalEntry
                    {
                        ActorId = context.ActorId,
                        Action = "確定",
                        At = context.OccurredAt,
                    }),
                }),
            };
        })
        .On<SummarizeStockMovements>((state, detail, _) =>
        {
            var targets = state.StockMovements.Values
                .Where(m => m.Date < detail.Before && !m.IsSummary)
                .ToList();

            if (targets.Count == 0)
            {
                return state with { Summary = state.Summary with { MovementSummaryBefore = detail.Before } };
            }

            var movements = state.StockMovements;
            foreach (var movement in targets)
            {
                movements = movements.Remove(movement.Id);
            }

            var groups = targets
                .GroupBy(m => Records.Key(
                    m.Date.ToString("yyyy-MM-dd"), m.WarehouseId, m.ProductId, m.Kind.ToString()))
                .OrderBy(g => g.Key, StringComparer.Ordinal);

            foreach (var group in groups)
            {
                var ordered = group.OrderBy(m => m.Id, StringComparer.Ordinal).ToList();
                var first = ordered[0];
                var id = $"要約-{group.Key}";

                movements = movements.SetItem(id, new StockMovement
                {
                    Id = id,
                    Date = first.Date,
                    WarehouseId = first.WarehouseId,
                    ProductId = first.ProductId,
                    Kind = first.Kind,
                    Quantity = ordered.Sum(m => m.Quantity),
                    UnitCost = first.UnitCost,
                    Amount = ordered.Sum(m => m.Amount),
                    Reference = $"{ordered.Count} 件をまとめた要約",
                    BalanceAfter = ordered[^1].BalanceAfter,
                    IsSummary = true,
                });
            }

            return state with
            {
                StockMovements = movements,
                Summary = state.Summary with { MovementSummaryBefore = detail.Before },
            };
        });

    /// <summary>在庫を増やす。移動平均原価を更新する。</summary>
    internal static BusinessState Increase(
        BusinessState state,
        ChangeContext context,
        string warehouseId,
        string productId,
        decimal quantity,
        decimal unitCost,
        StockMovementKind kind,
        string? reference,
        int subIndex)
    {
        var balance = state.StockOf(warehouseId, productId);
        var newQuantity = balance.Quantity + quantity;

        // 移動平均: (今ある金額 ＋ 入ってきた金額) ÷ 合計数量
        var newAverage = newQuantity == 0
            ? 0m
            : Amounts.Unit(((balance.Quantity * balance.AverageCost) + (quantity * unitCost)) / newQuantity);

        var movement = BuildMovement(context, subIndex, context.Date, warehouseId, productId,
            kind, quantity, unitCost, reference, newQuantity);

        return state with
        {
            StockBalances = state.StockBalances.SetItem(balance.Key, balance with
            {
                Quantity = newQuantity,
                AverageCost = newAverage,
            }),
            StockMovements = state.StockMovements.SetItem(movement.Id, movement),
        };
    }

    /// <summary>在庫を減らす。原価は移動平均のまま据え置く。</summary>
    internal static BusinessState Decrease(
        BusinessState state,
        ChangeContext context,
        string warehouseId,
        string productId,
        decimal quantity,
        StockMovementKind kind,
        string? reference,
        int subIndex)
    {
        var balance = state.StockOf(warehouseId, productId);
        if (balance.Quantity < quantity)
        {
            throw new BusinessRuleException(
                $"在庫が足りません（倉庫 {warehouseId} / 商品 {productId}: 在庫 {balance.Quantity} / 要求 {quantity}）。");
        }

        var newQuantity = balance.Quantity - quantity;
        var reserved = Math.Min(balance.ReservedQuantity, newQuantity);
        var movement = BuildMovement(context, subIndex, context.Date, warehouseId, productId,
            kind, quantity, balance.AverageCost, reference, newQuantity);

        return state with
        {
            StockBalances = state.StockBalances.SetItem(balance.Key, balance with
            {
                Quantity = newQuantity,
                ReservedQuantity = reserved,
            }),
            StockMovements = state.StockMovements.SetItem(movement.Id, movement),
        };
    }

    private static StockMovement BuildMovement(
        ChangeContext context,
        int subIndex,
        DateOnly date,
        string warehouseId,
        string productId,
        StockMovementKind kind,
        decimal quantity,
        decimal unitCost,
        string? reference,
        decimal balanceAfter) => new()
    {
        Id = $"{context.NewId("在庫")}-{subIndex:D2}",
        Date = date,
        WarehouseId = warehouseId,
        ProductId = productId,
        Kind = kind,
        Quantity = quantity,
        UnitCost = unitCost,
        Amount = Amounts.Money(quantity * unitCost),
        Reference = reference,
        BalanceAfter = balanceAfter,
    };
}
