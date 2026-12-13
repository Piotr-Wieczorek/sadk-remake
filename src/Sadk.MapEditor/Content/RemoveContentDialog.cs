using Core.MapEditor.Dialogs;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Text;

namespace Core.MapEditor.Content;

/// <summary>
/// Removes a texture or sound of the map's own (docs/remake/map-editor.md §4.4): says how much of the map it covers and lets the user
/// pick the base texture that takes its place (the first of the base game's with the same ground flags at first, as Set map format's
/// choice, <see cref="FormatDialog.DefaultReplacement"/>), or for a sound a base ambient sound or none (its places then go).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class RemoveContentDialog : ContentDialog
{
    public const string DialogId = "core.mapeditor.content.remove";

    string? key;
    readonly List<RegistryEntry?> options = new();
    Label? said;
    OptionButton? choice;

    public RemoveContentDialog(EditorContext context) : base(context, "!core.mapeditor.content.remove.title") { }

    protected override bool AppliesAsEdit => false;
    protected override bool HasWhere => false;
    protected override bool CanCollect => false;
    protected override string ApplyText => "!core.mapeditor.content.remove.apply";
    protected override Vector2I Size => new(520, 260);

    public override void Start(string? key)
    {
        this.key = key;
        Fill();
    }

    protected override Control BuildContent()
    {
        var box = new VBoxContainer();
        said = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, CustomMinimumSize = new Vector2(460, 0) };
        box.AddChild(said);
        choice = new OptionButton { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        box.AddChild(DialogRows.Grid(("!core.mapeditor.content.remove.instead", choice)));
        Fill();
        return box;
    }

    void Fill()
    {
        if (said is null || choice is null) return;
        choice.Clear();
        options.Clear();
        if (key is null || Context.Session.OwnContent is not { } content || OwnContentEdits.Entry(Context, content, key) is not { } entry)
        {
            said.Text = Locale.Fetch("!core.mapeditor.content.remove.none");
            return;
        }
        bool sound = entry.Kind.Name == BaseKinds.Sound;
        int uses = OwnContentEdits.Uses(Context, key);
        string name = MapDataLayers.Name(Context.Registry, entry.Kind.Name, entry.Id);
        said.Text = string.Format(Locale.Fetch(sound ? "!core.mapeditor.content.remove.sound" : "!core.mapeditor.content.remove.texture"), name, uses);
        var use = new RemakeOnlyUse(entry.Kind.Name, entry, uses);
        if (sound)
        {
            options.Add(null);
            choice.AddItem(Locale.Fetch("!core.mapeditor.content.remove.away"));
        }
        foreach (var e in RemakeOnly.Replacements(Context.Registry, use, Context.Mod.Simulation))
        {
            options.Add(e);
            choice.AddItem(MapDataLayers.Name(Context.Registry, e.Kind.Name, e.Id));
        }
        var first = FormatDialog.DefaultReplacement(Context, use);
        int at = options.IndexOf(first);
        if (at >= 0) choice.Select(at);
        choice.Disabled = uses == 0;
    }

    protected override string? Apply(EditScope where)
    {
        if (key is null) return Locale.Fetch("!core.mapeditor.content.remove.none");
        var replacement = choice is { Selected: >= 0 } c && c.Selected < options.Count ? options[c.Selected] : null;
        return OwnContentEdits.Remove(Context, key, replacement);
    }
}
