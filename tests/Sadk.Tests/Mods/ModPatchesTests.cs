using System.Reflection;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Xunit;

namespace Sadk.Tests.Mods;

/// <summary>
/// The patch survey's parts (mod-surface.md §3.2 P7): where a patched member stands on the supported surface
/// (<see cref="ModApiSurface"/>) and the name a patch list gives it (<see cref="ModPatches.TargetName"/>). The survey of a
/// loaded set is in <c>ModSetTests</c>.
/// </summary>
public class ModPatchesTests
{
    [ModApi]
    public class MarkedType
    {
        public void Method() { }
        public int Property { get; set; }
        internal void Hidden() { }
        public virtual void Virtual() { }
    }

    public class PlainType
    {
        [ModApi] public void MarkedMethod() { }
        public void Method() { }
        [ModApi] public int MarkedProperty { get; set; }
        protected void Protected() { }
    }

    public class Override : MarkedType
    {
        public override void Virtual() { }
    }

    [ModApi]
    public interface IMarkedContract
    {
        void Call();
    }

    public class Implementation : IMarkedContract
    {
        public void Call() { }
        public void Other() { }
    }

    class Private
    {
        [ModApi] public void Method() { }
    }

    static MethodInfo M(Type t, string name) =>
        t.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)!;

    [Fact]
    public void ClassifiesWhereAMemberStandsOnTheSurface()
    {
        Assert.Equal(ApiSurfaceKind.Marked, ModApiSurface.Classify(M(typeof(MarkedType), nameof(MarkedType.Method))));
        Assert.Equal(ApiSurfaceKind.Marked, ModApiSurface.Classify(M(typeof(MarkedType), "get_Property")));
        Assert.Equal(ApiSurfaceKind.NonPublic, ModApiSurface.Classify(M(typeof(MarkedType), nameof(MarkedType.Hidden))));
        Assert.Equal(ApiSurfaceKind.Marked, ModApiSurface.Classify(M(typeof(PlainType), nameof(PlainType.MarkedMethod))));
        Assert.Equal(ApiSurfaceKind.Marked, ModApiSurface.Classify(M(typeof(PlainType), "set_MarkedProperty")));
        Assert.Equal(ApiSurfaceKind.Unmarked, ModApiSurface.Classify(M(typeof(PlainType), nameof(PlainType.Method))));
        Assert.Equal(ApiSurfaceKind.Unmarked, ModApiSurface.Classify(M(typeof(PlainType), "Protected")));
        Assert.Equal(ApiSurfaceKind.Marked, ModApiSurface.Classify(M(typeof(Override), nameof(Override.Virtual))));
        Assert.Equal(ApiSurfaceKind.Marked, ModApiSurface.Classify(M(typeof(Implementation), nameof(Implementation.Call))));
        Assert.Equal(ApiSurfaceKind.Unmarked, ModApiSurface.Classify(M(typeof(Implementation), nameof(Implementation.Other))));
        Assert.Equal(ApiSurfaceKind.NonPublic, ModApiSurface.Classify(M(typeof(Private), nameof(Private.Method))));
    }

    public class Generic<T>
    {
        public class Nested
        {
            public void Take(ref int value, string[] names, List<T> items, int[,] grid) { }
        }

        public static TOut Map<TOut>(T value) => default!;
    }

    [Fact]
    public void NamesATargetByTypeMethodAndParameters()
    {
        Assert.Equal("Sadk.Tests.Mods.ModPatchesTests.Generic<T>.Nested.Take(int&, string[], System.Collections.Generic.List<T>, int[,])",
            ModPatches.TargetName(M(typeof(Generic<>.Nested), "Take")));
        Assert.Equal("Sadk.Tests.Mods.ModPatchesTests.Generic<int>.Map<TOut>(int)",
            ModPatches.TargetName(M(typeof(Generic<int>), "Map")));
        Assert.Equal("Sadk.Tests.Mods.ModPatchesTests.PlainType.Method()", ModPatches.TargetName(M(typeof(PlainType), nameof(PlainType.Method))));
        // a type nested in a constructed generic type carries the declaring type's arguments
        Assert.Equal("Sadk.Tests.Mods.ModPatchesTests.Generic<int>.Nested.Take(int&, string[], System.Collections.Generic.List<int>, int[,])",
            ModPatches.TargetName(M(typeof(Generic<int>.Nested), "Take")));
        Assert.NotEqual(ModPatches.TargetName(M(typeof(Generic<int>.Nested), "Take")), ModPatches.TargetName(M(typeof(Generic<string>.Nested), "Take")));
    }

    [Fact]
    public void APatchIsOneLine()
    {
        var patch = new ModPatch("Sadk.Simulation.Military.SoldierUpgrade.Finish()", "promo", PatchKind.Prefix, ApiSurfaceKind.NonPublic, true);
        Assert.Equal("promo: prefix Sadk.Simulation.Military.SoldierUpgrade.Finish() [non-public, simulation]", patch.ToString());
    }
}
