// The shape of the ground. Everything that depends on it while playing (what you see, what you stand on, plants) is made from the same heights.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FrostySdk.Managers;
using Newtonsoft.Json.Linq;

sealed class GroundFeature : Feature
{
    public override string Key => "ground";
    static AssetManager Am => Game.Am;
    static ResAssetEntry Resource(string home) => Am.EnumerateRes((uint)ResourceType.TerrainStreamingTree).FirstOrDefault(r => r.Name.ToLower().StartsWith(home));

    public override object Import(ImportContext c)
    {
        var res = Resource(c.home); if (res == null) return null; var t = new HeightTree(Game.ReadAll(Am.GetRes(res))); var s = c.scene.start ?? new float[3]; var here = t.Finest(s[0], s[2]);
        var squares = t.nodes.Where(n => n.data >= 0).ToList(); if (squares.Count == 0) return null; bool can = !t.nodes.Any(n => n.away);
        var fine = squares.Where(n => t.Step(n) <= 1).ToList(); if (fine.Count == 0) fine = squares;
        return new
        {
            file = res.Name, change = can, why = can ? null : "The game keeps the ground of this map in a different way, so it can't be changed.",
            lowest = 0, highest = t.tall, step = t.tall / 65535, detail = here == null ? 0 : t.Step(here),
            field = new[] { fine.Min(n => n.x0), fine.Min(n => n.z0), fine.Max(n => n.x1), fine.Max(n => n.z1) }, all = new[] { t.root.x0, t.root.z0, t.root.x1, t.root.z1 },
            textures = Textures(c), plants = Plants(c)
        };
    }

    // Pictures the ground is painted with (colour maps only). The textures tool can replace them.
    static List<string> Textures(ImportContext c) => Am.EnumerateEbx("TextureAsset").Where(e => Regex.IsMatch(e.Name, "TerrainTextures?/", RegexOptions.IgnoreCase) && Regex.IsMatch(e.Name, "_(C|CS|CC|D|BC|RGBA)$", RegexOptions.IgnoreCase) && !Regex.IsMatch(e.Name, "Decal|Mask|Water", RegexOptions.IgnoreCase) && e.Bundles.Any(c.bundles.Contains)).Select(e => e.Name).OrderBy(n => n).ToList();

    // Models the game scatters over the ground by itself.
    static List<string> Plants(ImportContext c)
    {
        var res = Am.EnumerateRes((uint)ResourceType.VisualTerrain).FirstOrDefault(r => r.Name.ToLower().StartsWith(c.home)); if (res == null) return new List<string>();
        return Regex.Matches(System.Text.Encoding.ASCII.GetString(Game.ReadAll(Am.GetRes(res))), @"[a-z0-9_/\-]{8,}_mesh(?![a-z0-9_])").Cast<Match>().Select(m => m.Value).Where(n => n.Contains("/")).Distinct().OrderBy(n => n).ToList();
    }

    public override void Export(ExportContext c, JToken edits)
    {
        string file = (string)edits["file"]; if (file == null) return; var change = GroundChange.Read(File.ReadAllBytes(c.UserFile(file))); if (change.tiles.Count == 0) return;
        string home = c.scene.level.Substring(0, c.scene.level.LastIndexOf('/') + 1).ToLower(); var res = Resource(home) ?? throw new Exception("This map has no ground that can be changed.");
        var was = Game.ReadAll(Am.GetRes(res)); var tree = new HeightTree((byte[])was.Clone()); int clipped = tree.Apply(change); if (was.SequenceEqual(tree.d)) return;
        Check(new HeightTree(was), new HeightTree(tree.d), change); c.Res(res.Name, tree.d); var cover = GroundCover.Open(c); if (cover != null && cover.Follow(change)) c.Res(cover.resource, cover.d); c.Note("ground reshaped" + (clipped > 0 ? $" (some places reached the {(change.tiles.Values.Any(t => t.Any(v => v < 0)) ? "lowest or " : "")}highest ground this map allows)" : ""));
        int spawns = Spawns(c, new HeightTree(was), new HeightTree(tree.d)); if (spawns > 0) c.Note($"{spawns} spawn point{(spawns == 1 ? "" : "s")} moved with the ground");
    }

    // Players and vehicles start at fixed heights. Those that stood on the old ground have to stand on the new one.
    static int Spawns(ExportContext c, HeightTree old, HeightTree now)
    {
        int moved = 0; foreach (var layer in c.scene.layers.GroupBy(l => l.file).Select(g => g.First()))
        {
            var world = new Mat(layer.matrix); int i = -1; foreach (object o in Game.Load(layer.file).Objects)
            {
                i++; string type = o.GetType().Name; if (type.IndexOf("Spawn", StringComparison.Ordinal) < 0) continue; string field = o.GetType().GetProperty("BlueprintTransform") != null ? "BlueprintTransform" : o.GetType().GetProperty("Transform") != null ? "Transform" : null;
                if (field == null) continue;
                var at = Mat.From(o.GetType().GetProperty(field).GetValue(o)).Then(world); float? a = old.Height(at.V[9], at.V[11]), b = now.Height(at.V[9], at.V[11]); if (a == null || b == null || Math.Abs(b.Value - a.Value) < 0.01f || at.V[10] < a - 1 || at.V[10] > a + 2) continue;
                at.V[10] += b.Value - a.Value; var mine = c.Open(layer.file).Objects.ElementAt(i); var p = mine.GetType().GetProperty(field); dynamic t = p.GetValue(mine); at.Then(world.Inverse()).WriteTo(t); p.SetValue(mine, t); c.Allow(layer.file, $"{i}.{field}"); moved++;
            }
        }
        return moved;
    }

    // Reads the result again: every sample must be where the change puts it, everything else untouched, and every low/high value must still hold.
    static void Check(HeightTree a, HeightTree b, GroundChange change)
    {
        var bad = new Exception("The ground could not be changed safely, so no mod was made."); if (a.nodes.Count != b.nodes.Count) throw bad; double unit = 65535.0 / a.tall;
        for (int i = 0; i < a.nodes.Count; i++)
        {
            var n = a.nodes[i]; var m = b.nodes[i]; if (n.data != m.data || n.x0 != m.x0 || n.z1 != m.z1) throw bad; if (n.data < 0) continue; float step = a.Step(n);
            for (int z = 0; z < a.side; z++) for (int x = 0; x < a.side; x++)
            {
                int v = a.Sample(n, x, z), w = b.Sample(m, x, z); double by = v == 0 ? 0 : change.At(n.x0 + (x - a.edge) * (double)step, n.z0 + (z - a.edge) * (double)step) * unit, want = v == 0 ? 0 : Math.Max(1, Math.Min(65535, v + by));
                if (by == 0 ? v != w : Math.Abs(w - want) > 0.51) throw bad; bool inside = x >= a.edge && z >= a.edge && x < a.side - a.edge && z < a.side - a.edge; float y = w / 65535f * a.tall;
                if (w != v && inside && (y < m.y0 - 0.05f || y > m.y1 + 0.05f)) throw bad;
            }
        }
    }
}
