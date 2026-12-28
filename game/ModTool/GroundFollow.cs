// What has to come along when the ground gets a new shape, besides the ground itself: everything the game modes and computer players use.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FrostySdk.Ebx;
using FrostySdk.IO;
using FrostySdk.Managers;

// Tells what a place stands on, and how far that goes up or down. The editor moves an object with the ground at its middle point,
// when that is within 2 m of the ground. So the floor of a building goes up as much as the building does, not as much as the ground below that floor.
sealed class Footing
{
    const float Near = 2, Cell = 16;
    readonly HeightTree old, now; readonly Scene scene; readonly byte[] meshes; readonly float[] places; readonly Func<int, float[]> placed;
    sealed class Piece { public int mesh, thing; public Mat back; public float x0, z0, x1, z1, low, high; } // one model of an object, and the way from the map to its own coordinates
    readonly Dictionary<(int, int), List<Piece>> cells = new Dictionary<(int, int), List<Piece>>(); readonly Dictionary<int, double?> lifts = new Dictionary<int, double?>();

    // placed: where an object is now, null when it was removed. Without it, objects are taken to be where the editor's rule puts them.
    public Footing(Scene scene, string folder, HeightTree old, HeightTree now, Func<int, float[]> placed = null)
    {
        this.scene = scene; this.old = old; this.now = now; this.placed = placed; meshes = File.ReadAllBytes(Path.Combine(folder, "meshes.bin")); var raw = File.ReadAllBytes(Path.Combine(folder, "transforms.bin")); places = new float[raw.Length / 4]; Buffer.BlockCopy(raw, 0, places, 0, raw.Length);
        for (int i = 0; i < scene.objects.Count; i++)
        {
            var m = Place(i); foreach (var part in scene.items[scene.objects[i][2]].parts)
            {
                var world = part.m == null ? m : new Mat(part.m).Then(m); var box = scene.meshes[part.mesh].box; Mat back; try { back = world.Inverse(); } catch (Exception) { continue; } // flat as paper
                float x0 = float.MaxValue, x1 = float.MinValue, z0 = x0, z1 = x1, low = x0, high = x1; for (int k = 0; k < 8; k++) { var (x, y, z) = world.Point(box[(k & 1) * 3], box[1 + (k >> 1 & 1) * 3], box[2 + (k >> 2) * 3]); x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); z0 = Math.Min(z0, z); z1 = Math.Max(z1, z); low = Math.Min(low, y); high = Math.Max(high, y); }
                if (x1 - x0 > 2000 || z1 - z0 > 2000) continue; var piece = new Piece { mesh = part.mesh, thing = i, back = back, x0 = x0, x1 = x1, z0 = z0, z1 = z1, low = low, high = high }; // bigger is scenery on the horizon
                for (int cx = (int)Math.Floor(x0 / Cell); cx <= x1 / Cell; cx++) for (int cz = (int)Math.Floor(z0 / Cell); cz <= z1 / Cell; cz++) { if (!cells.TryGetValue((cx, cz), out var list)) cells[(cx, cz)] = list = new List<Piece>(); list.Add(piece); }
            }
        }
    }
    Mat Place(int i) { var v = new float[12]; Array.Copy(places, i * 12, v, 0, 12); return new Mat(v); }

    // The ground at a place before the change, and how far it went up there. Null where there is no ground.
    public float? Ground(double x, double z) => old.Height((float)x, (float)z);
    public double Rise(double x, double z) { float? a = old.Height((float)x, (float)z), b = now.Height((float)x, (float)z); return a == null || b == null ? 0 : b.Value - a.Value; }

    // How far an object went up. Null when it is not there any more.
    double? Lift(int i)
    {
        if (lifts.TryGetValue(i, out var v)) return v; var m = Place(i).V;
        if (placed == null) { if (scene.objects[i][0] == 1 && scene.layers[scene.objects[i][1]].locked) return lifts[i] = 0; float? h = Ground(m[9], m[11]); v = h != null && Math.Abs(m[10] - h.Value) < Near ? Rise(m[9], m[11]) : 0; }
        else { var to = placed(i); v = to == null || Math.Abs(to[9] - m[9]) > 1 || Math.Abs(to[11] - m[11]) > 1 ? (double?)null : to[10] - m[10]; }
        return lifts[i] = v;
    }

    // How far something at this place has to go up to stand as it did. Null when nothing is found that it could stand on.
    public double? Up(double x, double y, double z)
    {
        float? h = Ground(x, z); double off = h == null ? double.MaxValue : Math.Abs(y - h.Value); if (off < 0.9) return Rise(x, z);
        Piece on = null; double best = Math.Min(off, 1.5); if (cells.TryGetValue(((int)Math.Floor(x / Cell), (int)Math.Floor(z / Cell)), out var list)) foreach (var p in list) if (y > p.low - best && y < p.high + best) { double d = Surface(p, x, y, z); if (d < best) { best = d; on = p; } }
        if (on == null) return off < Near ? Rise(x, z) : (double?)null;
        double? lift = Lift(on.thing); if (h == null) return lift; double rise = Rise(x, z), ground = rise + h.Value - y; if (lift == null) return ground + 0.3; // what it stood on is gone, so down to the ground
        if (y < h - 1) return lift; // a cave or cellar
        return lift == 0 && off < Near ? rise : Math.Max(lift.Value, ground); // not on a low rock that stays behind in the air, and never under the new ground
    }

    // The same for things that hang or float: a lamp on a wall goes with the building it is in or on, smoke over a field goes with the field. "reach": how high above the ground something still belongs to it. Whatever the new ground would bury comes up to it in any case.
    public double? Hang(double x, double y, double z, double reach) => Up(x, y, z) ?? Inside(x, y, z) ?? Above(x, y, z, reach);
    public double? Above(double x, double y, double z, double reach) { float? h = Ground(x, z); if (h == null || y < h - Near) return null; double rise = Rise(x, z); return y < h + reach ? rise : y < h + rise ? h + rise - y : (double?)null; }

    // Where someone has to be able to stand: never under the new ground.
    public double? Stand(double x, double y, double z) => Up(x, y, z) ?? Above(x, y, z, 0);

    // What the smallest object around this place does.
    public double? Inside(double x, double y, double z)
    {
        double? lift = null; double best = double.MaxValue; const float r = 0.5f; if (cells.TryGetValue(((int)Math.Floor(x / Cell), (int)Math.Floor(z / Cell)), out var list)) foreach (var p in list)
        { if (x < p.x0 - r || x > p.x1 + r || z < p.z0 - r || z > p.z1 + r || y < p.low - r || y > p.high + r) continue; double size = (p.x1 - p.x0 + 1.0) * (p.z1 - p.z0 + 1) * (p.high - p.low + 1); if (size >= best) continue; var l = Lift(p.thing); if (l == null) continue; best = size; lift = l; }
        return lift;
    }

    // Whether a place is in or on something big that the user removed, such as a wreck. Counts only objects of the same game mode, because another mode can still have its own, and no flat ones such as painted shadows.
    public bool Gone(double x, double y, double z, string group)
    {
        const double r = 6; if (placed == null) return false; if (cells.TryGetValue(((int)Math.Floor(x / Cell), (int)Math.Floor(z / Cell)), out var list)) foreach (var p in list)
        { var b = scene.meshes[p.mesh].box; if (p.x1 - p.x0 < 30 && p.z1 - p.z0 < 30 || b[3] - b[0] < 1 || b[4] - b[1] < 1 || b[5] - b[2] < 1 || x < p.x0 || x > p.x1 || z < p.z0 || z > p.z1 || y < p.low - r || y > p.high + r || scene.layers[scene.objects[p.thing][1]].group != group) continue; if (placed(p.thing) == null) return true; }
        return false;
    }

    // How far the nearest surface of a model is above or below a place.
    double Surface(Piece p, double x, double y, double z)
    {
        var info = scene.meshes[p.mesh]; var (ox, oy, oz) = p.back.Point((float)x, (float)y, (float)z); double dx = p.back.V[3], dy = p.back.V[4], dz = p.back.V[5], best = double.MaxValue; // the line through the place, straight up on the map
        double from = -1.5, to = 1.5; for (int k = 0; k < 3; k++) { double o = k == 0 ? ox : k == 1 ? oy : oz, d = k == 0 ? dx : k == 1 ? dy : dz, a = info.box[k], b = info.box[k + 3]; if (Math.Abs(d) < 1e-9) { if (o < a - 0.01 || o > b + 0.01) return best; continue; } double s = (a - o) / d, t = (b - o) / d; from = Math.Max(from, Math.Min(s, t) - 0.01); to = Math.Min(to, Math.Max(s, t) + 0.01); } if (from > to) return best;
        for (int i = 0; i < info.indices; i += 3)
        {
            int a = At(i), b = At(i + 1), c = At(i + 2); double ax = F(a), ay = F(a + 4), az = F(a + 8), ex = F(b) - ax, ey = F(b + 4) - ay, ez = F(b + 8) - az, fx = F(c) - ax, fy = F(c + 4) - ay, fz = F(c + 8) - az;
            double px = dy * fz - dz * fy, py = dz * fx - dx * fz, pz = dx * fy - dy * fx, det = ex * px + ey * py + ez * pz; if (det == 0) continue; double tx = ox - ax, ty = oy - ay, tz = oz - az, u = (tx * px + ty * py + tz * pz) / det; if (u < 0 || u > 1) continue;
            double qx = ty * ez - tz * ey, qy = tz * ex - tx * ez, qz = tx * ey - ty * ex, v = (dx * qx + dy * qy + dz * qz) / det; if (v < 0 || u + v > 1) continue; best = Math.Min(best, Math.Abs((fx * qx + fy * qy + fz * qz) / det));
        }
        return best;
        int At(int i) => info.vertex + 16 * BitConverter.ToInt32(meshes, info.index + 4 * i); float F(int q) => BitConverter.ToSingle(meshes, q);
    }
}

