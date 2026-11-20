using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace Sadk.Engine.Simulation;

/// <summary>
/// The state of a game rule's layer that a match setting switches (<see cref="RuleAttribute.Setting"/> naming a bool
/// <see cref="Mods.SettingScope.Match"/> setting): the world's rule set keeps it at the setting's value.
/// </summary>
public sealed class MatchSwitch
{
    internal MatchSwitch(bool on) => On = on;

    /// <summary>
    /// The layer runs; off, its calls go to the implementation below it.
    /// </summary>
    public bool On { get; internal set; }
}

/// <summary>
/// Makes the object that stands for a switched layer of a rule (<see cref="MatchSwitch"/>): it implements the rule's interface
/// and passes each call to the layer while the switch is on, to the implementation below it while it is off, so the calls of
/// a switched-off layer run exactly the code below it. One class per rule interface, emitted at the first use (a collectible
/// assembly, so a mod's interface unloads with the mod).
/// </summary>
static class RuleSwitches
{
    static readonly ConditionalWeakTable<Type, Type> classes = new();
    static readonly MethodInfo IsOn = typeof(MatchSwitch).GetProperty(nameof(MatchSwitch.On))!.GetMethod!;

    /// <summary>
    /// Why the interface cannot be switched (not public, a generic or static member), or null.
    /// </summary>
    public static string? Unsupported(Type contract)
    {
        if (!contract.IsVisible) return $"its interface {contract.FullName} is not public";
        if (contract.IsGenericType) return $"its interface {contract.FullName} is generic";
        foreach (var m in Methods(contract))
            if (m.IsGenericMethodDefinition || m.IsStatic)
                return $"its interface's member {m.Name} is {(m.IsStatic ? "static" : "generic")}";
        return null;
    }

    /// <summary>
    /// The object that calls <paramref name="on"/> while <paramref name="state"/> is on, else <paramref name="off"/>.
    /// </summary>
    public static object Create(Type contract, object on, object off, MatchSwitch state)
    {
        Type type;
        lock (classes)
            if (!classes.TryGetValue(contract, out type!))
                classes.Add(contract, type = Emit(contract));
        return Activator.CreateInstance(type, on, off, state)!;
    }

    static IEnumerable<MethodInfo> Methods(Type contract) =>
        new[] { contract }.Concat(contract.GetInterfaces()).SelectMany(i => i.GetMethods()).Where(m => m.IsAbstract);

    static Type Emit(Type contract)
    {
        var name = "Sadk.RuleSwitch." + contract.FullName;
        var module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(name), AssemblyBuilderAccess.RunAndCollect).DefineDynamicModule(name);
        var type = module.DefineType(name + ".Switch", TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class,
            typeof(object), new[] { contract });
        var on = type.DefineField("on", contract, FieldAttributes.Private | FieldAttributes.InitOnly);
        var off = type.DefineField("off", contract, FieldAttributes.Private | FieldAttributes.InitOnly);
        var state = type.DefineField("state", typeof(MatchSwitch), FieldAttributes.Private | FieldAttributes.InitOnly);

        var ctor = type.DefineConstructor(MethodAttributes.Public, CallingConventions.HasThis, new[] { contract, contract, typeof(MatchSwitch) });
        var il = ctor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes)!);
        foreach (var (field, arg) in new[] { (on, 1), (off, 2), (state, 3) })
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg, (short)arg);
            il.Emit(OpCodes.Stfld, field);
        }
        il.Emit(OpCodes.Ret);

        foreach (var m in Methods(contract))
        {
            var ps = m.GetParameters();
            var method = type.DefineMethod($"{m.DeclaringType!.FullName}.{m.Name}",
                MethodAttributes.Private | MethodAttributes.HideBySig | MethodAttributes.NewSlot | MethodAttributes.Virtual | MethodAttributes.Final,
                CallingConventions.HasThis,
                m.ReturnType, m.ReturnParameter.GetRequiredCustomModifiers(), m.ReturnParameter.GetOptionalCustomModifiers(),
                ps.Select(p => p.ParameterType).ToArray(),
                ps.Select(p => p.GetRequiredCustomModifiers()).ToArray(),
                ps.Select(p => p.GetOptionalCustomModifiers()).ToArray());
            for (int i = 0; i < ps.Length; i++) method.DefineParameter(i + 1, ps[i].Attributes, ps[i].Name);
            il = method.GetILGenerator();
            var whenOff = il.DefineLabel();
            var call = il.DefineLabel();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, state);
            il.Emit(OpCodes.Call, IsOn);
            il.Emit(OpCodes.Brfalse_S, whenOff);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, on);
            il.Emit(OpCodes.Br_S, call);
            il.MarkLabel(whenOff);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, off);
            il.MarkLabel(call);
            for (int i = 1; i <= ps.Length; i++) il.Emit(OpCodes.Ldarg, (short)i);
            il.Emit(OpCodes.Callvirt, m);
            il.Emit(OpCodes.Ret);
            type.DefineMethodOverride(method, m);
        }
        return type.CreateType();
    }
}
