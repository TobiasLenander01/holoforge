// Lakes, rivers and sea. What you see and what the game treats as water are two files with the same shape; both move together.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FrostySdk.Managers;
using Newtonsoft.Json.Linq;

sealed class WaterFeature : Feature
{
    public override string Key => "water";
    const float Limit = 50, Away = -1500;
    static ResAssetEntry Physics(string home) => Game.Am.EnumerateRes((uint)ResourceType.HavokPhysicsData).FirstOrDefault(r => r.Name.ToLower().StartsWith(home) && r.Name.ToLower().EndsWith("water.mesh"));

    static string Kind(string shader)
    {
        string s = shader.Substring(shader.LastIndexOf('/') + 1); foreach (var (word, name) in new[] { ("Ocean", "Sea"), ("Foam", "Foam"), ("Lake", "Lake"), ("Pond", "Pond"), ("River", "River"), ("Running", "Stream"), ("Sludge", "Sludge") }) if (s.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return name; return "Water";
    }

    public override object Import(ImportContext c)
    {
        var cover = GroundCover.Load(c.home); if (cover == null || !cover.Water.Any(p => p.triangles > 0)) return null; var physics = Physics(c.home); string why = null;
        if (physics == null) why = "This water is only a picture."; else try { WaterPhysics.Heights(Game.ReadAll(Game.Am.GetRes(physics))); } catch (Exception e) { why = e.Message; }
        var output = new MemoryStream(); var w = new BinaryWriter(output); var bodies = new List<object>();
        foreach (var g in cover.Water.Where(p => p.triangles > 0).GroupBy(p => Kind(p.name)))
        {
            int at = (int)output.Position, vertices = 0; var areas = new Dictionary<int, double>(); float low = float.MaxValue, high = float.MinValue; var box = new[] { float.MaxValue, float.MaxValue, float.MinValue, float.MinValue };
            foreach (var p in g) for (int k = 0; k < p.count; k++) { int v = p.vertices + k * p.stride; float x = cover.F(v), y = cover.F(v + 4), z = cover.F(v + 8); w.Write(x); w.Write(y); w.Write(z); low = Math.Min(low, y); high = Math.Max(high, y); box[0] = Math.Min(box[0], x); box[1] = Math.Min(box[1], z); box[2] = Math.Max(box[2], x); box[3] = Math.Max(box[3], z); }
            int triangles = 0, indices = (int)output.Position;
            foreach (var p in g)
            {
                for (int k = 0; k < p.triangles * 3; k++) w.Write(vertices + BitConverter.ToInt32(cover.d, p.indices + 4 * k)); vertices += p.count; triangles += p.triangles;
                for (int k = 0; k < p.triangles; k++) { var q = Enumerable.Range(0, 3).Select(i => p.vertices + p.stride * BitConverter.ToInt32(cover.d, p.indices + 4 * (k * 3 + i))).ToArray(); double area = Math.Abs((cover.F(q[1]) - cover.F(q[0])) * (cover.F(q[2] + 8) - cover.F(q[0] + 8)) - (cover.F(q[2]) - cover.F(q[0])) * (cover.F(q[1] + 8) - cover.F(q[0] + 8))) / 2; int level = (int)Math.Round((cover.F(q[0] + 4) + cover.F(q[1] + 4) + cover.F(q[2] + 4)) / 3 * 4); areas[level] = (areas.TryGetValue(level, out var a) ? a : 0) + area; }
            }
            bodies.Add(new { name = g.Key, height = areas.OrderByDescending(a => a.Value).First().Key / 4.0, lowest = Math.Round(low, 2), highest = Math.Round(high, 2), area = Math.Round(areas.Values.Sum()), box, offset = at, vertices, indices, triangles });
        }
        File.WriteAllBytes(c.FileFor("water.bin"), output.ToArray());
        var textures = Game.Am.EnumerateEbx("TextureAsset").Where(e => Regex.IsMatch(e.Name, "TerrainTextures?/[^/]*(Water|Wave|Foam|Ocean)[^/]*$", RegexOptions.IgnoreCase) && e.Bundles.Any(c.bundles.Contains)).Select(e => e.Name).OrderBy(n => n).ToList();
        return new { file = "water.bin", bodies, change = why == null, why, move = new { min = -Limit, max = Limit, step = 0.1 }, textures };
    }

    // edits: { move: metres } or { hide: true }, and only: name of the one kind to show. The others stay as physics, which can't be taken apart, so the ground has to cover them.
    public override void Export(ExportContext c, JToken edits)
    {
        bool hide = (bool?)edits["hide"] == true; float by = hide ? Away : (float?)edits["move"] ?? 0; string only = hide ? null : (string)edits["only"]; if (by == 0 && only == null) return; if (float.IsNaN(by) || !hide && Math.Abs(by) > Limit) throw new Exception($"Water can move at most {Limit} m up or down.");
        string home = c.scene.level.Substring(0, c.scene.level.LastIndexOf('/') + 1).ToLower(); var cover = GroundCover.Open(c); var physics = Physics(home); if (cover == null || physics == null || !cover.Water.Any()) throw new Exception("This map has no water that can be changed.");
        var d = (byte[])Game.ReadAll(Game.Am.GetRes(physics)).Clone(); var places = WaterPhysics.Heights(d); foreach (int p in places) BitConverter.GetBytes(BitConverter.ToSingle(d, p) + by).CopyTo(d, p); WaterPhysics.Heights(d);
        cover.MoveWater(by); if (only != null) { if (!cover.Water.Any(p => p.triangles > 0 && Kind(p.name) == only)) throw new Exception($"This map has no water called {only}."); cover.MoveWater(Away, p => Kind(p.name) != only); c.Note("only " + only.ToLower() + " shown"); }
        c.Res(cover.resource, cover.d); c.Res(physics.Name, d); if (by != 0) c.Note(hide ? "water removed" : $"water {(by > 0 ? "raised" : "lowered")} by {Math.Abs(by):0.##} m");
    }
}
