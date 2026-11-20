using Core.Game.MapScript;
using Core.Game.Rendering;
using Core.Game.Rendering.Hud;
using Core.Game.Rendering.Minimap;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The presentation of a map script's requests without a screen: the tutorial panel's page rules (<c>nMenu::Tutorial</c>,
/// <c>AddPage</c> S 005fac20, <c>UpdateNavButtons</c> S 005f9c80) and the presenter's minimap symbols and skipped cinematics.
/// </summary>
public sealed class ScriptUiTests
{
    [Fact]
    public void TheFirstTutorialPageIsShownAndALaterOneUnlessAnotherJustCame()
    {
        var t = new TutorialPages();
        Assert.Equal(-1, t.Current);
        Assert.False(t.ShowsPrevious);
        Assert.False(t.ShowsNext);
        Assert.True(t.AddPage("a", "a_desc"));
        Assert.Equal(0, t.Current);
        // within the second after a page the current page stays
        Assert.False(t.AddPage("b", "b_desc"));
        Assert.Equal(0, t.Current);
        Assert.True(t.ShowsNext);
        Assert.False(t.ShowsPrevious);
        t.Update(1.01f);
        Assert.True(t.AddPage("c", "c_desc"));
        Assert.Equal(2, t.Current);
        Assert.True(t.ShowsPrevious);
        Assert.False(t.ShowsNext);
        t.Previous();
        t.Previous();
        t.Previous();
        Assert.Equal(0, t.Current);
        t.ToNewest();
        Assert.Equal(2, t.Current);
        t.Next();
        Assert.Equal(2, t.Current);
        Assert.Equal(("b", "b_desc"), t.Pages[1]);
    }

    static ScriptUi Ui(string function, params object?[] args) => new(-1, function, args);

    [Fact]
    public void ScriptSymbolsGoToTheMinimapsList()
    {
        var symbols = MinimapSymbols.Read(null);
        var p = new ScriptUiPresenter(new Core.Game.Rendering.Messages.MessageStore(), _ => true, 0) { MinimapSymbols = () => symbols };
        p.Apply(new SimEvent[] { Ui("menu.addMinimapSymbol", 2.0, 10.0, 20.0), Ui("menu.addMinimapSymbol", 2.0, -1.0, 5.0) });
        Assert.Equal(new[] { (2, 10f, 20f) }, symbols.Symbols.Select(s => (s.Type, s.X, s.Y)));
        p.Apply(new SimEvent[] { Ui("menu.removeMinimapSymbol", 2.0, 10.0, 20.0) });
        Assert.Empty(symbols.Symbols);
    }

    [Fact]
    public void WithoutAScreenACinematicEndsAtOnce()
    {
        var sent = new List<IGameCommand>();
        var p = new ScriptUiPresenter(new Core.Game.Rendering.Messages.MessageStore(), c => { sent.Add(c); return true; }, 0);
        p.Apply(new SimEvent[] { Ui("menu.startCinematic"), Ui("menu.addCinematicPage", "B1_0", "B1_0_title", "1intro"), Ui("menu.updateCinematic") });
        Assert.IsType<CinematicFinished>(Assert.Single(sent));
        Assert.Equal(1, p.CinematicsSkipped);
    }
}