// Moves what the game modes put on the map: spawn points, command posts, volumes, jumps of computer players, cameras, and also effects, lamps and invisible walls.
// All of it is read from the game's own files. What the editor already moved, and what is far from the ground, stays.
sealed class GroundFollow
{
    readonly ExportContext c; readonly Footing foot; readonly HashSet<(string, int)> drawn = new HashSet<(string, int)>(); readonly HashSet<Guid> killers = new HashSet<Guid>(), fires = new HashSet<Guid>(); readonly HashSet<object> killing = new HashSet<object>(new Same());
    string file; Mat world, back; List<object> now; int moved; public int spawns, posts, others, old;
    const float Enough = 0.01f, Room = 2; // smaller moves are left out; how close to the ground a volume has to come to belong to it
    sealed class Same : IEqualityComparer<object> { bool IEqualityComparer<object>.Equals(object a, object b) => ReferenceEquals(a, b); public int GetHashCode(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o); }

    // Objects of the game modes that carry a model as well. The editor usually moves these, but a game without them in the right place can't be played.
    public static readonly Regex Posts = new Regex("CapturePoint|CommandPost|Objective|_Interact_|GameMode_|_Mode[0-9C]|HeroesVersusVillains|TeamDeathmatch|_Strike_", RegexOptions.IgnoreCase), Starts = new Regex("Spawn", RegexOptions.IgnoreCase);
    static readonly Regex still = new Regex("ReflectionVolume|PlanarReflection|LightProbe|ShadowCache|Terrain|StaticModelGroup|Evaluator"), hanging = new Regex("Effect|Light|Decal|Volumetric|Sound|Fog|Emitter");

