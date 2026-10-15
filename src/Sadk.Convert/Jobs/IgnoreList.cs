namespace Sadk.Convert.Jobs;

/// <summary>
/// Files that are not converted on purpose, with the reason (docs/remake/assets.md §6.1; formats-inventory.md §3.14).
/// They are taken out before the factories run, so no job sees them.
/// </summary>
static class IgnoreList
{
    static readonly (string Pattern, string Reason)[] Rules =
    {
        // whole kinds
        ("*.fx", "D3D9 effect; the remake's shaders are its own (renderer.md §7.5)"),
        ("*.inc", "D3D9 effect include"),
        ("*.psd", "artist's source picture"),
        ("*.lep", "logical-editor preset of the development tools"),
        ("*.ico", "window icon"),
        ("*.html", "web page of the dead lobby"),
        ("*.sav", "stray save file the client never reads"),
        ("*.npc", "lobby avatar: converted when the remake has the 3D lobby"),
        // single files
        ("uninstall/*", "installer pictures"),
        ("s2008_devnews.txt", "developer news"),
        ("lobby/web/*", "web page of the dead lobby"),
        ("game/language/*/info.txt", "text table no code loads"),
        ("game/language/*/dialogs.txt", "text table no code loads"),
        ("game/language/crashmsg.ini", "crash dialog text of the original"),
        ("game/settings/properties_filterlist.ini", "unused"),
        ("game/settings/network - Copy.ini", "stray copy"),
        ("lobby/config/LobbySettings - Copy.ini", "stray copy"),
        ("game/language/*/fonts/Kopie von system_00.tga", "stray copy of system_00.tga"),
        ("game/map/Presentation.s2m", "prototype map in the old layout (map-format.md §9; tools/s2m_upgrade.py)"),
        ("game/map/X_MediterranDemo.s2m", "prototype map in the old layout (map-format.md §9; tools/s2m_upgrade.py)"),
    };

    public static string? Reason(string path)
    {
        foreach (var (pattern, reason) in Rules)
            if (Matches(pattern, path)) return reason;
        return null;
    }

    /// <summary>
    /// <c>*</c> matches within one folder, except as the last segment of a folder pattern (<c>uninstall/*</c>), which takes
    /// everything below. A pattern without <c>/</c> matches the file name.
    /// </summary>
    static bool Matches(string pattern, string path)
    {
        if (!pattern.Contains('/')) return Glob(pattern, path[(path.LastIndexOf('/') + 1)..]);
        var ps = pattern.Split('/');
        var xs = path.Split('/');
        if (ps[^1] == "*" && ps.Length - 1 < xs.Length)
            return ps[..^1].Select((p, i) => Glob(p, xs[i])).All(b => b);
        return ps.Length == xs.Length && ps.Select((p, i) => Glob(p, xs[i])).All(b => b);
    }

    static bool Glob(string pattern, string text)
    {
        if (pattern == "*") return true;
        int star = pattern.IndexOf('*');
        if (star < 0) return pattern.Equals(text, StringComparison.OrdinalIgnoreCase);
        var head = pattern[..star];
        var tail = pattern[(star + 1)..];
        return text.Length >= head.Length + tail.Length
               && text.StartsWith(head, StringComparison.OrdinalIgnoreCase)
               && text.EndsWith(tail, StringComparison.OrdinalIgnoreCase);
    }
}
