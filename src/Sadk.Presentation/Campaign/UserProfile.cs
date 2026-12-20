using System.Globalization;
using System.Xml.Linq;
using Sadk.Engine;

namespace Sadk.Presentation.Campaign;

/// <summary>
/// The player's profile: the original's <c>UserProfile</c> (0xc0 bytes, singleton S 0088a594, app-shell.md §2.6, §3.9) as far as
/// the front end uses it. The fields are the last save's name (<c>+0x08</c>, <c>UserProfile::SetLastSaveName</c> S 00579d60), the
/// campaign difficulty (<c>+0x3c</c>, default 2, <c>ResetSettingsDefaults</c> S 00579c00) and the map states (<c>+0xb0</c>,
/// <see cref="UserMapStates"/>). Presentation state only: nothing of it reaches the simulation except the difficulty a
/// campaign map is started with (the start descriptor's <c>+0x20</c>, S 005df2c0).
/// <para>
/// The original keeps the first two in <c>users\settings.cfg</c> and the map states in <c>users\data.cfg</c> (binary
/// <c>NCore::FileStream</c> files). The remake keeps all three in one XML file of its own, <c>profile.xml</c> in the user folder
/// (<see cref="UserData.Root"/>; the format is in docs/development.md "The user profile"), and writes it after every change,
/// where the original writes <c>settings.cfg</c> on a difficulty click (S 005ded70) and <c>data.cfg</c> on a win
/// (<c>UserProfile_SaveMapStates</c> S 00579430) and both at shutdown. Elements of the file the remake does not know (a mod's) are
/// kept as they are.
/// </para>
/// <para>
/// The profile is a service of the mod set (the host provides it, <c>ModHost.ProvideServices</c>): a mod reaches it with
/// <c>ctx.Services.Get&lt;UserProfile&gt;()</c>. A mod's campaign keeps its maps' states in the same <see cref="MapStates"/>
/// under its own map names, so prerequisites may name maps of any campaign; anything else a mod keeps per player goes in a
/// section of its own (<see cref="Section"/>), which stays in the file while the mod is not loaded.
/// </para>
/// <code><![CDATA[
/// var profile = ctx.Services.Get<UserProfile>()!;
/// var mine = profile.Section("mymod");          // <mymod/> under the profile's root, made when missing
/// mine.SetAttributeValue("visits", (int?)mine.Attribute("visits") + 1 ?? 1);
/// profile.Save();
/// ]]></code>
/// </summary>
[ModApi]
public sealed class UserProfile
{
    /// <summary>
    /// The profile's file name in the user folder.
    /// </summary>
    public const string FileName = "profile.xml";

    /// <summary>
    /// The difficulty a new profile has (<c>ResetSettingsDefaults</c> S 00579c00: <c>+0x3c</c> = 2, "normal").
    /// </summary>
    public const int DefaultDifficulty = 2;

    static UserProfile? current;
    static readonly object gate = new();

    XDocument document;
    string lastSaveName = "";
    int difficulty = DefaultDifficulty;

    UserProfile(string? path, XDocument document)
    {
        Path = path;
        this.document = document;
        MapStates = new UserMapStates();
        MapStates.Changed += Save;
    }

    /// <summary>
    /// The player's profile, read from the user folder on first use (an empty one when there is no file yet): the one the game
    /// provides as the set's service. Code with a mod's context asks the services instead.
    /// </summary>
    public static UserProfile Current
    {
        get
        {
            lock (gate) return current ??= Load(System.IO.Path.Combine(UserData.Root, FileName));
        }
    }

    /// <summary>
    /// Replaces the profile <see cref="Current"/> gives (a test's, or a tool's that switches players); null reads the file again
    /// on next use.
    /// </summary>
    public static void SetCurrent(UserProfile? profile)
    {
        lock (gate) current = profile;
    }

    /// <summary>
    /// The file the profile is written to; null for a profile kept in memory only.
    /// </summary>
    public string? Path { get; }

    /// <summary>
    /// The profile changed (and was written).
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// <c>+0x08</c>: the name of the last save (without folder and extension); empty for none. <c>GameFile_Save</c> S 005aa260
    /// sets it (S 005aa478, offline and as the host); <c>BtContinue</c> loads it (S 005dfef0) and is disabled while it is
    /// empty (S 005e1dfd).
    /// </summary>
    public string LastSaveName
    {
        get => lastSaveName;
        set
        {
            value ??= "";
            if (value == lastSaveName) return;
            lastSaveName = value;
            Save();
        }
    }

    /// <summary>
    /// <c>+0x3c</c>: the campaign difficulty 0..3 (<c>DiffButton&lt;n&gt;</c>'s <c>data</c>), which a campaign map is started with;
    /// set by a difficulty button (<c>OnDifficultyButtonClicked</c> S 005ded70).
    /// </summary>
    public int Difficulty
    {
        get => difficulty;
        set
        {
            if (value == difficulty) return;
            difficulty = value;
            Save();
        }
    }

    /// <summary>
    /// <c>+0xb0</c>: the state of every map ever loaded (<c>UserMapStates</c>).
    /// </summary>
    public UserMapStates MapStates { get; }