    // Empty land: what belonged to the old buildings but can't be seen in the editor. Invisible walls, planes that hide what is behind them, the light of lamps, indoor smoke.
    // Only in layers of the map itself and those that all game modes share. What one game mode brings stays, and so do weather and battles far away. Burning wrecks and pillars of smoke go too, also the ones that can be seen from afar.
    static readonly Regex oneMode = new Regex("^(FantasyBattle|Mode|Hero|HvsV|TeamDeath|Planetary|Outro|Lobby|EOR|Skirmish|Cinematic|Dread|Venator)", RegexOptions.IgnoreCase), // the last two are ships in the sky that a mode is played in
        inside = new Regex("indoor|int[eh]rior|god_?ray|steam|smoke|fire|drips|incense|cavern|brokenequipment|electricit", RegexOptions.IgnoreCase), away = new Regex("far|beyon|_bg_", RegexOptions.IgnoreCase), burning = new Regex("wreck|smoke_?(stack|pillar)|burn|fire_?smoke|smoke_?rising", RegexOptions.IgnoreCase), darkVe = new Regex("No_?Sun|Sun_?OFF|Interior|Basement|Underwater", RegexOptions.IgnoreCase); // "interior" is misspelled in some names
    // What shows the old place in every layer, also in those of one game mode: the people who live there, and their boats. Things that blow up go with the vehicles that stood there; the battle in the sky belongs to the modes and stays.
    static readonly Regex locals = new Regex("wookie|catamaran|gungan|ewok|villager|civilian", RegexOptions.IgnoreCase), blast = new Regex("destruct|explo", RegexOptions.IgnoreCase), wreck = new Regex("wreck|burn|smoke|_fire_|damage_?decal|damaged_decal", RegexOptions.IgnoreCase);
    // Leaves that fall from trees. The effect knows from a picture of the whole old map where its trees stood, so on empty land they hang in the open sky, and moving it changes nothing. The game itself switches such effects off with "Excluded" (Naboo).
    static readonly Regex leaves = new Regex("^FX_(Leafs_|Amb_\\w*Leaves)", RegexOptions.IgnoreCase);
    const double Under = 500; bool shared; string group;
    static string EffectOf(object o, string type) => type == "EffectReferenceObjectData" ? NameOf(o) : type == "WSVFXEntityData" ? ((EbxAssetEntry)Game.Target(((dynamic)o).Effect))?.Name.Split('/').Last() ?? "" : "";
    bool Left(object o, string type)
    {
        if (!c.scene.bare) return false; string effect = EffectOf(o, type); if (locals.IsMatch(effect)) return true; if (shared) return Burns(o) || type == "EffectReferenceObjectData" && blast.IsMatch(effect);
        // The fires on a wreck go with the wreck. In a mode that keeps it they stay.
        if (type != "EffectReferenceObjectData" && type != "SpatialPrefabReferenceObjectData" || !wreck.IsMatch(NameOf(o))) return false; var at = Mat.From(((dynamic)o).BlueprintTransform).Then(world); return foot.Gone(at.V[9], at.V[10], at.V[11], group);
    }
    bool Old(object o, string type) => Left(o, type) || shared && !Kills(o) && (type == "OBBCollisionEntityData" || type == "SphereCollisionEntityData" || type.StartsWith("Occluder") || type == "SimpleVolumetricsEntityData" || Regex.IsMatch(type, "^Pbr(Sphere|Spot|Rectangular|Tube)LightEntityData$") || type == "VisualEnvironmentReferenceObjectData" && darkVe.IsMatch(NameOf(o)) || type == "EffectReferenceObjectData" && (leaves.IsMatch(NameOf(o)) || burning.IsMatch(NameOf(o)) || inside.IsMatch(NameOf(o)) && !away.IsMatch(NameOf(o))));

