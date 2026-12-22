namespace Sadk.Engine.Registry;

/// <summary>
/// A definition that a match set-up offers as the value of a slot setting naming its kind
/// (<c>SlotSettingAttribute.Entries</c>, <see cref="SetupChoices"/>): how the set-up titles it and whether it is offered at all. A
/// definition without it is offered under its key. The base game's AI profiles are such definitions
/// (<see cref="Content.AiProfileDef"/>).
/// </summary>
[ModApi(Since = "0.4")]
public interface ISetupChoice
{
    /// <summary>
    /// The text key (or text) the set-up shows for it.
    /// </summary>
    string ChoiceTitle { get; }

    /// <summary>
    /// Whether the set-ups offer it; one they do not offer is still a value a mod's code may name.
    /// </summary>
    bool Offered { get; }
}

/// <summary>
/// The values of a slot setting whose values are a registry kind's entries (<c>SlotSettingAttribute.Entries</c>,
/// <see cref="Settings.SettingDescriptor.Entries"/>), as the data defines them: the set-ups list them (the slot column), the host
/// checks a player's sent value by them and a world's build gives a slot whose key names no entry the default.
/// <code><![CDATA[
/// foreach (var (key, title) in SetupChoices.Of(registry, BaseKinds.AiProfile)) Console.WriteLine($"{key}: {title}");
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class SetupChoices
{
    /// <summary>
    /// The entries of <paramref name="kind"/> a set-up offers, in definition order, each as its key and title
    /// (<see cref="ISetupChoice.ChoiceTitle"/>, else the key); a definition that is <see cref="ISetupChoice"/> and not
    /// <see cref="ISetupChoice.Offered"/> is left out. None for a kind the registry does not have.
    /// </summary>
    public static IReadOnlyList<(string Key, string Title)> Of(Registry registry, string kind)
    {
        if (!registry.TryGetKind(kind, out _)) return Array.Empty<(string, string)>();
        var list = new List<(string, string)>();
        foreach (var e in registry.Entries(kind))
        {
            if (e.Definition is ISetupChoice { Offered: false }) continue;
            list.Add((e.Key, e.Definition is ISetupChoice { ChoiceTitle.Length: > 0 } c ? c.ChoiceTitle : e.Key));
        }
        return list;
    }

    /// <summary>
    /// Whether <paramref name="value"/> is a value of a setting naming <paramref name="kind"/>: its <paramref name="default"/>
    /// (none of them), or the key of an entry of the kind, offered or not.
    /// </summary>
    public static bool Accepts(Registry registry, string kind, string @default, string value) =>
        value == @default || registry.TryGet(kind, value, out _);
}
