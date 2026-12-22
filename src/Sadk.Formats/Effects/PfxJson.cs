using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Sadk.Formats.Effects;

/// <summary>
/// The <c>.pfx.json</c> form of an effect (docs/remake/assets.md §6.1): every field of the binary file (particles.md
/// §3.1) under its name, nothing applied, so the two forms convert into each other without loss. Floats are written
/// in their shortest round-trip form.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public static class PfxJson
{
    static readonly string[] Channels = { "velocity", "size", "color", "opacity" };

    public static string Write(PfxFile f)
    {
        var o = new JsonObject
        {
            ["version"] = f.Version,
            ["params"] = new JsonObject
            {
                ["maxLoops"] = f.MaxLoops,
                ["pos"] = V(f.Pos), ["posVar"] = V(f.PosVar), ["vel"] = V(f.Vel), ["velVar"] = V(f.VelVar),
                ["size"] = f.Size, ["sizeVar"] = f.SizeVar, ["ttl"] = f.Ttl, ["ttlVar"] = f.TtlVar,
                ["spawn"] = f.Spawn, ["spawnVar"] = f.SpawnVar,
                ["color"] = V(f.Color), ["colorVar"] = V(f.ColorVar),
            },
            ["renderer"] = new JsonObject
            {
                ["type"] = f.Renderer.ToString(),
                ["texMin"] = new JsonArray(f.TexMin.X, f.TexMin.Y),
                ["texMax"] = new JsonArray(f.TexMax.X, f.TexMax.Y),
                ["numFrames"] = f.NumFrames,
            },
            ["particleCount"] = f.ParticleCount,
        };
        var curves = new JsonObject();
        for (int i = 0; i < 4; i++)
        {
            var c = new JsonObject { ["type"] = f.Curves[i].Type };
            if (f.Curves[i].Type is 5 or 6) c["offset"] = f.Curves[i].Offset;
            c["values"] = new JsonArray(f.Curves[i].Values.Select(v => (JsonNode)v).ToArray());
            curves[Channels[i]] = c;
        }
        o["curves"] = curves;
        o["passIndex"] = f.PassIndex;
        return o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
    }

    /// <summary>
    /// Reads the JSON form; the original's load fix-ups are applied unless asked not to.
    /// </summary>
    public static PfxFile Read(string json, bool applyLoadFixups = true)
    {
        var o = JsonNode.Parse(json)!.AsObject();
        var p = o["params"]!.AsObject();
        var r = o["renderer"]!.AsObject();
        var f = new PfxFile
        {
            Version = (string)o["version"]!,
            MaxLoops = (int)p["maxLoops"]!,
            Pos = V3(p["pos"]), PosVar = V3(p["posVar"]), Vel = V3(p["vel"]), VelVar = V3(p["velVar"]),
            Size = (float)p["size"]!, SizeVar = (float)p["sizeVar"]!, Ttl = (float)p["ttl"]!, TtlVar = (float)p["ttlVar"]!,
            Spawn = (float)p["spawn"]!, SpawnVar = (float)p["spawnVar"]!,
            Color = V4(p["color"]), ColorVar = V4(p["colorVar"]),
            Renderer = Enum.Parse<PfxRenderer>((string)r["type"]!),
            TexMin = new Vector2((float)r["texMin"]![0]!, (float)r["texMin"]![1]!),
            TexMax = new Vector2((float)r["texMax"]![0]!, (float)r["texMax"]![1]!),
            NumFrames = (int?)r["numFrames"] ?? 1,
            ParticleCount = (int)o["particleCount"]!,
            PassIndex = (int?)o["passIndex"] ?? 0,
        };
        var curves = o["curves"]!.AsObject();
        for (int i = 0; i < 4; i++)
        {
            var c = curves[Channels[i]]!.AsObject();
            f.Curves[i] = new PfxCurve((int)c["type"]!, c["values"]!.AsArray().Select(v => (float)v!).ToArray(), (int?)c["offset"] ?? 0);
        }
        if (applyLoadFixups) f.ApplyLoadFixups();
        return f;
    }

    static JsonArray V(Vector3 v) => new(v.X, v.Y, v.Z);
    static JsonArray V(Vector4 v) => new(v.X, v.Y, v.Z, v.W);
    static Vector3 V3(JsonNode? n) => new((float)n![0]!, (float)n[1]!, (float)n[2]!);
    static Vector4 V4(JsonNode? n) => new((float)n![0]!, (float)n[1]!, (float)n[2]!, (float)n[3]!);
}
