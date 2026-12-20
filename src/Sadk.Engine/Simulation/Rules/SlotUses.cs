using System.Collections;
using System.Reflection;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// One use of a piece by a definition: the member's <see cref="SlotOfAttribute"/> and the use (a bare name of a
/// <c>string</c> member is a use without parameters).
/// </summary>
[ModApi(Since = "0.4")]
public readonly record struct SlotUseSite(SlotOfAttribute Slot, SlotUse Use);

/// <summary>
/// The definitions' uses of pieces (docs/remake/mods.md §14.1): the members marked <see cref="SlotOfAttribute"/> of a
/// definition, of its sections and of its attached sections, and the load's one check of them all.
/// </summary>
[ModApi(Since = "0.4")]
public static class SlotUses
{
    /// <summary>
    /// The uses of <paramref name="definition"/> that name a piece, in the order its type declares the members (a base type's
    /// first, a section's where the section is declared, the attached sections last); a use without a name is left out.
    /// </summary>
    public static IEnumerable<SlotUseSite> Of(Def definition) => Sites(definition, new Dictionary<Type, Member[]>());

    // the plans of the types met are kept for one walk of a registry and no longer: a type may be a mod's, which a cache
    // of the process would keep from unloading
    static IEnumerable<SlotUseSite> Sites(Def definition, Dictionary<Type, Member[]> plans)
    {
        foreach (var site in Walk(definition, null, plans)) yield return site;
        foreach (var attached in definition.Attached)
            foreach (var site in Walk(attached, null, plans)) yield return site;
    }

    /// <summary>
    /// The load's check of every definition of every kind of <paramref name="registry"/> against the pieces of a mod set
    /// (<paramref name="named"/>): for each use (<see cref="Of"/>) a name listed twice where the member wants it once
    /// (<see cref="SlotOfAttribute.Unique"/>), a name no mod registers in the member's registry, and the problems the
    /// registered piece finds in the use (<see cref="INamedSlotUseCheck"/>, else <see cref="ISlotUseCheck"/>; a
    /// <c>FormatException</c> or <c>ArgumentException</c> of the piece is a problem too). Each is an error of the definition's
    /// owner naming the definition, in the member's words (<see cref="SlotOfAttribute.What"/>,
    /// <see cref="SlotOfAttribute.Unknown"/>, <see cref="SlotOfAttribute.Problem"/>). Kinds in the registry's order, a kind's
    /// entries in theirs, a definition's uses in <see cref="Of"/>'s. With <paramref name="only"/> the uses of that one
    /// registry are checked (a system's check of its own pieces for a world built outside a mod set).
    /// </summary>
    public static void Check(Registry.Registry registry, NamedImplementations named, Diagnostics diagnostics, string? only = null)
    {
        HashSet<(SlotOfAttribute, string)>? seen = null;
        var plans = new Dictionary<Type, Member[]>();
        foreach (var kind in registry.Kinds)
            foreach (var e in kind.Entries)
            {
                if (e.Definition is not { } d) continue;
                seen?.Clear();
                foreach (var (slot, use) in Sites(d, plans))
                {
                    if (only is not null && slot.Registry != only) continue;
                    string what = slot.What ?? slot.Registry;
                    if (slot.Unique && !(seen ??= new()).Add((slot, use.Use)))
                    {
                        diagnostics.Error(e.Owner, $"the {what} {use.Use} is listed twice", e.ToString());
                        continue;
                    }
                    if (!named.TryGet<object>(slot.Registry, use.Use, out var top))
                    {
                        diagnostics.Error(e.Owner, (slot.Unknown ?? "unknown {what} '{name}'").Replace("{name}", use.Use).Replace("{what}", what)
                            .Replace("{at}", use.Source is { } at ? $" ({at})" : ""), e.ToString());
                        continue;
                    }
                    if (top is not ISlotUseCheck check) continue;
                    IEnumerable<string> problems;
                    try
                    {
                        problems = (check is INamedSlotUseCheck withNames ? withNames.CheckParameters(use, registry, named)
                            : check.CheckParameters(use, registry)).ToList();
                    }
                    catch (Exception x) when (x is FormatException or ArgumentException) { problems = new[] { x.Message }; }
                    foreach (var p in problems)
                        diagnostics.Error(e.Owner, (slot.Problem ?? "{what} {use}: {problem}").Replace("{what}", what).Replace("{name}", use.Use)
                            .Replace("{use}", use.ToString()).Replace("{problem}", p), e.ToString());
                }
            }
    }

    /// <summary>
    /// A member of a type that holds uses or leads to some: its getter, the member's slot (null for a section or a list of
    /// sections, which are walked).
    /// </summary>
    sealed record Member(PropertyInfo Property, SlotOfAttribute? Slot);

    static IEnumerable<SlotUseSite> Walk(object holder, HashSet<object>? path, Dictionary<Type, Member[]> plans)
    {
        if (!plans.TryGetValue(holder.GetType(), out var members)) plans[holder.GetType()] = members = Plan(holder.GetType());
        foreach (var m in members)
        {
            var value = m.Property.GetValue(holder);
            if (value is null) continue;
            if (m.Slot is { } slot)
            {
                switch (value)
                {
                    case string { Length: > 0 } name:
                        yield return new SlotUseSite(slot, new SlotUse(name));
                        break;
                    case SlotUse { Use.Length: > 0 } use:
                        yield return new SlotUseSite(slot, use);
                        break;
                    case IEnumerable<SlotUse> uses:
                        foreach (var use in uses)
                            if (use.Use.Length > 0) yield return new SlotUseSite(slot, use);
                        break;
                }
                continue;
            }
            // a section, or a list of sections: its members are the definition's (a section that leads back to one above it
            // is walked once)
            path ??= new HashSet<object>(ReferenceEqualityComparer.Instance);
            if (value is DefSection section)
            {
                if (!path.Add(section)) continue;
                foreach (var site in Walk(section, path, plans)) yield return site;
                path.Remove(section);
            }
            else if (value is IEnumerable sections)
                foreach (var item in sections)
                {
                    if (item is not DefSection s || !path.Add(s)) continue;
                    foreach (var site in Walk(s, path, plans)) yield return site;
                    path.Remove(s);
                }
        }
    }

    /// <summary>
    /// The members of <paramref name="type"/> to walk, a base type's first, each type's in declaration order: those marked
    /// <see cref="SlotOfAttribute"/>, and the sections and lists of sections (a definition's attached sections are walked
    /// by <see cref="Of"/>).
    /// </summary>
    static Member[] Plan(Type type)
    {
        var chain = new List<Type>();
        for (var t = type; t is not null && t != typeof(object); t = t.BaseType) chain.Add(t);
        chain.Reverse();
        var members = new List<Member>();
        foreach (var t in chain)
            foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).OrderBy(p => p.MetadataToken))
            {
                if (p.GetMethod is null || p.GetIndexParameters().Length > 0 || p.IsDefined(typeof(RegistryIgnoreAttribute), true)) continue;
                if (p.GetCustomAttribute<SlotOfAttribute>(true) is { } slot) members.Add(new Member(p, slot));
                else if (typeof(AttachedSection).IsAssignableFrom(p.PropertyType) || IsListOf(p.PropertyType, typeof(AttachedSection))) continue;
                else if (typeof(DefSection).IsAssignableFrom(p.PropertyType) || IsListOf(p.PropertyType, typeof(DefSection))) members.Add(new Member(p, null));
            }
        return members.ToArray();
    }

    static bool IsListOf(Type type, Type element) =>
        type != typeof(string) && type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>)
            && element.IsAssignableFrom(i.GetGenericArguments()[0]));
}
