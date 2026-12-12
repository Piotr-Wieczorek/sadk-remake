using System.Globalization;
using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Text;

namespace Core.MapEditor;

public sealed partial class EditorContext
{
    // EditorView.ApplyMods, for the dialog
    internal Func<ModsPlan, bool, string>? ModsApplier { get; set; }
}

/// <summary>
/// The mods of the open map (docs/remake/map-editor.md §6.1): applying the choices of <see cref="ModsDialog"/>, opening the map again where
/// other mods are needed for it, and the author's own code, which is not asked about (§6.3).
/// </summary>
public sealed partial class EditorView
{
    // the map read from its package: its mods, and its code as the author's own when it was let in
    void OpenMods(EditorSession session, byte[] package)
    {
        session.ReadMods(MapMods.Read(package));
        if (modContext?.Maps is not { } maps) return;
        var brings = MapBrings.OfPackage(session.PackagePath ?? "", package);
        if (maps.Allowed(brings)) session.CodeTrust.AddAll(brings);
    }

    // a package just written (Save, test play): its code is allowed when all of it is the author's own
    internal void AllowOwnCode(EditorSession session, string path, byte[] package)
    {
        if (modContext?.Maps is not { } maps || session.Format == MapFormat.Original) return;
        var brings = MapBrings.OfPackage(path, package);
        if (session.CodeTrust.Covers(brings) && !maps.AllowOwn(brings))
            GD.PushWarning($"core.mapeditor: the map's code could not be noted as allowed ({MapConsents.FileName})");
    }

    /// <summary>
    /// Gives the map the chosen mods, one undo step. When the map then needs other mods than the loaded ones, it has to be saved and
    /// opened again for them, and the undo history goes with it: both happen when the user says yes, and nothing when not. Returns what to
    /// say.
    /// </summary>
    /// <param name="plan">the choices</param>
    /// <param name="ask">false: saved and opened again without asking</param>
    public string ApplyMods(ModsPlan plan, bool ask)
    {
        if (Context is not { } c || Ui is null) return "";
        var s = c.Session;
        if (s.Format != MapFormat.Remake) return Locale.Fetch("!core.mapeditor.remakeonly");
        if (s.Edit.Open is not null) return Locale.Fetch("!core.mapeditor.file.editopen");
        if (plan.Result.Same(s.Mods)) return Locale.Fetch("!core.mapeditor.dialog.nothing");
        bool again = false;
        if (c.Mod.Maps is { } maps)
        {
            var mods = maps.Installed();
            var set = MapModSet.For(plan.Result.Brings, mods.Catalog, mods.Enabled, withCode: true);
            var problems = set.Missing.Select(m => m.Text).ToList();
            if (problems.Count == 0) problems.AddRange(LoadOrder.Resolve(set.Catalog, set.Enabled).Errors.Errors.Select(e => e.ToString()));
            if (problems.Count > 0) return string.Format(Locale.Fetch("!core.mapeditor.mods.wontload"), string.Join("\n", problems));
            again = set.Key != mods.MapSet;
        }
        void Set()
        {
            foreach (var id in plan.Packed)
                if (plan.Result.Carried(id) is { } copy) s.CodeTrust.Add(copy.Source);
            s.SetMods(plan.Result);
        }
        if (!again)
        {
            Set();
            return Locale.Fetch("!core.mapeditor.mods.done");
        }
        void Go()
        {
            Set();
            Save(OpenAgain);
        }
        if (!ask)
        {
            Go();
            return Locale.Fetch("!core.mapeditor.mods.reopening");
        }
        EditorDialogs.Confirm(Ui, Locale.Fetch("!core.mapeditor.mods.reopen"), Go);
        return Locale.Fetch("!core.mapeditor.mods.asked");
    }

    // the saved map opened again where the user is in it: the same mode, overlays and camera
    void OpenAgain()
    {
        if (Context is not { } c || c.Session.PackagePath is not { } path) return;
        string N(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        var q = $"core.mapeditor.open?map={Uri.EscapeDataString(path)}&x={N(camera.Focus.X)}&z={N(camera.Focus.Z)}" +
            $"&yaw={N(Mathf.RadToDeg(camera.Yaw))}&pitch={N(Mathf.RadToDeg(camera.Pitch))}&distance={N(camera.Distance)}";
        if (c.ModeId is { } mode) q += $"&mode={Uri.EscapeDataString(mode)}";
        if (OverlaysShown.Count > 0) q += $"&overlay={Uri.EscapeDataString(string.Join(',', OverlaysShown))}";
        if (back is not null) q += $"&back={Uri.EscapeDataString(back)}";
        intents.Emit(Intent.Parse(q));
    }
}
