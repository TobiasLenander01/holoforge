// How far players may go before the game tells them to return to the battle.
// The game's CombatArea objects name one outline for each team, for people on foot, vehicles and aircraft, and there is one such object for each stage of a mode.
// The outlines lie in a file of the level. Which of its many shapes are boundaries is only known by following the links from there to a CombatArea.
using System;
using System.Collections.Generic;
using System.Linq;
using FrostySdk;
using FrostySdk.IO;
using FrostySdk.Ebx;
using FrostySdk.Managers;
using Newtonsoft.Json.Linq;

sealed class BoundaryFeature : Feature
{
    public override string Key => "boundary";
    static AssetManager Am => Game.Am;
    const int Fewest = 3, Most = 200; // the game's own outlines have 4 to 195 corners, are closed, and never cross themselves
    static readonly Dictionary<uint, (int team, string who)> Fields = new[] { ("", 1), ("Team2", 2) }.SelectMany(t => new[] { ("Soldier", "foot"), ("Vehicles", "vehicles"), ("AirVehicles", "air") }.Select(w => (Hash("Geometry" + w.Item1 + t.Item1), (t.Item2, w.Item2)))).ToDictionary(x => x.Item1, x => x.Item2);
    static uint Hash(string s) { uint h = 5381; foreach (char c in s) h = h * 33 ^ c; return h; }

    sealed class Outline { public string file, mode; public int index; public object shape; public List<(string area, int order, int team, string who)> uses = new List<(string, int, int, string)>(); }

    // ---- Following the links ----

    readonly Dictionary<Guid, EbxAsset> open = new Dictionary<Guid, EbxAsset>();
    EbxAsset Load(Guid file) { if (!open.TryGetValue(file, out var a)) { var e = Am.GetEbxEntry(file); open[file] = a = e == null ? null : Am.GetEbx(e, true); } return a; }
    static IEnumerable<dynamic> Links(EbxAsset a) { object root = a?.RootObject; if (root == null || !Game.Has(root, "LinkConnections")) yield break; foreach (dynamic l in ((dynamic)root).LinkConnections) yield return l; }
    static uint Field(object link, string name) { dynamic l = link; return Convert.ToUInt32((name == "Source" ? l.SourceField : l.TargetField).ToString().Replace("0x", ""), 16); }
    object Find(PointerRef p, out EbxAsset file) { file = null; if (p.Type == PointerRefType.Internal) return p.Internal; if (p.Type != PointerRefType.External) return null; file = Load(p.External.FileGuid); return file?.Objects.FirstOrDefault(o => ((AssetClassGuid)((dynamic)o).GetInstanceGuid()).ExportedGuid == p.External.ClassGuid); }

    // From one end of a link to every CombatArea that it reaches, through the blueprints in between.
    IEnumerable<(string area, int order, int team, string who)> Areas(EbxAsset file, object link, string way, int order, int depth)
    {
        PointerRef p = ((dynamic)link).Source; uint field = Field(link, "Source"); object o = Find(p, out var other); if (o == null || depth > 7) yield break; string me = way + "/" + (other ?? file).FileGuid + ((AssetClassGuid)((dynamic)o).GetInstanceGuid());
        if (o.GetType().Name == "CombatAreaEntityData") { if (Fields.TryGetValue(field, out var f)) yield return (me, order, f.team, f.who); yield break; }
        if (!Game.Has(o, "Blueprint")) yield break; PointerRef b = ((dynamic)o).Blueprint; var inner = b.Type == PointerRefType.External ? Load(b.External.FileGuid) : null; if (inner == null) yield break;
        int n = 0; foreach (object l in Links(inner)) { n++; PointerRef t = ((dynamic)l).Target; if (t.Type == PointerRefType.Internal && t.Internal.GetType().Name == "InterfaceDescriptorData" && Field(l, "Target") == field) foreach (var a in Areas(inner, l, me, order * 10000 + n, depth + 1)) yield return a; }
    }

    List<Outline> Read(IEnumerable<LayerInfo> layers)
    {
        var all = new Dictionary<(string, int), Outline>();
        foreach (var layer in layers.GroupBy(l => l.file).Select(g => g.First()))
        {
            var entry = Am.GetEbxEntry(layer.file); if (entry == null) continue; var file = Load(entry.Guid);
            foreach (object l in Links(file))
            {
                PointerRef t = ((dynamic)l).Target; object o = Find(t, out var other); if (o == null || o.GetType().Name != "VolumeVectorShapeData") continue; var uses = Areas(file, l, "", 0, 0).ToList(); if (uses.Count == 0) continue;
                var home = other ?? file; string name = Am.GetEbxEntry(home.FileGuid).Name; int index = home.Objects.ToList().FindIndex(x => ReferenceEquals(x, o));
                if (!all.TryGetValue((name, index), out var line)) all[(name, index)] = line = new Outline { file = name, index = index, shape = o, mode = layer.group }; line.uses.AddRange(uses);
            }
        }
        return all.Values.ToList();
    }