    public GroundFollow(ExportContext c, Footing foot) { this.c = c; this.foot = foot; }

    public void Run()
    {
        var files = c.scene.layers.GroupBy(l => l.file).Select(g => (layer: g.First(), asset: Game.Load(g.Key))).ToList(); var layers = files.Select(f => f.layer.file).ToList();
        foreach (var o in c.scene.objects) { var item = c.scene.items[o[2]]; if (o[0] == 0 && item.parts.Count > 0 && !Posts.IsMatch(item.name) && !Starts.IsMatch(item.name)) drawn.Add((c.scene.layers[o[1]].file, o[3])); }
        string home = c.scene.level.Substring(0, c.scene.level.LastIndexOf('/') + 1); foreach (var a in files.Select(f => f.asset).Concat(Game.Am.EnumerateEbx("SubWorldData").Concat(Game.Am.EnumerateEbx("LevelData")).Where(e => e.Name.StartsWith(home, StringComparison.OrdinalIgnoreCase) && !layers.Contains(e.Name, StringComparer.OrdinalIgnoreCase)).Select(e => Game.Load(e.Name)))) Marked(a);
        foreach (var (layer, asset) in files)
        {
            file = layer.file; group = layer.group; shared = c.scene.bare && !oneMode.IsMatch(group ?? ""); world = new Mat(layer.matrix); back = world.Inverse(); now = null; int i = -1; var objects = asset.Objects.ToList(); foreach (object o in objects) { i++; moved = 0; if (c.scene.bare && !c.Skip("old")) { Calm(o, i); if (moved > 0) { old++; continue; } } if (Old(o, o.GetType().Name)) { if (!c.Skip("old")) Bury(o, i); if (moved > 0) old++; continue; } if (c.Skip("things")) continue; One(o, i); if (moved == 0) continue; string t = o.GetType().Name; if (Starts.IsMatch(t) && !t.Contains("Shape") || Starts.IsMatch(NameOf(o))) spawns++; else if (Posts.IsMatch(NameOf(o))) posts++; else others++; } if (!c.Skip("things")) Tracks(objects);
        }
    }

    static string NameOf(object o) => Game.Has(o, "Blueprint") ? ((EbxAssetEntry)Game.Target(((dynamic)o).Blueprint))?.Name.Split('/').Last() ?? "" : "";

    // Volumes that kill whoever falls into them, and places where a fire of the old land hurts. The game modes tell which they are, by a connection to a "kill" or "fire damage" part.
    void Marked(EbxAsset asset)
    {
        object root = asset.RootObject; if (!Game.Has(root, "LinkConnections")) return;
        foreach (dynamic l in ((dynamic)root).LinkConnections) { PointerRef a = l.Source, b = l.Target; Find(a, b); Find(b, a); }
        void Find(PointerRef from, PointerRef to)
        {
            if (from.Type == PointerRefType.Null || to.Type == PointerRefType.Null) return; object o = from.Type == PointerRefType.Internal ? from.Internal : Outside(from); if (o == null) return; string name = NameOf(o);
            var set = name.IndexOf("PF_Kill", StringComparison.OrdinalIgnoreCase) >= 0 ? killers : fire.IsMatch(name) ? fires : null; set?.Add(to.Type == PointerRefType.Internal ? (Guid)((dynamic)to.Internal).GetInstanceGuid().ExportedGuid : to.External.ClassGuid);
        }
    }
    static readonly Regex fire = new Regex("^PF_Fire_?(DMG|Damage)", RegexOptions.IgnoreCase); bool Burns(object o) { if (fires.Count == 0 || Kills(o)) return false; string type = o.GetType().Name; return Regex.IsMatch(type, "^(Sphere|OBB|Capsule|Cylinder)Data$|^Volume.*ShapeData$") && fires.Contains((Guid)((dynamic)o).GetInstanceGuid().ExportedGuid); }
    readonly Dictionary<Guid, Dictionary<Guid, object>> outside = new Dictionary<Guid, Dictionary<Guid, object>>();
    object Outside(PointerRef p)
    {
        if (!outside.TryGetValue(p.External.FileGuid, out var all)) { outside[p.External.FileGuid] = all = new Dictionary<Guid, object>(); var e = Game.Am.GetEbxEntry(p.External.FileGuid); if (e != null) foreach (dynamic o in Game.Load(e.Name).Objects) if (Game.Has((object)o, "Blueprint")) all[(Guid)o.GetInstanceGuid().ExportedGuid] = o; }
        return all.TryGetValue(p.External.ClassGuid, out var found) ? found : null;
    }

    // The object as it will be in the mod. Opened only when there is something to change, because every opened file goes into the mod.
    dynamic Mine(int i) { if (now == null) now = c.Open(file).Objects.ToList(); return now[i]; }
    void Done(int i, string field) { c.Allow(file, i + "." + field); moved++; }

