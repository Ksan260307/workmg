using WorkMg.Core;
using WorkMg.Domain;
using WorkMg.Domain.Modules;

namespace WorkMg.Tests;

/// <summary>
/// 版が変わった履歴を、黙って読み込まないことの確認。
///
/// 項目構成やルールを変えると、同じ履歴から別の結果が出る。
/// そのまま読み込むと、誤った金額を正しい値として表示してしまう。
/// </summary>
public class CompatibilityTests
{
    private static InMemoryRecordStore StoreWith(CompatibilityKey key) => new(new LogHeader
    {
        Compatibility = key,
        Audit = AuditInfo.Create("1.0.0", DateTimeOffset.UnixEpoch),
    });

    [Fact]
    public void ルールの版が違う履歴は読み込めない()
    {
        var rules = BusinessRules.Create();
        var 旧版 = CompatibilityKey.Exact(
            BusinessRules.FormatVersion, "0.9", BusinessRules.CalculationVersion, Amounts.Handling);

        var error = Assert.Throws<IncompatibleHistoryException>(() =>
            RecordEngine<BusinessState>.Open(rules, StoreWith(旧版)));

        Assert.Contains("版", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0.9", "1.0", "1.0")]
    [InlineData("1.0", "0.9", "1.0")]
    [InlineData("1.0", "1.0", "0.9")]
    public void 項目構成もルールも計算方式も一致しないと読み込めない(string format, string rule, string calculation)
    {
        var rules = BusinessRules.Create();
        var key = CompatibilityKey.Exact(format, rule, calculation, Amounts.Handling);

        Assert.Throws<IncompatibleHistoryException>(() =>
            RecordEngine<BusinessState>.Open(rules, StoreWith(key)));
    }

    [Fact]
    public void 数値の丸め方が違う履歴は読み込めない()
    {
        var rules = BusinessRules.Create();
        var key = CompatibilityKey.Exact(
            BusinessRules.FormatVersion, BusinessRules.RuleVersion, BusinessRules.CalculationVersion,
            "10進固定桁/金額2桁・切り捨て");

        Assert.Throws<IncompatibleHistoryException>(() =>
            RecordEngine<BusinessState>.Open(rules, StoreWith(key)));
    }

    [Fact]
    public void 版が同じなら読み込める()
    {
        var rules = BusinessRules.Create();
        var engine = RecordEngine<BusinessState>.Open(rules, StoreWith(BusinessRules.CurrentKey));

        Assert.Equal(0, engine.LastSequence);
    }

    [Fact]
    public void 同じ結果を保証する構成では実装の識別子を鍵に入れてはいけない()
    {
        var key = CompatibilityKey.Exact("1.0", "1.0", "1.0", Amounts.Handling) with
        {
            ImplementationId = "社内版-A",
        };

        var error = Assert.Throws<InvalidOperationException>(key.Validate);
        Assert.Contains("含めてはいけません", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 同じ結果を保証しない構成では実装の識別子が必要()
    {
        var key = CompatibilityKey.ImplementationBound("1.0", "1.0", "1.0", "浮動小数", "社内版-A") with
        {
            ImplementationId = null,
        };

        var error = Assert.Throws<InvalidOperationException>(key.Validate);
        Assert.Contains("含めなければなりません", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 同じ結果を保証しない構成では別の実装が作った履歴を読み込めない()
    {
        var 自分 = CompatibilityKey.ImplementationBound("1.0", "1.0", "1.0", "浮動小数", "実装A");
        var 相手 = CompatibilityKey.ImplementationBound("1.0", "1.0", "1.0", "浮動小数", "実装B");

        var rules = new RuleSet<BusinessState>(自分, () => BusinessState.Empty);

        Assert.Throws<IncompatibleHistoryException>(() =>
            RecordEngine<BusinessState>.Open(rules, StoreWith(相手)));
    }

    [Fact]
    public void 同じ結果を保証する構成では作った環境が違っても読み込める()
    {
        // 実装の識別子は鍵に含まれず、記録だけに残る。だから別の環境で作った履歴も読める。
        var rules = BusinessRules.Create();
        var store = new InMemoryRecordStore(new LogHeader
        {
            Compatibility = BusinessRules.CurrentKey,
            Audit = new AuditInfo
            {
                ApplicationVersion = "9.9.9",
                HostName = "別のサーバ",
                OperatingSystem = "別のOS",
                ImplementationName = "別の実装",
                CreatedAt = DateTimeOffset.UnixEpoch,
            },
        });

        var engine = RecordEngine<BusinessState>.Open(rules, store);

        Assert.Equal(BusinessRules.CurrentKey, engine.Compatibility);
        Assert.NotEqual(engine.Compatibility.Describe(), store.Header.Audit.HostName);
    }

    [Fact]
    public void 付帯情報は一致検査に使わない()
    {
        var a = AuditInfo.Create("1.0.0", DateTimeOffset.UnixEpoch);
        var b = new AuditInfo
        {
            ApplicationVersion = "2.0.0",
            HostName = "別のサーバ",
            OperatingSystem = "別のOS",
            ImplementationName = "別の実装",
            CreatedAt = DateTimeOffset.UnixEpoch.AddYears(1),
        };

        var rules = BusinessRules.Create();

        var first = RecordEngine<BusinessState>.Open(rules, new InMemoryRecordStore(
            new LogHeader { Compatibility = BusinessRules.CurrentKey, Audit = a }));
        var second = RecordEngine<BusinessState>.Open(rules, new InMemoryRecordStore(
            new LogHeader { Compatibility = BusinessRules.CurrentKey, Audit = b }));

        Assert.Equal(first.Fingerprint(), second.Fingerprint());
    }

    [Fact]
    public void 鍵の説明文には版の情報が入る()
    {
        var text = BusinessRules.CurrentKey.Describe();

        Assert.Contains("様式", text, StringComparison.Ordinal);
        Assert.Contains("ルール", text, StringComparison.Ordinal);
        Assert.Contains("計算", text, StringComparison.Ordinal);
        Assert.DoesNotContain("実装", text, StringComparison.Ordinal);
    }

    [Fact]
    public void 鍵の項目が空だと作れない()
    {
        Assert.Throws<ArgumentException>(() => CompatibilityKey.Exact("", "1.0", "1.0", "桁"));
        Assert.Throws<ArgumentException>(() => CompatibilityKey.ImplementationBound("1.0", "1.0", "1.0", "桁", " "));
    }
}