    /// <summary>
    /// The names of the profile's own elements, which no section may take.
    /// </summary>
    public static IReadOnlyList<string> OwnElements { get; } = ["LastSave", "Campaign", "MapStates"];

    /// <summary>
    /// A mod's section of the profile: the element <paramref name="name"/> under the profile's root (your mod's id, or a name
    /// that starts with it), made empty when the file has none. Change it and call <see cref="Save"/>; the profile writes it as
    /// it stands, and keeps it while the mod that wrote it is not loaded.
    /// </summary>
    /// <exception cref="ArgumentException">the name is one of the profile's own (<see cref="OwnElements"/>) or no XML name</exception>
    public XElement Section(string name)
    {
        CheckSection(name);
        var root = document.Root!;
        if (root.Element(name) is { } e) return e;
        e = new XElement(name);
        root.Add(e);
        return e;
    }

    /// <summary>
    /// Whether the profile has the section <paramref name="name"/> (<see cref="Section"/>).
    /// </summary>
    public bool HasSection(string name)
    {
        CheckSection(name);
        return document.Root!.Element(name) is not null;
    }

    /// <summary>
    /// Takes the section <paramref name="name"/> away (written with the next <see cref="Save"/>); false when there was none.
    /// </summary>
    public bool RemoveSection(string name)
    {
        CheckSection(name);
        if (document.Root!.Element(name) is not { } e) return false;
        e.Remove();
        return true;
    }

    static void CheckSection(string name)
    {
        if (OwnElements.Contains(name, StringComparer.Ordinal)) throw new ArgumentException($"\"{name}\" is the profile's own element", nameof(name));
        try
        {
            System.Xml.XmlConvert.VerifyName(name);
        }
        catch (System.Xml.XmlException)
        {
            throw new ArgumentException($"\"{name}\" is no XML name", nameof(name));
        }
    }

    /// <summary>
    /// A profile kept in memory only (never written).
    /// </summary>
    public static UserProfile InMemory() => new(null, NewDocument());

    /// <summary>
    /// Reads the profile at <paramref name="path"/>; a missing or unreadable file gives an empty profile that is written there on
    /// its first change.
    /// </summary>
    public static UserProfile Load(string path)
    {
        XDocument doc;
        try
        {
            doc = File.Exists(path) ? XDocument.Load(path) : NewDocument();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            Console.Error.WriteLine($"profile: {path}: {e.Message}; starting with an empty profile");
            doc = NewDocument();
        }
        var profile = new UserProfile(path, doc);
        profile.Read();
        return profile;
    }

    /// <summary>
    /// Reads the profile from its XML text (for tools and tests); kept in memory only.
    /// </summary>
    public static UserProfile Parse(string xml)
    {
        var profile = new UserProfile(null, XDocument.Parse(xml));
        profile.Read();
        return profile;
    }

    static XDocument NewDocument() => new(new XElement(Root, new XAttribute("version", Version)));

    const string Root = "Profile";
    const int Version = 1;

    void Read()
    {
        var root = document.Root;
        if (root is null || root.Name.LocalName != Root)
        {
            document = NewDocument();
            return;
        }
        lastSaveName = (string?)root.Element("LastSave")?.Attribute("name") ?? "";
        difficulty = Int(root.Element("Campaign")?.Attribute("difficulty"), DefaultDifficulty);
        MapStates.Read(root.Element("MapStates")?.Elements("MapState").Select(e => new UserMapState((string?)e.Attribute("name") ?? "")
        {
            State = (MapStateKind)Int(e.Attribute("state"), (int)MapStateKind.Started),
            Completed = (bool?)e.Attribute("completed") ?? false,
            Difficulty = Int(e.Attribute("difficulty"), -1),
        }) ?? Enumerable.Empty<UserMapState>());
    }

    static int Int(XAttribute? a, int fallback) =>
        a is not null && int.TryParse(a.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    /// <summary>
    /// The profile as XML: its known elements written anew, the others kept.
    /// </summary>
    public XDocument ToXml()
    {
        var root = document.Root!;
        root.SetAttributeValue("version", Version);
        Replace(root, new XElement("LastSave", new XAttribute("name", lastSaveName)));
        Replace(root, new XElement("Campaign", new XAttribute("difficulty", difficulty)));
        Replace(root, new XElement("MapStates", MapStates.All.Select(s => new XElement("MapState",
            new XAttribute("name", s.Name), new XAttribute("state", (int)s.State),
            new XAttribute("completed", s.Completed ? "true" : "false"), new XAttribute("difficulty", s.Difficulty)))));
        return document;
    }

    static void Replace(XElement root, XElement e)
    {
        if (root.Element(e.Name) is { } old) old.ReplaceWith(e);
        else root.Add(e);
    }

    /// <summary>
    /// Writes the profile to its file (through a temporary file, so a crash never leaves half a profile) and tells
    /// <see cref="Changed"/>; a profile in memory only just tells.
    /// </summary>
    public void Save()
    {
        var xml = ToXml();
        if (Path is { } path)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
                var temp = path + ".tmp";
                xml.Save(temp);
                File.Move(temp, path, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // UserProfile_SaveMapStates S 00579430 does nothing when the file cannot be opened
                Console.Error.WriteLine($"profile: {path}: {e.Message}");
            }
        }
        Changed?.Invoke();
    }
}