    // Far below the ground, like objects that the user removes. Nothing that refers to it breaks.
    void Bury(object o, int i)
    {
        if (o.GetType().Name == "VisualEnvironmentReferenceObjectData" && Game.Has(o, "Excluded"))
        {
            dynamic mine = Mine(i); if (!(bool)mine.Excluded) { mine.Excluded = true; Done(i, "Excluded"); }
            return;
        }
        if (o.GetType().Name == "EffectReferenceObjectData" && leaves.IsMatch(NameOf(o))) { dynamic mine = Mine(i); if (!(bool)mine.Excluded) { mine.Excluded = true; Done(i, "Excluded"); } return; }
        if (o.GetType().Name.StartsWith("Occluder") && Game.Has(o, "Visible"))
        {
            dynamic mine = Mine(i); if ((bool)mine.Visible) { mine.Visible = false; Done(i, "Visible"); }
        }
        string field = Game.Has(o, "BlueprintTransform") ? "BlueprintTransform" : Game.Has(o, "RawTransformEffectLocation") ? "RawTransformEffectLocation" : "Transform"; if (Game.Has(o, field)) Move(i, field, Mat.From(o.GetType().GetProperty(field).GetValue(o)).Then(world), -Under);
        if (Game.Has(o, "Position") && Game.Has(o, "Radius") && (o.GetType().Name == "SphereCollisionEntityData" || Burns(o))) { dynamic mine = Mine(i), p = mine.Position; Lift(p, -Under); mine.Position = p; Done(i, "Position"); }
        if (Game.Has(o, "Points") && Burns(o)) { dynamic mine = Mine(i); for (int k = 0; k < mine.Points.Count; k++) { dynamic v = mine.Points[k]; Lift(v, -Under); mine.Points[k] = v; } Done(i, "Points"); }
    }

    // The sounds of the old place: calls of the people who lived there, and the words at the start of a battle, which name the planet.
    void Calm(object o, int i)
    {
        if (Game.Has(o, "BigWorld"))
        {
            PointerRef now = ((dynamic)o).BigWorld; var from = now.Type == PointerRefType.External ? Am.GetEbxEntry(now.External.FileGuid) : null; if (from == null) return;
            if (!calm.TryGetValue(from.Name, out var made))
            {
                // Other maps use the same list of sounds, so this one gets a list of its own.
                made = null; string name = $"Custom/Levels/{(string.IsNullOrWhiteSpace(c.scene.name) ? "Bare" : c.scene.name)}/Sound/{from.Name.Split('/').Last()}"; var copy = ModelAssets.Copy(from, name); var list = (List<PointerRef>)((dynamic)copy.RootObject).Settings; int all = list.Count;
                list.RemoveAll(p => p.Type == PointerRefType.Internal && Game.Has(p.Internal, "Sound") && locals.IsMatch(((EbxAssetEntry)Game.Target(((dynamic)p.Internal).Sound))?.Name.Split('/').Last() ?? ""));
                if (list.Count < all && list.Count > 0) { if (Am.GetEbxEntry(name) != null) throw new Exception("A new file has the same name as an existing one: " + name); copy.Update(); Am.AddEbx(name, copy, Am.GetEbxEntry(file).Bundles.ToArray()); c.AddedEbx(name); made = copy; }
                calm[from.Name] = made;
            }
            if (made == null) return; dynamic mine = Mine(i); mine.BigWorld = ModelAssets.To(made); c.Open(file).AddDependency(made.FileGuid); Done(i, "BigWorld");
        }
        else if (o.GetType().Name == "VoiceOverEventEntityData" && ((dynamic)o).VoEvent is PointerRef e && e.Type == PointerRefType.External)
        {
            var entry = Am.GetEbxEntry(e.External.FileGuid); object said = entry == null ? null : Game.Load(entry.Name).Objects.FirstOrDefault(x => (Guid)((dynamic)x).GetInstanceGuid().ExportedGuid == e.External.ClassGuid);
            if (said == null || !Game.Has(said, "Name") || !Regex.IsMatch(((dynamic)said).Name.ToString(), "_Cinematic(_[A-Za-z0-9]+)?_Intro$")) return; dynamic mine = Mine(i); mine.TriggerDelay = 86400f; Done(i, "TriggerDelay"); // a day later, so never; nothing waits for it
        }
    }
    static AssetManager Am => Game.Am; readonly Dictionary<string, EbxAsset> calm = new Dictionary<string, EbxAsset>(StringComparer.OrdinalIgnoreCase);

