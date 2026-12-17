namespace Sadk.Engine.Simulation;

/// <summary>
/// The handle of a resolved game rule (<see cref="RuleSet.Slot{T}"/>): its name, the object a call goes to
/// (<see cref="Top"/>, the uppermost layer of the rule's stack in the set or match it was fetched from) and whether that is
/// the rule's first implementation alone (<see cref="IsBase"/>). A system fetches it once, when it starts, and keeps it in a
/// field; a call through <see cref="Top"/> is one interface call, with no lookup by name and no allocation:
/// <code><![CDATA[
/// RuleSlot<IStrikeRule> strike = null!;
/// public override void Start(World world) => strike = world.Rules.Slot<IStrikeRule>();
/// // per hit: strike.Top.Damage(new DamageQuery(...))
/// ]]></code>
/// </summary>
/// <typeparam name="T">the rule's interface (<see cref="GameRuleAttribute"/>)</typeparam>
[ModApi(Since = "0.3")]
public sealed class RuleSlot<T> where T : class
{
    readonly T top;

    internal RuleSlot(string name, T top, bool isBase)
    {
        Name = name;
        this.top = top;
        IsBase = isBase;
    }

    /// <summary>
    /// The rule's name (<see cref="GameRuleAttribute.Name"/>).
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The uppermost layer: what the rule answers in the set or match the handle was fetched from.
    /// </summary>
    public T Top => top;

    /// <summary>
    /// The rule runs only its first implementation (usually the base game's): no layer wraps or replaces it.
    /// </summary>
    public bool IsBase { get; }
}
