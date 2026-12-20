using System.Globalization;
using Sadk.Engine.Content;
using Sadk.Formats.Map;

namespace Sadk.Engine.Simulation;

/// <summary>
/// Setups of a free game on a map, as a game screen or the headless runner makes them before the setup screens exist.
/// </summary>
public static class MatchSetups
{
    /// <summary>
    /// The slots the map stores (<c>MapInfo +0x48..+0xe8</c>): in the shipped free-game maps a local human in slot 0 and
    /// computers on the other start positions, each with a tribe.
    /// </summary>
    public static IReadOnlyList<MatchSlot> MapSlots(S2mMap map) => Enumerable.Range(0, MatchSetup.SlotCount).Select(i =>
    {
        var (tribe, colour, team, ai) = map.Info.Players[i];
        return new MatchSlot((SlotKind)map.Info.PlayerController[i], tribe, colour, team, ai, map.Info.PlayerNames[i] ?? "");
    }).ToArray();

    /// <summary>
    /// A free game (<see cref="MapTypes.FreeGame"/>) on a loaded map: the map's slots, changed by a slot list (<see cref="ParseSlots"/>) when
    /// one is given. A campaign map is started as the original starts it (<c>nMenu::Main::StartCampaignMap</c> S 005df2c0,
    /// players-victory.md §3.4): <see cref="MapTypes.Campaign"/>, whose players come from the slots stored in the map, so a slot list is ignored.
    /// </summary>
    public static MatchSetup ForMap(LoadedMap map, Registry.Registry registry, string? slots = null) => new()
    {
        Map = map.Ref,
        MapType = map.IsCampaign ? MapTypes.Campaign : MapTypes.FreeGame,
        Slots = slots is { Length: > 0 } && !map.IsCampaign ? ParseSlots(slots, registry, MapSlots(map.Map)) : MapSlots(map.Map),
    };

    /// <summary>
    /// A slot list: one entry per slot from slot 0, separated by commas; each entry
    /// <c>kind[:tribe[:team[:level[:colour[:name]]]]]</c>, where an empty field keeps the slot's value and the slots after the
    /// list keep theirs, then the slot's values of slot settings (<see cref="MatchSlot.Values"/>), each <c>;name=value</c> by the
    /// setting's full name. Kinds: <c>closed</c>, <c>computer</c>, <c>human</c> (the local player), <c>remote</c>, or the
    /// original's numbers 0..3 (not the lobby's). A tribe is a registry key (<c>bavarians</c>), a tribe's name or an
    /// original id in hex.
    /// <code><![CDATA[
    /// human:bavarians,computer:egyptians::2;handicap.factor=80,closed
    /// ]]></code>
    /// </summary>
    public static IReadOnlyList<MatchSlot> ParseSlots(string spec, Registry.Registry registry, IReadOnlyList<MatchSlot> defaults)
    {
        var slots = Enumerable.Range(0, MatchSetup.SlotCount).Select(i => i < defaults.Count ? defaults[i] : new MatchSlot(Colour: i)).ToArray();
        var entries = spec.Split(',');
        if (entries.Length > slots.Length) throw new FormatException($"{entries.Length} slots; there are {slots.Length}");
        for (int i = 0; i < entries.Length; i++)
        {
            var parts = entries[i].Split(';');
            var f = parts[0].Split(':');
            var s = slots[i];
            foreach (var value in parts.Skip(1))
            {
                int eq = value.IndexOf('=');
                if (eq <= 0) throw new FormatException($"slot {i}: \"{value}\" is no slot setting's name=value");
                s = s.WithValue(value[..eq].Trim(), value[(eq + 1)..].Trim());
            }
            string Field(int k) => k < f.Length ? f[k].Trim() : "";
            int Int(int k, int keep) => Field(k) is { Length: > 0 } v
                ? int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : throw new FormatException($"slot {i}: \"{v}\" is no number")
                : keep;
            var kind = Field(0).ToLowerInvariant() switch
            {
                "" => s.Kind,
                "closed" or "0" => SlotKind.Closed,
                "computer" or "ai" or "1" => SlotKind.Computer,
                "human" or "local" or "2" => SlotKind.LocalHuman,
                "remote" or "3" => SlotKind.RemoteHuman,
                var k => throw new FormatException($"slot {i}: no slot kind \"{k}\" (closed, computer, human, remote)"),
            };
            int tribe = Field(1) is { Length: > 0 } t ? Tribe(t, registry) ?? throw new FormatException($"slot {i}: no tribe \"{t}\"") : s.Tribe;
            slots[i] = s with
            {
                Kind = kind, Tribe = tribe, Team = Int(2, s.Team), AiLevel = Int(3, s.AiLevel), Colour = Int(4, s.Colour),
                Name = Field(5) is { Length: > 0 } name ? name : s.Name,
            };
        }
        return slots;
    }

    /// <summary>
    /// The god players of a setup (<see cref="MatchSetup.GodPlayers"/>) from the match's <c>god</c> parameter: <c>true</c> the
    /// slots of the local human, <c>false</c> or empty none, else slot indices separated by commas (<c>0,2</c>). Ascending and
    /// without repeats.
    /// </summary>
    public static IReadOnlyList<int> GodPlayers(string? spec, IReadOnlyList<MatchSlot> slots)
    {
        var text = spec?.Trim().ToLowerInvariant() ?? "";
        if (text is "" or "false") return Array.Empty<int>();
        if (text == "true")
            return Enumerable.Range(0, slots.Count).Where(i => slots[i].Kind == SlotKind.LocalHuman).ToArray();
        var gods = new SortedSet<int>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out int slot) || slot < 0 || slot >= MatchSetup.SlotCount)
                throw new FormatException($"god: \"{part}\" is no slot 0..{MatchSetup.SlotCount - 1} (or true, false)");
            gods.Add(slot);
        }
        return gods.ToArray();
    }

    static int? Tribe(string text, Registry.Registry registry)
    {
        if (registry.TryGet(BaseKinds.Tribe, text, out var e)) return e.Id;
        foreach (var t in registry.Entries(BaseKinds.Tribe))
            if (string.Equals(t.Key, text, StringComparison.OrdinalIgnoreCase)
                || string.Equals((t.Definition as TribeDef)?.Name, text, StringComparison.OrdinalIgnoreCase)) return t.Id;
        return int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int id) && registry.TryGetById(BaseKinds.Tribe, id, out _)
            ? id : null;
    }
}
