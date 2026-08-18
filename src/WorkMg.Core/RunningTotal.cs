namespace WorkMg.Core;

/// <summary>
/// 減ることのない累計値（累計売上、累計労働時間、累計出庫数など）。
/// 取り消しは「履歴から組み立て直す」ことで行う決まりにしているため、
/// この型は前へ進めることしかできない。
/// </summary>
public readonly record struct RunningTotal
{
    private RunningTotal(decimal value) => Value = value;

    public decimal Value { get; init; }

    public static RunningTotal Zero => new(0m);

    public static RunningTotal Of(decimal value)
        => value < 0
            ? throw new BusinessRuleException("累計値に負の値は設定できません。")
            : new RunningTotal(value);

    /// <summary>累計に足す。負の値は受け付けない。</summary>
    public RunningTotal Add(decimal amount)
        => amount < 0
            ? throw new BusinessRuleException(
                $"累計値は減らせません（{amount} を足そうとしました）。" +
                "取り消したい場合は、履歴から組み立て直してください。")
            : new RunningTotal(Value + amount);

    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static implicit operator decimal(RunningTotal total) => total.Value;
}