    public override object Import(ImportContext c)
    {
        open.Clear(); var all = Read(c.scene.layers); if (all.Count == 0) return null;
        // Stages are counted in the order the mode lists them, for each team.
        var stage = new Dictionary<(string, int, string), int>(); foreach (var g in all.SelectMany(o => o.uses.Select(u => (o.mode, u))).GroupBy(x => (x.mode, x.u.team))) { int n = 0; foreach (var a in g.OrderBy(x => x.u.order).Select(x => x.u.area).Distinct()) stage[(g.Key.mode, g.Key.team, a)] = ++n; }
        var outlines = all.Select(o =>
        {
            var p = ((IEnumerable<object>)Corners(o.shape)).Select(v => { dynamic q = v; return new[] { Math.Round((double)q.x, 2), Math.Round((double)q.z, 2) }; }).ToList();
            return new { id = Id(o.file, o.index), o.mode, uses = o.uses.Select(u => new { stage = stage[(o.mode, u.team, u.area)], u.team, u.who }).Distinct().OrderBy(u => u.stage).ThenBy(u => u.team).ToList(), points = p };
        }).OrderBy(o => o.mode).ThenBy(o => o.uses[0].stage).ThenBy(o => o.uses[0].team).ToList();
        open.Clear(); var modes = new HashSet<string>(outlines.Select(o => o.mode));
        return new { outlines, starts = modes.ToDictionary(m => m, m => GroundFeature.Spots(c, l => l.group == m).Select(s => new[] { s[0], s[2], s[3] }).ToList()) };
    }
    static IEnumerable<object> Corners(object shape) { foreach (object p in ((dynamic)shape).Points) yield return p; }
    static string Id(string file, int index) => file.Split('/').Last() + "#" + index;

    // ---- Changes ----

    // edits: { outlines: { "Mode9_OOBTeam1#2": [[x, z], ...] } }
    public override void Export(ExportContext c, JToken edits)
    {
        if (!(edits["outlines"] is JObject wanted) || wanted.Count == 0) return; open.Clear(); var all = Read(c.scene.layers).ToDictionary(o => Id(o.file, o.index)); open.Clear(); int changed = 0;
        foreach (var e in wanted)
        {
            if (!all.TryGetValue(e.Key, out var line)) throw new Exception("This map has no boundary called " + e.Key + ".");
            var to = ((JArray)e.Value).Select(p => ((float)p[0], (float)p[1])).ToList(); string wrong = Wrong(to); if (wrong != null) throw new Exception($"The boundary {e.Key} {wrong}.");
            var asset = c.Open(line.file); dynamic shape = asset.Objects.ElementAt(line.index); var was = ((IEnumerable<object>)Corners((object)shape)).Select(v => { dynamic q = v; return ((float)q.x, (float)q.y, (float)q.z); }).ToList();
            object sample = ((IEnumerable<object>)Corners((object)shape)).First(); shape.Points.Clear();
            foreach (var (x, z) in to)
            {
                dynamic v = Activator.CreateInstance(sample.GetType()); v.x = x; v.z = z; v.y = was.OrderBy(w => (w.Item1 - x) * (w.Item1 - x) + (w.Item3 - z) * (w.Item3 - z)).First().Item2; shape.Points.Add(v);
            }
            c.Allow(line.file, line.index + ".Points"); changed++;
        }
        c.Note($"{changed} boundar{(changed == 1 ? "y" : "ies")} changed");
    }

    // What every outline of the game keeps to. Null when it is all right.
    public static string Wrong(List<(float x, float z)> p)
    {
        int n = p.Count; if (n < Fewest || n > Most) return $"needs {Fewest} to {Most} corners"; if (p.Any(q => float.IsNaN(q.x) || float.IsNaN(q.z) || Math.Abs(q.x) > 20000 || Math.Abs(q.z) > 20000)) return "is too far away";
        double area = 0; for (int i = 0; i < n; i++) { var a = p[i]; var b = p[(i + 1) % n]; area += (double)a.x * b.z - (double)b.x * a.z; }
        double Side((float x, float z) a, (float x, float z) b, (float x, float z) q) => ((double)b.x - a.x) * ((double)q.z - a.z) - ((double)b.z - a.z) * ((double)q.x - a.x);
        for (int i = 0; i < n; i++) for (int k = i + 2; k < n; k++) { if (i == 0 && k == n - 1) continue; var a = p[i]; var b = p[(i + 1) % n]; var u = p[k]; var v = p[(k + 1) % n]; if (Side(a, b, u) * Side(a, b, v) < 0 && Side(u, v, a) * Side(u, v, b) < 0) return "crosses itself"; }
        return Math.Abs(area) / 2 < 50 ? "is too small" : null;
    }
}
