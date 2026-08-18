using System.Collections.Immutable;
using WorkMg.Application;
using WorkMg.Core;
using WorkMg.Domain;
using WorkMg.Domain.Modules;

namespace WorkMg.Tests;

/// <summary>試験用の環境。日時は固定の起点から 1 分ずつ進めるので、何度動かしても同じ結果になる。</summary>
public sealed class TestWorld
{
    public TestWorld(int snapshotInterval = 25)
    {
        Service = BusinessService.CreateInMemory(SampleData.BaseTime, snapshotInterval);
        Now = SampleData.BaseTime;
    }

    public BusinessService Service { get; }

    public BusinessState State => Service.State;

    public DateTimeOffset Now { get; private set; }

    public DateOnly Today => SampleData.BaseDate;

    public DateTimeOffset Advance()
    {
        Now = Now.AddMinutes(1);
        return Now;
    }

    public ChangeRecord Do(ChangeDetail detail, string actor = "admin")
        => Service.Submit(detail, Advance(), actor);

    /// <summary>登録して、採番された伝票番号を受け取る。</summary>
    public string DoAndGetId(ChangeDetail detail, string prefix, string actor = "admin")
        => $"{prefix}-{Do(detail, actor).Sequence:D8}";

    /// <summary>業務ルールに弾かれることを確かめる。</summary>
    public BusinessRuleException Rejects(ChangeDetail detail, string actor = "admin")
        => Assert.Throws<BusinessRuleException>(() => Do(detail, actor));

    /// <summary>最小限の台帳を登録する。</summary>
    public TestWorld WithMasters()
    {
        SampleData.SeedMasters(Service);
        Now = Now.AddMinutes(20);
        return this;
    }

    /// <summary>倉庫 W1 に商品 P1 を仕入れて在庫を作る。</summary>
    public TestWorld WithStock(string product = "P1", decimal quantity = 100, decimal unitCost = 600, string warehouse = "W1")
    {
        Do(new ReceiveStock
        {
            WarehouseId = warehouse,
            ProductId = product,
            Quantity = quantity,
            UnitCost = unitCost,
            Reference = "初期在庫",
        });
        return this;
    }

    public static ImmutableArray<LineInput> Lines(params (string ProductId, decimal Quantity)[] lines)
        => lines.Select(l => new LineInput { ProductId = l.ProductId, Quantity = l.Quantity }).ToImmutableArray();

    public static ImmutableArray<LineInput> Lines(string productId, decimal quantity, decimal unitPrice)
        => [new LineInput { ProductId = productId, Quantity = quantity, UnitPrice = unitPrice }];

    public string Fingerprint() => StateFingerprint.Of(State);

    public static Viewer Admin => Viewer.Administrator();
}