    void One(object o, int i)
    {
        string type = o.GetType().Name; if (still.IsMatch(type) || drawn.Contains((file, i))) return; bool has(string f) => Game.Has(o, f);
        if (type == "GroundHeightEntityData") { Coarse(o, i); return; }
        if (type.EndsWith("ShapeData") && has("Points")) { Shape(o, i); return; }
        string field = has("BlueprintTransform") ? "BlueprintTransform" : has("Transform") ? "Transform" : null; if (field == null && !(has("Position") && has("Radius"))) return;
        if (field == null) { Ball(o, i); return; }
        var at = Mat.From(o.GetType().GetProperty(field).GetValue(o)).Then(world); double x = at.V[9], y = at.V[10], z = at.V[11]; if (x == 0 && z == 0) return; // no place of its own
        if (type == "BattleAIPathLinkEntityData") { if (!c.Skip("links")) Jump(o, i, at); } else if (has("HalfExtents")) Box(o, i, at);
        else if (type.StartsWith("Occluder")) { double? lift = foot.Hang(x, y, z, 15), low = Lowest(at); if (lift != null) Move(i, field, at, low == null ? lift.Value : Math.Min(lift.Value, low.Value)); } // hides what is behind it, so it must not come out of the ground or a wall
        else if (type.StartsWith("Camera") || type.EndsWith("LocatorEntityData")) Move(i, field, at, foot.Up(x, y, z) ?? foot.Above(x, y, z, 60) ?? 0);
        else if (hanging.IsMatch(type)) Move(i, field, at, foot.Hang(x, y, z, 15) ?? 0); else if (has("Radius") && has("Position")) Ball(o, i);
        else if (Starts.IsMatch(type) || Starts.IsMatch(NameOf(o)) || Posts.IsMatch(NameOf(o))) Move(i, field, at, foot.Up(x, y, z) ?? foot.Above(x, y, z, 10) ?? 0); // the middle of a big walker is some metres above its feet
        else Move(i, field, at, foot.Up(x, y, z) ?? 0);
    }

    void Move(int i, string field, Mat at, double up)
    {
        if (Math.Abs(up) < Enough) return; object mine = Mine(i); var p = mine.GetType().GetProperty(field); dynamic t = p.GetValue(mine); var here = Mat.From(t).Then(world); for (int k = 9; k < 12; k++) if (Math.Abs(here.V[k] - at.V[k]) > 0.01f) return; // the editor moved it
        here.V[10] += (float)up; here.Then(back).WriteTo(t); p.SetValue(mine, t); Done(i, field);
    }

    // How much the ground moved in the columns a volume stands in, as far as the volume holds or nearly touched the old ground there. Null when it is nowhere near the ground.
    (double low, double high)? Ground(List<(double x, double z)> columns, double bottom, double top)
    {
        double low = double.MaxValue, high = double.MinValue; foreach (var (x, z) in columns) { float? h = foot.Ground(x, z); if (h == null || h < bottom - Room || h > top + Room) continue; double rise = foot.Rise(x, z); low = Math.Min(low, rise); high = Math.Max(high, rise); }
        return low > high ? ((double, double)?)null : (low, high);
    }

    // How far a volume that kills has to go down, so that ground which was above it stays above it. Such volumes never go up, or they would reach into the playing field.
    double Sink(List<(double x, double z)> columns, double top)
    {
        double down = 0; foreach (var (x, z) in columns) { float? h = foot.Ground(x, z); if (h == null || h < top) continue; double room = h.Value - top; down = Math.Min(down, room + foot.Rise(x, z) - Math.Min(room, Room)); }
        return down;
    }

    static int Steps(double size) => Math.Max(2, Math.Min(64, (int)Math.Ceiling(size / 3)));
    static List<(double x, double z)> Columns(double x, double z, double ax, double az, double bx, double bz) // a and b: from the middle to two sides
    {
        int n = Steps(2 * Math.Sqrt(ax * ax + az * az)), m = Steps(2 * Math.Sqrt(bx * bx + bz * bz)); var list = new List<(double, double)>(); for (int i = 0; i <= n; i++) for (int k = 0; k <= m; k++) { double u = 2.0 * i / n - 1, v = 2.0 * k / m - 1; list.Add((x + ax * u + bx * v, z + az * u + bz * v)); }
        return list;
    }
    static List<(double x, double z)> Columns((float x, float y, float z)[] p) // everywhere inside an outline
    {
        var list = p.Select(q => ((double)q.x, (double)q.z)).ToList(); double x0 = p.Min(q => q.x), x1 = p.Max(q => q.x), z0 = p.Min(q => q.z), z1 = p.Max(q => q.z); int n = Steps(x1 - x0), m = Steps(z1 - z0); list.Add((p.Average(q => q.x), p.Average(q => q.z)));
        for (int i = 0; i <= n; i++) for (int k = 0; k <= m; k++) { double x = x0 + (x1 - x0) * i / n, z = z0 + (z1 - z0) * k / m; bool inside = false; for (int a = 0, b = p.Length - 1; a < p.Length; b = a++) if (p[a].z > z != p[b].z > z && x < (p[b].x - p[a].x) * (z - p[a].z) / (p[b].z - p[a].z) + p[a].x) inside = !inside; if (inside) list.Add((x, z)); }
        return list;
    }
    double? Lowest(Mat at) { var c = Columns(at.V[9], at.V[11], at.V[0], at.V[2], at.V[6], at.V[8]).Where(p => foot.Ground(p.x, p.z) != null).ToList(); return c.Count == 0 ? (double?)null : c.Min(p => foot.Rise(p.x, p.z)); }
    bool Kills(object o) { if (killing.Contains(o)) return true; var id = (Guid)((dynamic)o).GetInstanceGuid().ExportedGuid; return id != Guid.Empty && killers.Contains(id); }

