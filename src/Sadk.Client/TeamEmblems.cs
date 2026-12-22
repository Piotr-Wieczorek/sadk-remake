using System.Globalization;
using System.Xml.Linq;
using Godot;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering;

/// <summary>
/// The emblems of the set-ups' team buttons by team (the free game's and a room's <c>PlayerTeam</c>), each a template of the
/// layouts' templates (<c>templates.xml</c>) whose <c>shape</c> is the picture. The original has six, one per team 0..5, and a
/// "none" emblem for −1: the room's table S 0087a7c8 (<c>t_freegamebuttoniconcaro</c>, <c>heart</c>, <c>moon</c>, <c>pik</c>,
/// <c>star</c>, <c>cross</c>, then <c>none</c>), which the free game's layout repeats as <c>PlayerTeam</c>'s children <c>team1</c> ..
/// <c>team6</c> (<c>team0</c> for none). After them come the entries of core.game's presentation document
/// <c>visuals/team-emblems.xml</c> (<see cref="DocumentPath"/>), which a mod patches: <c>&lt;Team id="6" template="…"/&gt;</c> gives
/// team 6 (shown as the seventh) an emblem, an id below six replaces the original's. A team the table has no emblem for shows
/// its number (team + 1) in the button's own text, in both set-ups alike; the remake's teams reach a team per player of the room or
/// the free game (the maintainer, 2026-12-21: no cap), so a seventh and an eighth team show "7" and "8" until a mod gives them an
/// emblem.
/// </summary>
public sealed class TeamEmblems
{
    /// <summary>
    /// The presentation document with the emblems after the original's.
    /// </summary>
    public const string DocumentPath = "visuals/team-emblems.xml";

    /// <summary>
    /// The original's table of team emblems (S 0087a7c8, index = team; its seventh entry, the "none" emblem, is
    /// <see cref="OriginalNone"/>).
    /// </summary>
    static readonly string[] Original =
    [
        "t_freegamebuttoniconcaro", "t_freegamebuttoniconheart", "t_freegamebuttoniconmoon", "t_freegamebuttoniconpik",
        "t_freegamebuttoniconstar", "t_freegamebuttoniconcross",
    ];

    /// <summary>
    /// The original's emblem of no team (S 0087a7c8's seventh entry: a picture of one transparent pixel).
    /// </summary>
    public const string OriginalNone = "t_freegamebuttoniconnone";

    /// <summary>
    /// The original's number of team emblems.
    /// </summary>
    public static int OriginalCount => Original.Length;

    readonly string?[] templates;

    TeamEmblems(string?[] templates, string none, IReadOnlyList<string> problems)
    {
        this.templates = templates;
        None = none;
        Problems = problems;
    }

    /// <summary>
    /// The table up to the highest team with an emblem: the teams 0 .. <c>Count − 1</c>.
    /// </summary>
    public int Count => templates.Length;

    /// <summary>
    /// The template of no team's emblem.
    /// </summary>
    public string None { get; }

    /// <summary>
    /// What did not read in the document.
    /// </summary>
    public IReadOnlyList<string> Problems { get; }

    /// <summary>
    /// The template of <paramref name="team"/>'s emblem; <see cref="None"/> for −1 (no team); null for a team without one.
    /// </summary>
    public string? Of(int team) => team < 0 ? None : team < templates.Length ? templates[team] : null;

    /// <summary>
    /// How a team button shows <paramref name="team"/>: its emblem's template (null for none), and the number its text shows (empty
    /// where an emblem is shown or for no team).
    /// </summary>
    public (string? Template, string Number) Look(int team) => Of(team) is { } template
        ? (template, "")
        : (null, (team + 1).ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// The original's table alone.
    /// </summary>
    public static TeamEmblems Base { get; } = Build(null);

    /// <summary>
    /// The emblems of a render context, read once: the original's table, then the document.
    /// </summary>
    public static TeamEmblems Of(RenderContext rc) => rc.Shared(() =>
    {
        var emblems = Build(rc.Document(DocumentPath));
        foreach (var p in emblems.Problems) GD.PushWarning($"{DocumentPath}: {p}");
        return emblems;
    });

    /// <summary>
    /// The original's table and the document (null: none): its <c>&lt;Team id template&gt;</c> entries by team (an id below the
    /// original's six replaces its emblem), its root's <c>none</c> attribute the emblem of no team.
    /// </summary>
    public static TeamEmblems Build(XDocument? document)
    {
        var problems = new List<string>();
        var byTeam = new SortedDictionary<int, string>();
        for (int i = 0; i < Original.Length; i++) byTeam[i] = Original[i];
        foreach (var e in document?.Root?.Elements("Team") ?? [])
        {
            string? id = (string?)e.Attribute("id");
            if (!int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out int team))
            {
                problems.Add($"<Team id=\"{id}\">: the id is no team");
                continue;
            }
            if ((string?)e.Attribute("template") is not { Length: > 0 } template)
            {
                problems.Add($"<Team id=\"{team}\">: no template");
                continue;
            }
            byTeam[team] = template;
        }
        var templates = new string?[byTeam.Count == 0 ? 0 : byTeam.Keys.Max() + 1];
        foreach (var (team, template) in byTeam) templates[team] = template;
        string none = (string?)document?.Root?.Attribute("none") is { Length: > 0 } n ? n : OriginalNone;
        return new TeamEmblems(templates, none, problems);
    }
}
