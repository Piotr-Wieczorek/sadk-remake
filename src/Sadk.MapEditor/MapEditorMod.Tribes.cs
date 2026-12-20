using Sadk.Engine.Mods;
using Sadk.Engine.Content;
using Sadk.Engine.Intents;

namespace Core.MapEditor;

/// <summary>
/// Edit, Sacrifices and starting goods (docs/remake/map-editor.md §3.8): the dialog (<see cref="TribesDialog"/>) and its changes as
/// intents, for script flows and mods.
/// </summary>
public sealed partial class MapEditorMod
{
    partial void LoadTribes(Registrar to, List<IDisposable> registrations) =>
        to.Register(MapEditorParts.Dialogs, new EditorDialogType(TribesDialog.DialogId, "!core.mapeditor.tribes.title", 550,
            c => new TribesDialog(c)));

    /// <summary>
    /// <c>core.mapeditor.tribes.sacrifice {tribe, sacrifice, on?}</c>: a tribe's temples offer a sacrifice on the open map, last
    /// in their list, or (<c>on=false</c>) no longer; by the registry's keys, one undo step.
    /// </summary>
    [Handler("core.mapeditor.tribes.sacrifice")]
    void OfferSacrifice(TribeSacrificeParams p)
    {
        if (View?.Context is not { } c || c.Edit.Open is not null || !c.Registry.TryGet(BaseKinds.Tribe, p.Tribe, out var tribe)
            || !c.Registry.TryGet(BaseKinds.Sacrifice, p.Sacrifice, out var sacrifice)) return;
        var list = c.Edit.SacrificesOf(tribe.Id).ToList();
        if (list.Contains(sacrifice.Id) == p.On) return;
        if (p.On) list.Add(sacrifice.Id);
        else list.Remove(sacrifice.Id);
        c.BeginEdit("!core.mapeditor.tribes.sacrifices.step");
        c.Edit.SetSacrifices(tribe.Id, list);
        c.EndEdit();
    }

    /// <summary>
    /// <c>core.mapeditor.tribes.preset {id}</c>: a sacrifice preset (<see cref="SacrificePresets"/>, its id:
    /// <c>core.mapeditor.sacrifices.dng.standard</c>, a user's preset) taken on the open map, as the dialog's presets row takes it;
    /// one undo step.
    /// </summary>
    [Handler("core.mapeditor.tribes.preset")]
    void TakeSacrificePreset(TribePresetParams p)
    {
        if (View?.Context is not { } c || c.Edit.Open is not null || c.Presets(SacrificePresets.Kind).Get(p.Id)?.Body is not { } body) return;
        c.BeginEdit("!core.mapeditor.tribes.sacrifices.step");
        SacrificePresets.Apply(c.Edit, c.Registry, body, m => Godot.GD.PushWarning(m));
        c.EndEdit();
    }

    /// <summary>
    /// <c>core.mapeditor.tribes.good {tribe, good, amount}</c>: how much of a good a tribe starts with on the open map (0: none);
    /// by the registry's keys, one undo step.
    /// </summary>
    [Handler("core.mapeditor.tribes.good")]
    void SetStartGood(TribeGoodParams p)
    {
        if (View?.Context is not { } c || c.Edit.Open is not null || p.Amount < 0 || !c.Registry.TryGet(BaseKinds.Tribe, p.Tribe, out var tribe)
            || !c.Registry.TryGet(BaseKinds.Good, p.Good, out var good)) return;
        c.BeginEdit("!core.mapeditor.tribes.goods.step");
        c.Edit.SetInitialGoods(tribe.Id, TribeSetup.With(c.Edit.InitialGoodsOf(tribe.Id), good.Id, p.Amount));
        c.EndEdit();
    }
}

/// <summary>
/// The parameters of <c>core.mapeditor.tribes.sacrifice</c>: the tribe's and the sacrifice's key, offered or not.
/// </summary>
public sealed record TribeSacrificeParams(string Tribe, string Sacrifice, bool On = true);

/// <summary>
/// The parameters of <c>core.mapeditor.tribes.preset</c>: the preset's id.
/// </summary>
public sealed record TribePresetParams(string Id);

/// <summary>
/// The parameters of <c>core.mapeditor.tribes.good</c>: the tribe's and the good's key, the amount.
/// </summary>
public sealed record TribeGoodParams(string Tribe, string Good, int Amount);