    // A box that marks a place, or an invisible wall. It goes with the ground it stands in, and gets taller where the ground under it no longer has one height. It never gets smaller.
    void Box(object o, int i, Mat at)
    {
        dynamic h = ((dynamic)o).HalfExtents; double[] half = { h.x, h.y, h.z }; double x = at.V[9], y = at.V[10], z = at.V[11], up = 0; var sides = new List<(double x, double z)>(); for (int k = 0; k < 3; k++) { up += Math.Abs(at.V[k * 3 + 1]) * half[k]; sides.Add((at.V[k * 3] * half[k], at.V[k * 3 + 2] * half[k])); }
        double Size((double x, double z) s) => Math.Sqrt(s.x * s.x + s.z * s.z); sides = sides.OrderByDescending(Size).ToList(); var columns = Columns(x, z, sides[0].x, sides[0].z, sides[1].x, sides[1].z); bool small = Size(sides[0]) < 15;
        if (Kills(o)) { Move(i, "Transform", at, Sink(columns, y + up)); return; }
        if (small && o.GetType().Name.Contains("Collision")) { var part = foot.Inside(x, y, z); if (part != null) { Move(i, "Transform", at, part.Value); return; } } // belongs to a building
        var g = Ground(columns, y - up, y + up); if (g == null) { if (small) Move(i, "Transform", at, foot.Hang(x, y - up + 0.1, z, 15) ?? 0); return; }
        Move(i, "Transform", at, (g.Value.low + g.Value.high) / 2); double tall = Math.Sqrt(at.V[3] * at.V[3] + at.V[4] * at.V[4] + at.V[5] * at.V[5]), more = (g.Value.high - g.Value.low) / 2; if (more < 0.1 || Math.Abs(at.V[4]) < 0.9 * tall) return;
        dynamic mine = Mine(i), e = mine.HalfExtents; e.y = (float)(e.y + more / tall); mine.HalfExtents = e; Done(i, "HalfExtents");
    }

    void Ball(object o, int i)
    {
        dynamic d = o; double r = d.Radius; var (x, y, z) = world.Point((float)d.Position.x, (float)d.Position.y, (float)d.Position.z); if (x == 0 && z == 0) return; double up; var columns = Columns(x, z, r, 0, 0, r);
        if (Kills(o)) up = Sink(columns, y + r); else { var g = Ground(columns, y - r, y + r); up = (o.GetType().Name.Contains("Collision") && r < 15 ? foot.Inside(x, y, z) : null) ?? (g != null ? (g.Value.low + g.Value.high) / 2 : r < 15 ? foot.Hang(x, y - r + 0.1, z, 15) ?? 0 : 0); }
        if (Math.Abs(up) < Enough) return; dynamic mine = Mine(i), p = mine.Position; Lift(p, up); mine.Position = p; Done(i, "Position"); if (Game.Has(o, "Transform")) Move(i, "Transform", Mat.From(d.Transform).Then(world), up);
    }
    void Lift(dynamic p, double up) { var (x, y, z) = world.Point((float)p.x, (float)p.y, (float)p.z); var to = back.Point(x, (float)(y + up), z); p.x = to.x; p.y = to.y; p.z = to.z; }

    // Outlines (areas of a game mode, places to look for a free spawn point) go as a whole, paths point by point.
    void Shape(object o, int i)
    {
        dynamic d = o; var p = new List<(float x, float y, float z)>(); foreach (dynamic v in d.Points) { if (!Game.Has((object)v, "z")) return; p.Add(world.Point((float)v.x, (float)v.y, (float)v.z)); } if (p.Count == 0) return; var ups = new double[p.Count]; string type = o.GetType().Name; double more = 0;
        if (type.StartsWith("Volume") || type.StartsWith("SpawnLocation"))
        {
            double tall = Game.Has(o, "Height") ? (double)(float)d.Height : 0, bottom = p.Min(q => q.y), up = 0; var points = p.ToArray(); var columns = Columns(points); // without a height it has no top or bottom
            if (Kills(o)) up = tall > 0 ? Sink(columns, bottom + tall) : 0;
            else
            {
                var g = Ground(columns, bottom, bottom + tall); double x = p.Average(q => q.x), z = p.Average(q => q.z);
                if (g != null) { up = tall > 0 ? g.Value.low : (g.Value.low + g.Value.high) / 2; if (tall > 0) more = g.Value.high - g.Value.low; } else if (tall > 0 && p.All(q => Math.Abs(q.x - x) < 15 && Math.Abs(q.z - z) < 15)) up = foot.Hang(x, bottom + 0.1, z, 15) ?? 0;
            }
            for (int k = 0; k < ups.Length; k++) ups[k] = up;
        }
        else for (int k = 0; k < ups.Length; k++) ups[k] = foot.Stand(p[k].x, p[k].y, p[k].z) ?? 0;
        if (ups.Any(u => Math.Abs(u) >= Enough)) { dynamic mine = Mine(i); for (int k = 0; k < ups.Length; k++) { dynamic v = mine.Points[k]; Lift(v, ups[k]); mine.Points[k] = v; } Done(i, "Points"); }
        if (more >= 0.1) { dynamic mine = Mine(i); mine.Height = (float)(mine.Height + more); Done(i, "Height"); }
    }

