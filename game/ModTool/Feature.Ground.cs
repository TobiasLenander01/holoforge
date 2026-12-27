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
            textures = Textures(c), plants = Plants(c), spots = Spots(c)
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
        var was = Game.ReadAll(Am.GetRes(res)); if (c.scene.bare) { var land = new HeightTree(was); land.Close(); land.Even(); } // as the editor showed it
        var tree = new HeightTree((byte[])was.Clone()); int clipped = tree.Apply(change); if (was.SequenceEqual(tree.d)) return;
        Check(new HeightTree(was), new HeightTree(tree.d), change); if (!c.Skip("land")) c.Res(res.Name, c.scene.bare && !c.Skip("paint") ? Repaint(c, res.Name, tree, change) : tree.d); var cover = GroundCover.Open(c); if (cover != null && !c.Skip("land") && cover.Follow(change)) c.Res(cover.resource, cover.d); c.Note("ground reshaped" + (clipped > 0 ? $" (some places reached the {(change.tiles.Values.Any(t => t.Any(v => v < 0)) ? "lowest or " : "")}highest ground this map allows)" : ""));
        var foot = new Footing(c.scene, c.folder, new HeightTree(was), new HeightTree(tree.d), c.Placed); if (!c.Skip("routes")) Routes(c, home, foot); var things = new GroundFollow(c, foot); things.Run(); if (c.scene.bare && !c.Skip("room")) Room(c, home);
        if (c.Skip("hidden")) { var head = c.Changed(res.Name) ?? throw new Exception("The ground did not change."); foreach (int at in new[] { 5, 9 }) { float f = BitConverter.ToSingle(head, at); if (f != (at == 5 ? 2 : 5)) throw new Exception("The head of the ground is not the known one."); BitConverter.GetBytes(1f).CopyTo(head, at); } } // for finding out why ground stays blurry: ground that the game takes for hidden is painted as finely as the rest
        if (things.spawns > 0) c.Note($"{things.spawns} spawn point{(things.spawns == 1 ? "" : "s")} moved with the ground"); if (things.posts > 0) c.Note($"{things.posts} command post{(things.posts == 1 ? "" : "s")} and goals moved with the ground"); if (things.old > 0) c.Note($"{things.old} unseen leftovers of the old buildings removed"); if (things.others > 0) c.Note($"{things.others} areas, effects and other things without a model moved with the ground");
    }

    // Maps whose bottom layer is a picture for hills far away, and the layer that shows the same thing close up.
    static readonly Dictionary<string, int> Near = new Dictionary<string, int> { ["takodana_01"] = 11 }; // grass, with tufts of grass that the game puts there by itself

    // The game paints the ground near the camera into one big picture, piece by piece, and the map says how big it is: 4096 on most maps, 2048 on ten.
    // On empty land nothing hides the ground, so more pieces may be seen at once than fit into the small one. It did not cure the blurry desert in the game (test 18), so that has another cause.
    // This is one number per map: Kashyyyk_01 and Kashyyyk_02 have the same ground with 4096 and 2048.
    static void Room(ExportContext c, string home)
    {
        const int at = 117, small = 2048, big = 4096; var res = Am.EnumerateRes((uint)ResourceType.VisualTerrain).FirstOrDefault(r => r.Name.ToLower().StartsWith(home)); if (res == null) return; var d = (byte[])Game.ReadAll(Am.GetRes(res)).Clone();
        if (d.Length < 215 || BitConverter.ToInt32(d, at) != small || BitConverter.ToInt32(d, at + 4) != small || Enumerable.Range(0, 10).Any(i => BitConverter.ToInt32(d, 125 + 4 * i) != 1)) return;
        BitConverter.GetBytes(big).CopyTo(d, at); BitConverter.GetBytes(big).CopyTo(d, at + 4); c.Res(res.Name, d); c.Note("more room for sharp ground");
    }

    // New land keeps only the bottom layer of the paint and soft colours: rock and dry rivers belong to the old land.
    static byte[] Repaint(ExportContext c, string name, HeightTree tree, GroundChange change)
    {
        var land = new NewLand(change); GroundPaint paint; var sets = Am.GetResEntry(name.Replace(".streamingtree", ".layercombinations")); int known = sets == null ? -1 : BitConverter.ToInt32(Game.ReadAll(Am.GetRes(sets)), 8); // how many combinations of layers have a shader
        try { paint = new GroundPaint(tree.d, tree.End); } catch (Exception e) when (!(e is OutOfMemoryException)) { c.Note("the ground keeps its old paint: " + e.Message); return tree.d; }
        int near = Near.TryGetValue(c.scene.level.Split('/').Last().ToLower(), out int l) && !c.Skip("near") ? l : 0; var clean = paint.Clear(land, known, near); if (clean == null && near > 0) { near = 0; clean = new GroundPaint(tree.d, tree.End).Clear(land, known); } byte[] file = clean == null ? tree.d : clean.file; if (clean == null) c.Note("the ground keeps its old paint, because this map can't show its bottom layer alone"); else GroundPaint.Check(tree.d, file, tree.End, land, known, near); if (near > 0) c.Note($"grass that is made to be seen up close on {100.0 * clean.covered / Math.Max(1, clean.cleared + clean.kept):0}% of the new land");
        int colours = new GroundPaint(file, tree.End).End; var soft = (byte[])file.Clone(); GroundColour tone; try { tone = new GroundColour(soft, colours); } catch (Exception e) when (!(e is OutOfMemoryException)) { c.Note("the ground keeps its old colours: " + e.Message); return file; }
        tone.Soften(land); GroundColour.Check(file, soft, colours, land); if (clean != null) c.Note("old paint removed from the new land" + (clean.kept > 0 ? $" ({Math.Max(1, (int)Math.Round(100.0 * clean.kept / (clean.kept + clean.cleared)))}% of it had to stay, mostly at the edge)" : "")); return soft;
    }

    // The ways computer players walk and drive. A file can only be replaced by one of the same size, which it is, because just heights change.
    static void Routes(ExportContext c, string home, Footing foot)
    {
        int areas = 0; foreach (var e in Am.EnumerateEbx("PathfindingBlobAsset").Where(e => e.Name.ToLower().StartsWith(home)))
        {
            dynamic blob = ((dynamic)Am.GetEbx(e, true).RootObject).Blob; Guid id = blob.BlobId; var chunk = Am.GetChunkEntry(id) ?? throw new Exception("The routes of computer players are missing from the game."); var was = Game.ReadAll(Am.GetChunk(chunk)); if (was.Length != (long)blob.BlobSize) throw new Exception("The routes of computer players on this map are stored in a way the editor does not know.");
            var mesh = new NavMesh((byte[])was.Clone()); int n = mesh.Follow(foot.Stand); if (n == 0) continue; NavMesh.Check(new NavMesh(was), new NavMesh((byte[])mesh.d.Clone())); c.Chunk(id, mesh.d); areas += n;
        }
        if (areas > 0) c.Note("the routes of computer players follow the ground");
    }

    // Where play happens, so the editor can warn or help: [x, y, z, kind], kind 0 = players start here, 1 = command post or goal, 2 = vehicles start here.
    public static List<double[]> Spots(ImportContext c)
    {
        var all = new List<double[]>(); var seen = new Dictionary<(int, int, int, int), List<double[]>>();
        foreach (var layer in c.scene.layers.GroupBy(l => l.file).Select(g => g.First()))
        {
            var world = new Mat(layer.matrix); foreach (object o in Game.Load(layer.file).Objects)
            {
                string type = o.GetType().Name, name = Game.Has(o, "Blueprint") ? ((EbxAssetEntry)Game.Target(((dynamic)o).Blueprint))?.Name.Split('/').Last() ?? "" : "", field = Game.Has(o, "BlueprintTransform") ? "BlueprintTransform" : "Transform"; if (!Game.Has(o, field)) continue;
                int kind = Regex.IsMatch(type + name, "VehicleSpawn|MountSpawn", RegexOptions.IgnoreCase) ? 2 : Regex.IsMatch(name, "CapturePoint|CommandPost|Objective|_Interact_PlanetaryBattle", RegexOptions.IgnoreCase) && !Regex.IsMatch(name, "_Props_|Marker", RegexOptions.IgnoreCase) ? 1 : type == "AlternateSpawnEntityData" ? 0 : -1; if (kind < 0) continue;
                var at = Mat.From(o.GetType().GetProperty(field).GetValue(o)).Then(world).V; if (at[9] == 0 && at[11] == 0) continue; var p = new[] { Math.Round(at[9], 1), Math.Round(at[10], 1), Math.Round(at[11], 1), kind };
                int x = (int)Math.Floor(p[0] / 3), y = (int)Math.Floor(p[1] / 3), z = (int)Math.Floor(p[2] / 3); bool near = false; for (int k = 0; k < 27 && !near; k++) near = seen.TryGetValue((x + k % 3 - 1, y + k / 3 % 3 - 1, z + k / 9 - 1, kind), out var l) && l.Any(q => (q[0] - p[0]) * (q[0] - p[0]) + (q[1] - p[1]) * (q[1] - p[1]) + (q[2] - p[2]) * (q[2] - p[2]) < 9);
                if (near) continue; if (!seen.TryGetValue((x, y, z, kind), out var here)) seen[(x, y, z, kind)] = here = new List<double[]>(); here.Add(p); all.Add(p);
            }
        }
        return all;
    }

    // Reads the result again: every sample must be where the change puts it, everything else untouched, and every low/high value must still hold.
    static void Check(HeightTree a, HeightTree b, GroundChange change)
    {
        var bad = new Exception("The ground could not be changed safely, so no mod was made."); if (a.nodes.Count != b.nodes.Count) throw bad; double unit = 65535.0 / a.tall;
        for (int i = 0; i < a.nodes.Count; i++)
        {
            var n = a.nodes[i]; var m = b.nodes[i]; if (n.data != m.data || n.x0 != m.x0 || n.z1 != m.z1) throw bad; if (n.data < 0) continue; float step = a.Step(n); if (b.Above(m) > a.Above(n) || a.Held(n).Zip(b.Held(m), (was, now) => was && !now).Any(lost => lost)) throw bad;
            for (int z = 0; z < a.side; z++) for (int x = 0; x < a.side; x++)
            {
                int v = a.Sample(n, x, z), w = b.Sample(m, x, z); double by = v == 0 ? 0 : change.At(n.x0 + (x - a.edge) * (double)step, n.z0 + (z - a.edge) * (double)step) * unit, want = v == 0 ? 0 : Math.Max(1, Math.Min(65535, v + by));
                if (by == 0 ? v != w : Math.Abs(w - want) > 0.51) throw bad; bool inside = x >= a.edge && z >= a.edge && x < a.side - a.edge && z < a.side - a.edge; float y = w / 65535f * a.tall;
                if (w != v && inside && (y < m.y0 - 0.05f || y > m.y1 + 0.05f)) throw bad;
            }
        }
    }
}
