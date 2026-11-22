using Sadk.Presentation.Lobby;
using Sadk.Presentation.Rendering;
using Xunit;

namespace Sadk.Tests.Lobby;

public class LobbyGraphicsTests
{
    [Fact]
    public void TheLobbyTakesTheGamesDefaults()
    {
        var s = new RenderSettings();
        Assert.Equal(2, LobbyGraphics.ObjectDetails(s));
        Assert.True(LobbyGraphics.Shadows(s));
        Assert.True(LobbyGraphics.Mirror(s));
        Assert.True(LobbyGraphics.HighShaderDetail(s));
    }

    [Theory]
    [InlineData(0f, 0)]
    [InlineData(0.24f, 0)]
    [InlineData(0.25f, 1)]
    [InlineData(0.5f, 1)]
    [InlineData(0.74f, 1)]
    [InlineData(0.75f, 2)]
    [InlineData(1f, 2)]
    [InlineData(-1f, 0)]
    [InlineData(3f, 2)]
    public void TheGamesObjectDetailsFallOnTheLobbysThreeSteps(float fraction, int lobby) =>
        Assert.Equal(lobby, LobbyGraphics.ObjectDetails(fraction));

    [Fact]
    public void TheBuildingsDistanceSwitchGivesTheGamesObjectDetails()
    {
        var s = new RenderSettings { BuildingLod = BuildingLodMode.ByDistance, ObjectDetails = 0 };
        Assert.Equal(0, LobbyGraphics.ObjectDetails(s));
        s.BuildingLod = BuildingLodMode.Part0;
        Assert.Equal(2, LobbyGraphics.ObjectDetails(s));
    }

    [Fact]
    public void ReflectionsOffTurnTheMirrorOff()
    {
        var s = new RenderSettings { Reflections = ReflectionMode.Off, Shadows = false, PixelLight = false };
        Assert.False(LobbyGraphics.Mirror(s));
        Assert.False(LobbyGraphics.Shadows(s));
        Assert.False(LobbyGraphics.HighShaderDetail(s));
        s.Reflections = ReflectionMode.ScreenSpace;
        Assert.True(LobbyGraphics.Mirror(s));
    }

    [Fact]
    public void TheGamesFogOffTurnsTheZonesFogOff()
    {
        var s = new RenderSettings();
        Assert.True(LobbyGraphics.Fog(s));
        Assert.True(LobbyRenderOptions.From(s).Fog);
        s.Fog = FogMode.Fixed;
        Assert.True(LobbyGraphics.Fog(s));
        s.Fog = FogMode.Off;
        Assert.False(LobbyGraphics.Fog(s));
        Assert.False(LobbyRenderOptions.From(s).Fog);
    }
}
