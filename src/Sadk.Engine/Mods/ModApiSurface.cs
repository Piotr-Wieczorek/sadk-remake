using System.Reflection;

namespace Sadk.Engine.Mods;

/// <summary>
/// Where a member stands on the supported surface for mods (<see cref="ModApiAttribute"/>, mod-surface.md §3.2 P7).
/// </summary>
public enum ApiSurfaceKind
{
    /// <summary>
    /// Marked (<see cref="ModApiSurface.IsMarked"/>): a mod may rely on it across versions.
    /// </summary>
    Marked,

    /// <summary>
    /// Public but not marked: a mod can reach it, and it may change in any version without notice.
    /// </summary>
    Unmarked,

    /// <summary>
    /// Not visible to a mod without reflection: the member, or a type it is declared in, is neither public nor visible to a
    /// subclass.
    /// </summary>
    NonPublic,
}

/// <summary>
/// The supported surface read by reflection: the rule the audit applies to source (<c>Sadk.Audit</c>'s <c>IsMarked</c>), for
/// the members a mod patches (<see cref="ModPatches"/>) and the references a mod's assembly makes (mod-surface.md §3.1 P6).
/// </summary>
public static class ModApiSurface
{
    /// <summary>
    /// <see cref="ApiSurfaceKind.NonPublic"/> when the member or one of its declaring types is not visible to a mod (a
    /// protected member of a public type counts as visible: a mod reaches it by subclassing), else
    /// <see cref="ApiSurfaceKind.Marked"/> or <see cref="ApiSurfaceKind.Unmarked"/> by <see cref="IsMarked"/>.
    /// </summary>
    public static ApiSurfaceKind Classify(MemberInfo member) =>
        !IsVisible(member) ? ApiSurfaceKind.NonPublic
        : IsMarked(member) ? ApiSurfaceKind.Marked
        : ApiSurfaceKind.Unmarked;

    /// <summary>
    /// Whether <paramref name="member"/> is part of the supported surface: marked itself, through its property or event (an
    /// accessor), through a declaring type (a type's mark covers its members), by overriding a marked member, or by
    /// implementing a marked interface member.
    /// </summary>
    public static bool IsMarked(MemberInfo member)
    {
        if (HasMarkOnItselfOrDeclaringTypes(member)) return true;
        if (member is MethodInfo method)
        {
            if (AssociatedMember(method) is { } associated && HasMarkOnItselfOrDeclaringTypes(associated)) return true;
            if (method.IsVirtual && Overridden(method) is { } over && IsMarked(over)) return true;
            if (method.DeclaringType is { IsInterface: false } type)
            {
                foreach (var i in SafeInterfaces(type))
                {
                    InterfaceMapping map;
                    try { map = type.GetInterfaceMap(i); }
                    catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException) { continue; }
                    for (int k = 0; k < map.TargetMethods.Length; k++)
                        if (SameMethod(map.TargetMethods[k], method) && IsMarked(map.InterfaceMethods[k])) return true;
                }
            }
        }
        return false;
    }

    // the same method whatever type reflected it (a MethodInfo's == also compares the reflected type)
    static bool SameMethod(MethodInfo a, MethodInfo b) => a.Module == b.Module && a.MetadataToken == b.MetadataToken
        && a.DeclaringType == b.DeclaringType;

    static bool HasMarkOnItselfOrDeclaringTypes(MemberInfo member)
    {
        for (MemberInfo? m = member; m is not null; m = m.DeclaringType)
            if (m.IsDefined(typeof(ModApiAttribute), false)) return true;
        return false;
    }

    // the property or event an accessor belongs to
    static MemberInfo? AssociatedMember(MethodInfo accessor)
    {
        if (!accessor.IsSpecialName || accessor.DeclaringType is not { } type) return null;
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var p in type.GetProperties(all))
            if (p.GetMethod == accessor || p.SetMethod == accessor) return p;
        foreach (var e in type.GetEvents(all))
            if (e.AddMethod == accessor || e.RemoveMethod == accessor || e.RaiseMethod == accessor) return e;
        return null;
    }

    // the member an override overrides directly: the nearest base type's virtual method of the same name and parameters
    static MethodInfo? Overridden(MethodInfo method)
    {
        if (method.GetBaseDefinition() == method) return null;
        var parameters = method.GetParameters().Select(p => p.ParameterType).ToArray();
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        for (var t = method.DeclaringType?.BaseType; t is not null; t = t.BaseType)
        {
            var found = t.GetMethods(all).FirstOrDefault(m => m.IsVirtual && m.Name == method.Name
                && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(parameters));
            if (found is not null) return found;
        }
        return null;
    }

    static Type[] SafeInterfaces(Type type)
    {
        try { return type.GetInterfaces(); }
        catch (Exception e) when (e is TypeLoadException or ReflectionTypeLoadException) { return Type.EmptyTypes; }
    }

    static bool IsVisible(MemberInfo member)
    {
        bool own = member switch
        {
            MethodBase m => m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly,
            FieldInfo f => f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly,
            PropertyInfo p => p.GetAccessors(true).Any(a => a.IsPublic || a.IsFamily || a.IsFamilyOrAssembly),
            EventInfo e => e.AddMethod is { } add && (add.IsPublic || add.IsFamily || add.IsFamilyOrAssembly),
            Type t => t.IsPublic || t.IsNestedPublic || t.IsNestedFamily || t.IsNestedFamORAssem,
            _ => true,
        };
        if (!own) return false;
        for (var t = member.DeclaringType; t is not null; t = t.DeclaringType)
            if (!(t.IsPublic || t.IsNestedPublic || t.IsNestedFamily || t.IsNestedFamORAssem)) return false;
        return true;
    }
}
