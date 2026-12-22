using Godot;
using Sadk.Engine.Mods;
using GlobalType = Godot.RenderingServer.GlobalShaderParameterType;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The global shader parameters by declaration (docs/remake/renderer.md §7.3): what a rendering server holds follows the
/// declarations of the scopes it is handed (<see cref="ShaderGlobalServer"/>, <see cref="RenderGlobals.Registry"/>), a global
/// with its first declaration and until its last goes, held between two mod sets, one type per name with both owners named
/// where two declarations disagree.
/// </summary>
public sealed class ShaderGlobalServerTests
{
    // the rendering server's calls, in order
    sealed class Recorder : ShaderGlobalServer.ITarget
    {
        public readonly List<string> Calls = new();
        public void Add(string name, GlobalType type, Variant value) => Calls.Add($"add {name} {type}");
        public void Remove(string name) => Calls.Add($"remove {name}");
    }

    static ShaderGlobal Of(GlobalType type) => new(type, default(Variant));

    [Fact]
    public void AGlobalComesWithItsFirstDeclarationAndGoesWithItsLast()
    {
        using var scope = new RegistrySet("set");
        var server = new Recorder();
        var globals = new ShaderGlobalServer(server);
        scope.Register(RenderGlobals.Registry, "base_x", Of(GlobalType.Float), "core.game");
        using var followed = globals.Follow(scope);
        Assert.Equal(new[] { "add base_x Float" }, server.Calls);
        // a mod's own, then a second declaration of the base's name with its type: held by both, declared once
        scope.Register(RenderGlobals.Registry, "mymod_tint", Of(GlobalType.Color), "mymod");
        scope.Register(RenderGlobals.Registry, "base_x", Of(GlobalType.Float), "mymod");
        Assert.Equal(new[] { "add base_x Float", "add mymod_tint Color" }, server.Calls);
        Assert.Equal(new[] { ("base_x", GlobalType.Float, "mymod"), ("mymod_tint", GlobalType.Color, "mymod") }, globals.Declared);
        // the mod goes: its own global with it, the base's stays
        scope.RemoveOwner("mymod");
        Assert.Equal("remove mymod_tint", server.Calls[^1]);
        Assert.Equal(new[] { ("base_x", GlobalType.Float, "core.game") }, globals.Declared);
        Assert.Empty(globals.Problems);
    }

    [Fact]
    public void ADeclarationOfAnotherTypeIsLeftOutAndNamesBothOwners()
    {
        using var scope = new RegistrySet("set");
        var server = new Recorder();
        var globals = new ShaderGlobalServer(server);
        using var followed = globals.Follow(scope);
        scope.Register(RenderGlobals.Registry, "base_x", Of(GlobalType.Bool), "core.game");
        scope.Register(RenderGlobals.Registry, "base_x", Of(GlobalType.Float), "mymod");
        Assert.Equal(new[] { "add base_x Bool" }, server.Calls);
        Assert.Equal(new[] { "base_x: mymod's registration is left out, core.game's stands (a Float, not a Bool)" }, globals.Problems);
        // the first declaration goes: the one left is the first standing, and the global is declared again with its type
        scope.RemoveOwner("core.game");
        Assert.Equal(new[] { "add base_x Bool", "remove base_x", "add base_x Float" }, server.Calls);
        Assert.Empty(globals.Problems);
    }

    [Fact]
    public void TheFirstScopesDeclarationStandsAndTheConflictIsReportedOnce()
    {
        using var process = new RegistrySet("process");
        using var set = new RegistrySet("set");
        var server = new Recorder();
        var reported = new List<string>();
        var globals = new ShaderGlobalServer(server, reported.Add);
        process.Register(RenderGlobals.Registry, "sadk_time", Of(GlobalType.Float), "engine");
        using var engine = globals.Follow(process);
        using var ofSet = globals.Follow(set);
        set.Register(RenderGlobals.Registry, "sadk_time", Of(GlobalType.Vec2), "mymod");
        set.Register(RenderGlobals.Registry, "mymod_x", Of(GlobalType.Int), "mymod");
        Assert.Equal(new[] { "add sadk_time Float", "add mymod_x Int" }, server.Calls);
        var conflict = "sadk_time: mymod's declaration is left out, engine's stands (a Vec2, not a Float)";
        Assert.Equal(new[] { conflict }, globals.Problems);
        Assert.Equal(new[] { conflict }, reported);
    }

    [Fact]
    public void HeldGlobalsStayUntilTheHoldGoesAndTheNextSetDeclaresTheSameAgain()
    {
        var server = new Recorder();
        var globals = new ShaderGlobalServer(server);
        var first = new RegistrySet("set");
        var ofFirst = globals.Follow(first);
        first.Register(RenderGlobals.Registry, "base_x", Of(GlobalType.Float), "core.game");
        first.Register(RenderGlobals.Registry, "old_y", Of(GlobalType.Float), "oldmod");
        // between two sets: the old one unloads under the hold
        var hold = globals.Hold();
        first.RemoveOwner("oldmod");
        first.Dispose();
        ofFirst.Dispose();
        Assert.Equal(new[] { "add base_x Float", "add old_y Float" }, server.Calls);
        // the next set declares the base's again, the hold goes: only what nobody declares now is taken away
        using var next = new RegistrySet("set");
        using var ofNext = globals.Follow(next);
        next.Register(RenderGlobals.Registry, "base_x", Of(GlobalType.Float), "core.game");
        hold.Dispose();
        Assert.Equal(new[] { "add base_x Float", "add old_y Float", "remove old_y" }, server.Calls);
        // a scope no longer followed takes its globals with it
        ofNext.Dispose();
        Assert.Equal("remove base_x", server.Calls[^1]);
        Assert.Empty(globals.Declared);
    }
}