    // Where computer players jump up or down: each end stands on something of its own. The ends are kept relative to the middle.
    void Jump(object o, int i, Mat at)
    {
        var ends = new List<(float x, float y, float z)>(); foreach (dynamic v in ((dynamic)o).Points) ends.Add(at.Point((float)v.x, (float)v.y, (float)v.z)); var up = ends.Select(e => foot.Stand(e.x, e.y, e.z)).ToList(); if (up.All(u => u == null)) return; double other = up.Where(u => u != null).Average(u => u.Value), mean = up.Average(u => u ?? other);
        if (up.All(u => Math.Abs(u ?? other) < Enough)) return; Move(i, "Transform", at, mean); at.V[10] += (float)mean; var from = at.Inverse(); if (up.All(u => Math.Abs((u ?? other) - mean) < Enough)) return;
        dynamic mine = Mine(i); for (int k = 0; k < ends.Count; k++) { var e = from.Point(ends[k].x, (float)(ends[k].y + (up[k] ?? other)), ends[k].z); dynamic v = mine.Points[k]; v.x = e.x; v.y = e.y; v.z = e.z; mine.Points[k] = v; } Done(i, "Points");
    }

    // A rough picture of the ground the game keeps next to the real one: 64 x 64 squares, each with (about) its lowest height, stored as steps between a low and a high value.
    void Coarse(object o, int i)
    {
        dynamic d = ((dynamic)o).Data; var data = (List<ushort>)d.Data; int n = (int)Math.Sqrt(data.Count); double low = d.HeightSpan.x, high = d.HeightSpan.y, size = d.WorldSize; if (n < 2 || n * n != data.Count || high <= low || size <= 0) return; var at = Mat.From(((dynamic)o).Transform).Then(world); double step = size / n; var y = new double[data.Count]; bool any = false;
        for (int k = 0; k < y.Length; k++) { double x = at.V[9] - size / 2 + (k % n + 0.5) * step, z = at.V[11] - size / 2 + (k / n + 0.5) * step, by = Columns(x, z, step / 2, 0, 0, step / 2).Min(c => foot.Rise(c.x, c.z)); y[k] = low + data[k] / 65535.0 * (high - low) + by; any |= Math.Abs(by) >= Enough; }
        if (!any) return; double a = Math.Min(low, y.Min()), b = Math.Max(high, y.Max()); dynamic mine = Mine(i), m = mine.Data; for (int k = 0; k < y.Length; k++) m.Data[k] = (ushort)Math.Max(0, Math.Min(65535, Math.Round((y[k] - a) / (b - a) * 65535))); dynamic span = m.HeightSpan; span.x = (float)a; span.y = (float)b; m.HeightSpan = span; mine.Data = m; Done(i, "Data");
    }

    // Cameras and other things that fly along a line. Where the line is given in places on the map and starts above the ground, the whole line goes up, so it stays clear of the highest new ground below it.
    void Tracks(List<object> objects)
    {
        if (!world.V.SequenceEqual(Mat.Identity.V)) return; var used = new Dictionary<object, int>(new Same()); foreach (object o in objects) if (Game.Has(o, "CurveData") && ((dynamic)o).CurveData is PointerRef r && r.Type == PointerRefType.Internal) used[r.Internal] = used.TryGetValue(r.Internal, out int n) ? n + 1 : 1;
        foreach (object o in objects)
        {
            if (!Game.Has(o, "TranslationY")) continue; dynamic d = o; object cx = Curve(d.TranslationX), cy = Curve(d.TranslationY), cz = Curve(d.TranslationZ); if (cx == null || cy == null || cz == null || used[cy] > 1) continue; List<float> x = ((dynamic)cx).Value, y = ((dynamic)cy).Value, z = ((dynamic)cz).Value; if (x.Count == 0 || y.Count == 0 || z.Count == 0) continue;
            if (Math.Abs(x[0]) < 30 && Math.Abs(y[0]) < 30 && Math.Abs(z[0]) < 30 || foot.Above(x[0], y[0], z[0], 60) == null) continue; // relative to something else, or in the sky
            int most = Math.Max(y.Count, Math.Max(x.Count, z.Count)); double up = Enumerable.Range(0, most).Max(k => foot.Above(x[Math.Min(k, x.Count - 1)], y[Math.Min(k, y.Count - 1)], z[Math.Min(k, z.Count - 1)], 60) ?? double.MinValue); if (Math.Abs(up) < Enough) continue;
            int i = objects.FindIndex(q => ReferenceEquals(q, cy)); List<float> mine = Mine(i).Value; for (int k = 0; k < mine.Count; k++) mine[k] += (float)up; Done(i, "Value"); others++;
        }
        object Curve(PointerRef p) => p.Type == PointerRefType.Internal && Game.Has(p.Internal, "CurveData") && ((dynamic)p.Internal).CurveData is PointerRef c && c.Type == PointerRefType.Internal ? c.Internal : null;
    }
}
