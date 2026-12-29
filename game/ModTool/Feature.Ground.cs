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
        string file = (string)edits["file"]; if (file == null) return;
        var change = GroundChange.Read(File.ReadAllBytes(c.UserFile(file))); if (change.tiles.Count == 0) return;
        string home = c.scene.level.Substring(0, c.scene.level.LastIndexOf('/') + 1).ToLower();
        var res = Resource(home) ?? throw new Exception("This map has no ground that can be changed.");
        var was = Game.ReadAll(Am.GetRes(res)); if (c.scene.bare && !c.Skip("land")) { var land = new HeightTree(was); land.Close(); land.Even(); } // as the editor showed it
        var tree = new HeightTree((byte[])was.Clone()); int clipped = c.Skip("land") ? 0 : tree.Apply(change); if (!c.Skip("land") && was.SequenceEqual(tree.d)) return;
        if (!c.Skip("land")) Check(new HeightTree(was), new HeightTree(tree.d), change);
        byte[] treeBytes = tree.d;
        PaintPlan paintPlan = null;
        if (Painted(c, edits["paint"] as JObject)) paintPlan = Plan(c, res.Name, edits["paint"] as JObject);
        var meshBounds = c.scene.bare && !c.Skip("land") && !c.Skip("mesh") ? GroundMesh.ComputeCoverage(c, tree, change) : null; // maps of the game keep their painted ground, which is sharp there
        if (meshBounds != null) tree.MaximizeDetail(meshBounds.Contains);
        if (!c.Skip("land")) { treeBytes = c.scene.bare && !c.Skip("paint") ? Repaint(c, res.Name, tree, change, edits["paint"] as JObject) : tree.d; c.Res(res.Name, treeBytes); }
        var cover = GroundCover.Open(c); if (cover != null && !c.Skip("land")) { bool covChanged = c.scene.bare ? cover.HideOld() : cover.Follow(change); if (covChanged) c.Res(cover.resource, cover.d); }
        c.Note("ground reshaped" + (clipped > 0 ? $" (some places reached the {(change.tiles.Values.Any(t => t.Any(v => v < 0)) ? "lowest or " : "")}highest ground this map allows)" : ""));
        var foot = new Footing(c.scene, c.folder, new HeightTree(was), new HeightTree(c.Skip("land") ? was : treeBytes), c.Placed); if (!c.Skip("routes")) Routes(c, home, foot); var things = new GroundFollow(c, foot); things.Run(); if (c.scene.bare && !c.Skip("room")) Room(c, home); if (paintPlan != null) Plants(c, home, edits["paint"] as JObject);
        if (c.scene.bare) { SurfaceBiome.DisableTerrainOccluder(c, home); SurfaceBiome.ClearCloudShadows(c, home); }
        if (meshBounds != null) { GroundMesh.Build(c, home, new HeightTree(treeBytes), change, paintPlan, edits["paint"] as JObject, meshBounds); c.MeshGround = true; if (!c.Skip("groundshadow")) SurfaceBiome.OwnSuns(c, home, LightFeature.Skies(c)); }
        if (c.Skip("hidden")) { var head = c.Changed(res.Name); if (head != null) { foreach (int at in new[] { 5, 9 }) { float f = BitConverter.ToSingle(head, at); if (f != (at == 5 ? 2 : 5)) throw new Exception("The head of the ground is not the known one."); BitConverter.GetBytes(1f).CopyTo(head, at); } } } // ground that the game takes for hidden is painted as finely as the rest
        if (things.spawns > 0) c.Note($"{things.spawns} spawn point{(things.spawns == 1 ? "" : "s")} moved with the ground"); if (things.posts > 0) c.Note($"{things.posts} command post{(things.posts == 1 ? "" : "s")} and goals moved with the ground"); if (things.old > 0) c.Note($"{things.old} unseen leftovers of the old buildings removed"); if (things.others > 0) c.Note($"{things.others} areas, effects and other things without a model moved with the ground");
    }

    // Maps whose bottom layer is a picture for hills far away, and the layer that shows crisp grass up close.
    internal static readonly Dictionary<string, int> Near = new Dictionary<string, int> { ["takodana_01"] = 11 };

    // What a painted ground is made of: the layer below everything, those of the two channels (snow, rock), and their colours in the big colour picture.
    // Kashyyyk_02: 2 is near grass with tufts, 5 sand with waves (its pictures are replaced by snow ones), 16 cliffs seen from far away.
    static readonly Dictionary<string, (int bottom, int[] tops, float[][] colours)> Painting = new Dictionary<string, (int, int[], float[][])> { ["kashyyyk_02"] = (2, new[] { 5, 16 }, new[] { new[] { 92f, 104, 70 }, new[] { 204f, 207, 212 }, new[] { 114f, 113, 112 } }) };
    static bool Painted(ExportContext c, JObject paint) => c.scene.bare && (string)paint?["file"] != null && !c.Skip("land") && !c.Skip("paint");

    static PaintPlan Plan(ExportContext c, string name, JObject paint)
    {
        var mask = new PaintMask(File.ReadAllBytes(c.UserFile((string)paint["file"]))); bool usual = Painting.TryGetValue(c.scene.level.Split('/').Last().ToLower(), out var way); int? bottom = (int?)paint["base"]; var tops = paint["layers"]?.ToObject<int[]>(); var colours = paint["colours"]?.ToObject<float[][]>();
        if (!usual && tops == null) throw new Exception("This map has no usual layers for painted ground. Name them in \"base\" and \"layers\"."); var plan = new PaintPlan { mask = mask, bottom = bottom ?? way.bottom, tops = tops ?? way.tops };
        plan.tops = plan.tops.Take(mask.channels).ToArray(); plan.colours = colours ?? way.colours ?? new[] { new[] { 110f, 110, 110 } }; while (plan.colours.Length <= plan.tops.Length) plan.colours = plan.colours.Append(new[] { 110f, 110, 110 }).ToArray();
        if (plan.bottom < 0 || plan.tops.Length == 0 || plan.tops.Any(l => l <= plan.bottom || l > 62) || plan.tops.Distinct().Count() != plan.tops.Length || plan.colours.Any(v => v == null || v.Length != 3 || v.Any(q => !(q >= 0 && q <= 255)))) throw new Exception("The layers of the painted ground are not valid: each has to lie above the base, and a colour is three numbers from 0 to 255."); return plan;
    }

    static byte[] Paint(ExportContext c, string name, HeightTree tree, JObject wanted)
    {
        var plan = Plan(c, name, wanted); var sets = Am.GetResEntry(name.Replace(".streamingtree", ".layercombinations")) ?? throw new Exception("The shaders of this ground are not listed."); var known = PaintPlan.Known(Game.ReadAll(Am.GetRes(sets)));
        if (!plan.Complete(known)) throw new Exception("This map has no shader that shows these layers of the ground together. Choose others."); var full = new GroundPaint(tree.d, tree.End).CoverPainted(plan) ?? throw new Exception("There is too little room for this painted ground.");
        double off = GroundPaint.CheckPainted(tree.d, full.file, tree.End, plan, known); int colours = new GroundPaint(full.file, tree.End).End; var file = (byte[])full.file.Clone(); new GroundColour(file, colours).Paint(plan); double tone = GroundColour.CheckPainted(full.file, file, colours, plan);
        Console.Error.WriteLine($"Painted ground: base {plan.bottom}, layers {string.Join(" ", plan.tops)}, silent {string.Join(" ", plan.silent)}; {full.pictures} of {full.room} pictures, {full.squares} squares, finest {full.finest:0.##} m; finest squares {string.Join(", ", full.sizes.OrderBy(p => p.Key).Select(p => $"{p.Value} x {p.Key:0} m"))}; off by {off:0.00} and colours {tone:0.00} of 255");
        c.Note($"ground painted, as fine as {full.finest:0.##} m"); return file;
    }

    // Small things the game scatters over the layers in use: only grass may stay. "grass" in the project changes how much of it there is.
    static void Plants(ExportContext c, string home, JObject paint)
    {
        const float none = 0.0001f; float? grass = (float?)paint["grass"]; if (grass < 0 || grass > 2) throw new Exception("The amount of grass has to be between 0 and 2."); if (grass < none) grass = none; if (c.Skip("plants")) return;
        var res = Am.EnumerateRes((uint)ResourceType.VisualTerrain).FirstOrDefault(r => r.Name.ToLower().StartsWith(home)); var data = Am.EnumerateEbx("TerrainData").FirstOrDefault(e => e.Name.ToLower().StartsWith(home)); if (res == null || data == null) return;
        var plan = Plan(c, null, paint); var sets = Am.GetResEntry(Resource(home).Name.Replace(".streamingtree", ".layercombinations")); plan.Complete(PaintPlan.Known(Game.ReadAll(Am.GetRes(sets)))); var d = (byte[])(c.Changed(res.Name) ?? Game.ReadAll(Am.GetRes(res))).Clone(); string text = System.Text.Encoding.ASCII.GetString(d);
        var asset = c.Open(data.Name); dynamic root = asset.RootObject; var meshes = Regex.Matches(text, @"[a-z0-9_/\-]{8,}_mesh(?=\0)").Cast<Match>().Where(m => m.Value.Contains("/")).ToList(); int hidden = 0, kept = 0; var rows = new List<(int at, object density, string path, float to)>();
        for (int l = 0; l < root.TerrainLayers.Count; l++)
        {
            if ((plan.Set >> l & 1) == 0) continue; dynamic layer = root.TerrainLayers[l].Internal; if (layer == null || !Game.Has(layer, "MeshScatteringTypes")) continue;
            foreach (var pointer in layer.MeshScatteringTypes)
            {
                dynamic type = pointer.Internal; if (type == null) return; int id = (int)type.Identifier; dynamic density = type.Density; float low = density.Low; if (low != (float)density.Medium || low != (float)density.High || low != (float)density.Ultra) return;
                // In the other file: the name of the model, some settings, then its number and the four amounts.
                var found = new List<(int at, string name)>(); foreach (var m in meshes) for (int at = m.Index + m.Length; at < m.Index + m.Length + 64 && at + 20 <= d.Length; at++) if (BitConverter.ToInt32(d, at) == id && Enumerable.Range(1, 4).All(k => BitConverter.ToSingle(d, at + 4 * k) == low)) found.Add((at + 4, m.Value));
                if (found.Count != 1) { c.Note("the small plants stay as they are, because their list is not the known one"); return; }
                bool good = found[0].name.Contains("grass"); if (good) kept++; else hidden++; if (!good || grass != null) rows.Add((found[0].at, type, c.IndexOf(asset, (object)type) + ".Density", good ? grass.Value : none));
            }
        }
        foreach (var (at, o, path, to) in rows)
        {
            for (int k = 0; k < 4; k++) BitConverter.GetBytes(to).CopyTo(d, at + 4 * k); dynamic type = o; dynamic density = type.Density; density.Low = to; density.Medium = to; density.High = to; density.Ultra = to; type.Density = density; c.Allow(data.Name, path);
        }
        if (rows.Count > 0) c.Res(res.Name, d); if (kept + hidden > 0) c.Note($"{kept} kind{(kept == 1 ? "" : "s")} of grass on the ground, {hidden} other plant{(hidden == 1 ? "" : "s")} hidden");
    }

    // The game paints the ground near the camera into one big picture, piece by piece, and the map says how big it is: 4096 on most maps, 2048 on ten.
    // On empty land nothing hides the ground, so more pieces may be seen at once than fit into the small one.
    static void Room(ExportContext c, string home)
    {
        const int at = 117, small = 2048, big = 4096; var res = Am.EnumerateRes((uint)ResourceType.VisualTerrain).FirstOrDefault(r => r.Name.ToLower().StartsWith(home)); if (res == null) return; var d = (byte[])Game.ReadAll(Am.GetRes(res)).Clone();
        if (d.Length < 215 || BitConverter.ToInt32(d, at) != small || BitConverter.ToInt32(d, at + 4) != small || Enumerable.Range(0, 10).Any(i => BitConverter.ToInt32(d, 125 + 4 * i) != 1)) return;
        BitConverter.GetBytes(big).CopyTo(d, at); BitConverter.GetBytes(big).CopyTo(d, at + 4); c.Res(res.Name, d); c.Note("more room for sharp ground");
    }

    // New land keeps only uniform clean paint and soft colours: rock, dry rivers and grid boundaries belong to the old land.
    static byte[] Repaint(ExportContext c, string name, HeightTree tree, GroundChange change, JObject wanted)
    {
        if (Painted(c, wanted)) return Paint(c, name, tree, wanted);
        GroundPaint paint;
        try { paint = new GroundPaint(tree.d, tree.End); } catch (Exception e) when (!(e is OutOfMemoryException)) { c.Note("the ground keeps its old paint: " + e.Message); return tree.d; }
        var land = new NewLand(change);
        int near = Near.TryGetValue(c.scene.level.Split('/').Last().ToLower(), out int l) && !c.Skip("near") ? l : 0;
        var full = paint.CoverAll(near, soft: near > 0);
        if (full != null)
        {
            GroundPaint.CheckFull(tree.d, full.file, tree.End, near);
            int cAt = new GroundPaint(full.file, tree.End).End;
            var soft = (byte[])full.file.Clone();
            try { var tone = new GroundColour(soft, cAt); tone.Soften(land, c.Fade); GroundColour.Check(full.file, soft, cAt, land, c.Fade); }
            catch (Exception e) when (!(e is OutOfMemoryException)) { c.Note("the ground keeps its old colours: " + e.Message); return full.file; }
            c.Note(near > 0 ? "uniform grass painted across the whole map" : "uniform ground painted across the whole map");
            return soft;
        }
        // Fallback when outer mountain nodes don't carry layer 0 (or cover exceeds picture budget): clear only the reshaped field.
        paint = new GroundPaint(tree.d, tree.End);
        var sets = Am.GetResEntry(name.Replace(".streamingtree", ".layercombinations")); int known = sets == null ? -1 : BitConverter.ToInt32(Game.ReadAll(Am.GetRes(sets)), 8);
        var clean = paint.Clear(land, known, 0); byte[] file = clean == null ? tree.d : clean.file;
        if (clean == null) c.Note("the ground keeps its old paint, because this map can't show its bottom layer alone"); else GroundPaint.Check(tree.d, file, tree.End, land, known, 0);
        int colours = new GroundPaint(file, tree.End).End; var toned = (byte[])file.Clone(); GroundColour tone2; try { tone2 = new GroundColour(toned, colours); } catch (Exception e) when (!(e is OutOfMemoryException)) { c.Note("the ground keeps its old colours: " + e.Message); return file; }
        tone2.Soften(land, c.Fade); GroundColour.Check(file, toned, colours, land, c.Fade); if (clean != null) c.Note("old paint removed from the new land" + (clean.kept > 0 ? $" ({Math.Max(1, (int)Math.Round(100.0 * clean.kept / (clean.kept + clean.cleared)))}% of it had to stay, mostly at the edge)" : "")); return toned;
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
    public static List<double[]> Spots(ImportContext c, Func<LayerInfo, bool> which = null)
    {
        var all = new List<double[]>(); var seen = new Dictionary<(int, int, int, int), List<double[]>>();
        foreach (var layer in c.scene.layers.Where(which ?? (l => true)).GroupBy(l => l.file).Select(g => g.First()))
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
