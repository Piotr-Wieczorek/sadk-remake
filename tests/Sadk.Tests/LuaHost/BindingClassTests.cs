using Sadk.Engine.Content.Properties;
using Sadk.Engine.Lua;

namespace Sadk.Tests.LuaHost;

/// <summary>
/// A binding's class limits the states it may be installed into (lua.md §10, <see cref="BindingClasses.AllowedIn"/>): a
/// library with a binding the state may not have is refused, naming the binding; every shipped library passes in the
/// state it is registered for.
/// </summary>
public sealed class BindingClassTests
{
    [LuaLibrary("presentation")]
    sealed class UiOnly : LuaLibrary
    {
        [LuaFunction("show", Class = BindingClass.Ui)] public LuaResult Show(LuaArgs a) => LuaResult.None;
    }

    [LuaLibrary("world")]
    sealed class Changes : LuaLibrary
    {
        [LuaFunction("read")] public LuaResult Read(LuaArgs a) => LuaResult.Of(1);
        [LuaFunction("roll", Class = BindingClass.Rng)] public LuaResult Roll(LuaArgs a) => LuaResult.Of(4);
    }

    [LuaLibrary("defs")]
    sealed class Defines : LuaLibrary
    {
        [LuaFunction("create", Class = BindingClass.Data)] public LuaResult Create(LuaArgs a) => LuaResult.Of(1);
    }

    static void Refused(LuaLibrary library, LuaContext context, string binding)
    {
        using var s = new LuaTestState(context: context);
        var e = Assert.Throws<InvalidOperationException>(() => s.State.Install(library));
        Assert.Contains(binding, e.Message);
        Assert.Contains(context.ToString(), e.Message);
        Assert.True(s.State.GetGlobal(library.TableName) is null, "nothing of a refused library is installed");
    }

    static void Installs(LuaLibrary library, LuaContext context)
    {
        using var s = new LuaTestState(context: context);
        s.State.Install(library);
    }

    [Fact]
    public void EachClassGoesOnlyWhereItMayRun()
    {
        Refused(new UiOnly(), LuaContext.DataStage, "presentation.show");
        foreach (var c in new[] { LuaContext.Match, LuaContext.Recording, LuaContext.Ui }) Installs(new UiOnly(), c);

        Refused(new Changes(), LuaContext.DataStage, "world.roll");
        Refused(new Changes(), LuaContext.Recording, "world.roll");
        Refused(new Changes(), LuaContext.Ui, "world.roll");
        Installs(new Changes(), LuaContext.Match);

        Refused(new Defines(), LuaContext.Match, "defs.create");
        Refused(new Defines(), LuaContext.Ui, "defs.create");
        Installs(new Defines(), LuaContext.DataStage);
    }

    [Fact]
    public void ARefusedLibraryIsLoggedByTheStateAndLeftOut()
    {
        var libraries = new LuaLibraries();
        libraries.Add(LuaContext.Recording, new LuaLibraryEntry("world", "somemod", st => st.Install(new Changes())));
        using var s = new LuaTestState(context: LuaContext.Recording, libraries: libraries);
        Assert.Contains(s.Log, l => l.Contains("world.roll") && l.Contains("somemod"));
        Assert.True(s.State.GetGlobal("world") is null);
    }

    [Fact]
    public void TheShippedLibrariesPassWhereTheyAreRegistered()
    {
        foreach (var library in Core.Game.CoreGameMod.MatchLibraries(null)) Installs(library, LuaContext.Match);
        Installs(new Core.Game.MapScript.DefaultLibrary(), LuaContext.Match);
        Installs(new PropertiesLibrary(), LuaContext.DataStage);
        // the data stage's library never reaches a match state: a match's `properties` is the vocabulary replay
        Refused(new PropertiesLibrary(), LuaContext.Match, "properties.");
    }
}
