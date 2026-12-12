using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Panels;
using Sadk.Presentation.Ui;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Core.MapEditor.Objects;

/// <summary>
/// The game's own icons of buildings and goods (<c>iconconfig.xml</c>, <see cref="IconConfig"/>) as pictures of the object list.
/// </summary>
internal static class ObjectIcons
{
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<EditorContext, IconConfig> configs = new();

    static IconConfig Config(EditorContext c) => configs.GetValue(c, static c => IconConfig.Read(c.Render.Document(UiLayout.IconConfigFile)));

    internal static Texture2D? Building(EditorContext c, RegistryEntry? type) =>
        type?.Definition is BuildingDef d ? Picture(c, Config(c).Buildings.Of(d)) : null;

    internal static Texture2D? Good(EditorContext c, RegistryEntry? good) =>
        good?.Definition is GoodDef d ? Picture(c, Config(c).Goods.Of(d.Name)) : null;

    static AtlasTexture? Picture(EditorContext c, UiPicture? picture) =>
        picture is { } p && c.Render.Texture(p.Texture) is { } t ? new AtlasTexture { Atlas = t, Region = p.Region } : null;
}
