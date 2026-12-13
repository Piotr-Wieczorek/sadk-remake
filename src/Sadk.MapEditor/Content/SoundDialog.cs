using Core.MapEditor.Dialogs;
using Core.MapEditor.Generate;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Text;

namespace Core.MapEditor.Content;

/// <summary>
/// New sound (docs/remake/map-editor.md §4.2), opened from the Ambient sounds section of the object list: an Ogg Vorbis or WAVE file,
/// its name in the map's languages and the range it is heard over; Play plays the file, Keep makes it an ambient sound of the map's own
/// (<see cref="OwnContentEdits"/>), listed and placed as the base game's. Started for a sound of the map's own, it changes that one. The
/// remake's own: the original's editor has no sounds of a map's own.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class SoundDialog : ContentDialog
{
    public const string DialogId = "core.mapeditor.content.sound";

    SoundRequest request;
    readonly Dictionary<string, LineEdit> names = new(StringComparer.Ordinal);
    LineEdit? file;
    SpinBox? range, volume;
    AudioStreamPlayer? player;

    public SoundDialog(EditorContext context) : base(context, "!core.mapeditor.content.sound.title") =>
        request = Defaults(context);

    protected override bool AppliesAsEdit => false;
    protected override bool HasWhere => false;
    protected override bool CanCollect => false;
    protected override string ApplyText => "!core.mapeditor.content.keep";
    protected override Vector2I Size => new(560, 420);

    static SoundRequest Defaults(EditorContext c) =>
        OwnContentEdits.BaseAmbient(c) is { } like ? SoundRequest.Defaults([like]) : new SoundRequest();

    public override void Start(string? key)
    {
        var own = key is not null ? Context.Session.OwnContent?.Sound(key) : null;
        request = own is not null
            ? new SoundRequest { Key = own.Key, Names = own.Names, Range = own.Range, Volume = own.Volume }
            : Defaults(Context);
        Fill();
        Say(own is not null ? string.Format(Locale.Fetch("!core.mapeditor.content.sound.changing"), own.Names.GetValueOrDefault(Locale.Language) ?? own.Key) : "");
    }

    protected override Control BuildContent()
    {
        var box = new VBoxContainer();
        var grid = new GridContainer { Columns = 2 };
        foreach (var lang in Locale.Current?.Languages is { Count: > 0 } all ? all : [Locale.Language.Length > 0 ? Locale.Language : "en"])
        {
            var edit = new LineEdit { PlaceholderText = Locale.Fetch("!core.mapeditor.content.name.hint") };
            names[lang] = edit;
            DialogRows.Row(grid, string.Format(Locale.Fetch("!core.mapeditor.content.name"), lang), edit);
        }
        var fileRow = GeneratorRows.FileRow(() => Window, "", ContentFiles.AudioFilters, _ => { });
        file = fileRow.GetChild<LineEdit>(0);
        file.PlaceholderText = Locale.Fetch("!core.mapeditor.content.sound.file.hint");
        DialogRows.Row(grid, "!core.mapeditor.content.sound.file", fileRow);
        range = DialogRows.Number(1, 1000, 1, request.Range, _ => { });
        range.TooltipText = Locale.Fetch("!core.mapeditor.content.range.about");
        DialogRows.Row(grid, "!core.mapeditor.content.range", range);
        volume = DialogRows.Number(0, 255, 1, request.Volume, _ => { });
        DialogRows.Row(grid, "!core.mapeditor.content.volume", volume);
        box.AddChild(grid);
        var play = new Button { Text = Locale.Fetch("!core.mapeditor.content.play"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        play.Pressed += Play;
        var stop = new Button { Text = Locale.Fetch("!core.mapeditor.content.stop"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        stop.Pressed += () => player?.Stop();
        var buttons = new HBoxContainer();
        buttons.AddChild(play);
        buttons.AddChild(stop);
        box.AddChild(buttons);
        box.AddChild(new Label
        {
            Text = Locale.Fetch("!core.mapeditor.content.sound.about"), AutowrapMode = TextServer.AutowrapMode.WordSmart,
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, CustomMinimumSize = new Vector2(480, 0),
        });
        Fill();
        return box;
    }

    void Fill()
    {
        if (file is null) return;
        foreach (var (lang, edit) in names) edit.Text = request.Names.GetValueOrDefault(lang, "");
        file.Text = request.File;
        range!.Value = request.Range;
        volume!.Value = request.Volume;
    }

    /// <summary>
    /// The request as the dialog's rows give it.
    /// </summary>
    public SoundRequest Request => file is null ? request : request with
    {
        Names = names.Where(kv => kv.Value.Text.Trim().Length > 0).ToDictionary(kv => kv.Key, kv => kv.Value.Text.Trim()),
        File = file.Text.Trim(), Range = (float)range!.Value, Volume = (int)volume!.Value,
    };

    // the file chosen (or the changed sound's), played once at the listener's full volume
    void Play()
    {
        var r = Request;
        byte[] audio;
        string extension;
        try
        {
            if (r.File.Length > 0) (audio, extension) = ContentFiles.Audio(File.ReadAllBytes(r.File), r.File);
            else if (r.Key is { } key && Context.Session.OwnContent?.Sound(key) is { } own) (audio, extension) = (own.Audio, own.Extension);
            else
            {
                Say("!core.mapeditor.content.nosound");
                return;
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Say(e.Message);
            return;
        }
        AudioStream? stream = extension == "ogg" ? AudioStreamOggVorbis.LoadFromBuffer(audio) : AudioStreamWav.LoadFromBuffer(audio);
        if (stream is null)
        {
            Say(string.Format(Locale.Fetch("!core.mapeditor.content.badsound"), r.File));
            return;
        }
        if (player is null || !GodotObject.IsInstanceValid(player))
        {
            player = new AudioStreamPlayer();
            Window?.AddChild(player);
        }
        player.Stream = stream;
        player.VolumeDb = Mathf.LinearToDb(Math.Max(1, r.Volume) / 255f);
        player.Play();
        GD.Print($"core.mapeditor: playing {(r.File.Length > 0 ? Path.GetFileName(r.File) : r.Key)} ({audio.Length} bytes, {extension})");
    }

    protected override string? Apply(EditScope where)
    {
        var r = Request;
        if (r.Names.Count == 0) return Locale.Fetch("!core.mapeditor.content.noname");
        player?.Stop();
        return OwnContentEdits.Keep(Context, r);
    }

    protected override void OnClosing() => player?.Stop();
}
