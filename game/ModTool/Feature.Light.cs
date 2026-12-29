// Sun, sky, fog and colours of a map. The game keeps these in "visual environments": one per weather, interior and film scene.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using FrostySdk;
using FrostySdk.Attributes;
using FrostySdk.Ebx;
using FrostySdk.IO;
using FrostySdk.Managers;
using Newtonsoft.Json.Linq;

// One thing the user can change. kind: number, switch, color (0..1), glow (colour with free strength), pair, tint (colour + amount).
sealed class LightSetting
{
    public string key, group, label, kind, hint, unit; public double min, max, step; public bool log, more, baked;
    internal string part, field, param; internal bool sum, ratio;
}

sealed class LightFeature : Feature
{
    public override string Key => "light";
    static AssetManager Am => Game.Am;

    static LightSetting S(string key, string group, string label, string target, string kind, double min = 0, double max = 1, double step = 0.01, string unit = null, string hint = null, bool log = false, bool more = false, bool baked = false, bool sum = false, bool ratio = false, string param = null)
    { var t = target.Split('.'); return new LightSetting { key = key, group = group, label = label, kind = kind, min = min, max = max, step = step, unit = unit, hint = hint, log = log, more = more, baked = baked, part = t[0], field = t[1], sum = sum, ratio = ratio, param = param }; }

    const string Baked = "Soft bounced light and reflections were made for the original sun, so they stay as they were.";
    public static readonly LightSetting[] Settings =
    {
        S("sunTurn", "Sun", "Direction", "OutdoorLight.SunRotationX", "number", 0, 360, 0.5, "°", Baked, baked: true),
        S("sunHeight", "Sun", "Height", "OutdoorLight.SunRotationY", "number", 0.5, 90, 0.5, "°", Baked, baked: true),
        S("sunColor", "Sun", "Color", "OutdoorLight.SunColor", "color"),
        S("sunStrength", "Sun", "Strength", "OutdoorLight.SunIntensity", "number", 0.1, 200000, 1, "lux", "The game adapts to brightness, so compare it with the sky strength.", log: true),
        S("sunShadowLength", "Sun", "Shadow length", "OutdoorLight.SunShadowHeightScale", "number", 0.3, 1, 0.01, null, "Lower values make shadows shorter than the sun height would.", more: true),
        S("sunShine", "Sun", "Shine on wet and smooth things", "OutdoorLight.SunSpecularScale", "number", 0, 4, 0.05, "×", more: true),
        S("sunDisc", "Sun", "Size of the sun in the sky", "Sky.SunSize", "number", 0, 0.05, 0.001, more: true),
        S("sunDiscStrength", "Sun", "Brightness of the sun in the sky", "Sky.SunScale", "number", 0, 1250000, 1000, null, "Only the disc you see. It does not light the map.", log: true, more: true),
        S("sunFlare", "Sun", "Lens flare", "SunFlare.Enable", "switch", more: true),

        S("skyStrength", "Sky", "Brightness", "Sky.LuminanceScale", "number", 10, 80000, 1, null, "Also sets how bright the fog is.", log: true),
        S("skyTurn", "Sky", "Turn the sky picture", "Sky.PanoramicRotation", "number", 0, 1, 0.001, "turns", "Changing the sun direction turns the picture along, unless you set this yourself."),
        S("skyFlow", "Sky", "Moving clouds", "Sky.FlowDistance", "number", 0, 0.5, 0.005, null, "How far the clouds in the picture drift. 0 keeps them still."),
        S("skyFlowTime", "Sky", "Cloud drift time", "Sky.FlowPeriod", "number", 5, 120, 1, "s", more: true),
        S("cloudShadows", "Sky", "Cloud shadows on the ground", "OutdoorLight.CloudShadowEnable", "switch"),
        S("cloudAmount", "Sky", "Cloud shadow amount", "OutdoorLight.CloudShadowCoverage", "number", 0, 1, 0.01),
        S("cloudContrast", "Sky", "Cloud shadow hardness", "OutdoorLight.CloudShadowExponent", "number", 1, 12, 0.1, more: true),
        S("cloudSize", "Sky", "Cloud shadow size", "OutdoorLight.CloudShadowSize", "number", 500, 20000, 50, "m", more: true),
        S("cloudSpeed", "Sky", "Cloud shadow speed", "OutdoorLight.CloudShadowSpeed", "pair", -50, 50, 0.5, "m/s", more: true),

        S("fog", "Fog", "Fog", "Fog.Enable", "switch"),
        S("fogStart", "Fog", "Starts at", "Fog.Start", "number", 0, 2000, 1, "m"),
        S("fogEnd", "Fog", "Full strength at", "Fog.End", "number", 50, 100000, 10, "m", log: true),
        S("fogAmount", "Fog", "Strength", "Fog.Curve", "number", 0, 1, 0.01, null, "How much of the view the fog hides at its far end.", sum: true),
        S("fogTint", "Fog", "Color", "Fog.FogColor", "tint", 0, 1, 0.01, null, "Fog takes its color from the sky. This mixes in a color of your own, more with distance."),
        S("heightFog", "Fog", "Ground fog", "Fog.HeightFogEnable", "switch", hint: "Fog that lies low and thins out with height."),
        S("heightFogTop", "Fog", "Ground fog level", "Fog.HeightFogAltitude", "number", -500, 1000, 1, "m", "Height above which the fog starts to thin out."),
        S("heightFogDepth", "Fog", "Ground fog fade", "Fog.HeightFogDepth", "number", 5, 1000, 1, "m"),
        S("heightFogSight", "Fog", "Sight in ground fog", "Fog.HeightFogVisibilityRange", "number", 10, 10000, 10, "m", "Lower is thicker.", log: true),
        S("sunGlow", "Fog", "Glow around the sun", "Fog.ForwardLightScatteringEnabled", "switch", more: true),
        S("sunGlowStrength", "Fog", "Glow strength", "Fog.ForwardLightScatteringStrength", "number", 0, 8, 0.05, more: true),

        S("exposure", "Picture", "Overall brightness", "Tonemap.ExposureCompensation", "number", -4, 5, 0.05, "stops"),
        S("eyeMin", "Picture", "Darkest the camera adapts to", "Tonemap.MinEV", "number", -4, 16, 0.1, "EV", "Lower lets dark scenes look brighter.", more: true),
        S("eyeMax", "Picture", "Brightest the camera adapts to", "Tonemap.MaxEV", "number", -4, 18, 0.1, "EV", "Higher keeps bright scenes from washing out.", more: true),
        S("bloom", "Picture", "Bloom", "Tonemap.BloomScale", "number", 0, 0.6, 0.005, null, "Glow around bright things.", ratio: true),
        S("brightness", "Picture", "Color brightness", "ColorCorrection.Brightness", "glow", 0.5, 1.5, 0.01, more: true),
        S("contrast", "Picture", "Contrast", "ColorCorrection.Contrast", "glow", 0.5, 1.5, 0.01),
        S("saturation", "Picture", "Saturation", "ColorCorrection.Saturation", "glow", 0, 2, 0.01),
        S("hue", "Picture", "Color shift", "ColorCorrection.Hue", "number", -180, 180, 1, "°", more: true),
        S("grading", "Picture", "The map's own color style", "ColorCorrection.ColorGradingEnable", "switch", hint: "Turn off for plain colors."),
        S("vignette", "Picture", "Dark corners", "Vignette.Enable", "switch", more: true),
        S("vignetteAmount", "Picture", "Dark corner strength", "Vignette.Opacity", "number", 0, 1, 0.01, more: true),

        S("bounce", "Soft light", "Bounced sunlight", "Enlighten.SunScale", "number", 0, 5, 0.05, "×", "Light that bounces off the ground and buildings. " + Baked, baked: true),
        S("ambient", "Soft light", "Light from the sky", "Enlighten.SkyBoxEnable", "switch", more: true, baked: true),
        S("ambientSky", "Soft light", "Light from above", "Enlighten.SkyBoxSkyColor", "glow", 0, 8000, 0.1, null, "Works when \"Light from the sky\" is on.", more: true, baked: true),
        S("ambientGround", "Soft light", "Light from below", "Enlighten.SkyBoxGroundColor", "glow", 0, 8000, 0.1, null, "Works when \"Light from the sky\" is on.", more: true, baked: true),
        S("rimLight", "Soft light", "Edge light on characters", "ShaderParams.Vec4Value", "number", 0, 15, 0.1, more: true, param: "RimLightIntensity"),

        S("windTurn", "Weather", "Wind direction", "Wind.WindDirection", "number", 0, 360, 1, "°"),
        S("windStrength", "Weather", "Wind strength", "Wind.WindStrength", "number", 0, 30, 0.1, null, "Moves trees, grass and cloth."),
        S("rain", "Weather", "Rain on surfaces", "ShaderParams.Vec4Value", "number", 0, 1, 0.01, param: "RainAmount"),
        S("snow", "Weather", "Snow on surfaces", "ShaderParams.Vec4Value", "number", 0, 1, 0.01, param: "SnowAmount"),
    };

    // ---- the game's own format ----

    static object Get(object o, string field) => o.GetType().GetProperty(field).GetValue(o);
    static float[] Numbers(object v)
    {
        if (v is bool b) return new[] { b ? 1f : 0f }; if (v is float f) return new[] { f };
        dynamic d = v; string t = v.GetType().Name; return t == "Vec2" ? new float[] { d.x, d.y } : t == "Vec3" ? new float[] { d.x, d.y, d.z } : new float[] { d.x, d.y, d.z, d.w };
    }

    // Writes one field and marks it as "in use". The mark is a bit whose number is the field's place in its class:
    // this holds for all 2,770 parts of all 469 visual environments in the game.
    static int Place(PropertyInfo p) => p.GetCustomAttribute<FieldIndexAttribute>().Index;
    static (string mask, uint bit) Mark(object o, string field)
    {
        var t = o.GetType(); int first = t.GetProperties().Where(p => p.DeclaringType == t && !p.Name.StartsWith("__") && !p.Name.StartsWith("FieldFlagOverride")).Min(Place), n = Place(t.GetProperty(field)) - first;
        return ("FieldFlagOverride" + n / 32, 1u << n % 32);
    }
    internal static bool Active(object o, string field) { var (mask, bit) = Mark(o, field); return (Convert.ToUInt32(Get(o, mask)) & bit) != 0; }

    internal static void MarkRaw(object o, string field)
    {
        var list = (IList)Get(o, "PropertyOverrides"); var (mask, bit) = Mark(o, field); uint flags = Convert.ToUInt32(Get(o, mask)); bool listed = list.Cast<object>().Any(x => x.ToString() == field);
        if (listed != ((flags & bit) != 0)) throw new Exception("This map keeps its light settings in a way the editor does not know.");
        if (listed) return;
        list.Add(Activator.CreateInstance(list.GetType().GetGenericArguments()[0], field)); var m = o.GetType().GetProperty(mask); m.SetValue(o, Convert.ChangeType(flags | bit, m.PropertyType));
    }

    internal static void SetRaw(object o, string field, params float[] v)
    {
        var p = o.GetType().GetProperty(field); object now = p.GetValue(o); if (v.Any(x => float.IsNaN(x) || float.IsInfinity(x))) throw new Exception("A light setting is not a number.");
        if (now is bool) p.SetValue(o, v[0] > 0.5f); else if (now is float) p.SetValue(o, v[0]);
        else { dynamic d = now; string t = now.GetType().Name; d.x = v[0]; d.y = v[1]; if (t != "Vec2") d.z = v[2]; if (t == "Vec4") d.w = v[3]; p.SetValue(o, d); }
        MarkRaw(o, field);
    }

    static void Set(ExportContext c, string file, int index, object o, string field, params float[] v)
    {
        bool isAdded = c.ClonedVe.Values.Contains(file, StringComparer.OrdinalIgnoreCase);
        var p = o.GetType().GetProperty(field); object now = p.GetValue(o); if (v.Any(x => float.IsNaN(x) || float.IsInfinity(x))) throw new Exception("A light setting is not a number.");
        if (now is bool) p.SetValue(o, v[0] > 0.5f); else if (now is float) p.SetValue(o, v[0]);
        else { dynamic d = now; string t = now.GetType().Name; d.x = v[0]; d.y = v[1]; if (t != "Vec2") d.z = v[2]; if (t == "Vec4") d.w = v[3]; p.SetValue(o, d); }
        if (!isAdded) c.Allow(file, index + "." + field);
        var list = (IList)Get(o, "PropertyOverrides"); var (mask, bit) = Mark(o, field); uint flags = Convert.ToUInt32(Get(o, mask)); bool listed = list.Cast<object>().Any(x => x.ToString() == field);
        if (listed != ((flags & bit) != 0)) throw new Exception("This map keeps its light settings in a way the editor does not know.");
        if (listed) return;
        list.Add(Activator.CreateInstance(list.GetType().GetGenericArguments()[0], field)); var m = o.GetType().GetProperty(mask); m.SetValue(o, Convert.ChangeType(flags | bit, m.PropertyType));
        if (!isAdded) { c.Allow(file, index + ".PropertyOverrides"); c.Allow(file, index + "." + mask); }
    }

    internal static object Part(List<object> all, LightSetting s) => s.param != null ? all.FirstOrDefault(o => o.GetType().Name == "ShaderParamsComponentData" && ((dynamic)o).ParameterName.ToString() == s.param) : all.FirstOrDefault(o => o.GetType().Name == s.part + "ComponentData");

    // The value as the page sees it: a number, or a list for colours.
    internal static object Value(LightSetting s, object part)
    {
        var v = Numbers(Get(part, s.field)); object R(float x) => Math.Round((double)x, Math.Abs(x) < 1 ? 5 : 3);
        if (s.kind == "switch") return v[0] > 0.5f; if (s.sum) return R(Math.Max(0, Math.Min(1, v.Sum()))); if (s.ratio) return R(v.Average()); if (s.param != null || s.kind == "number") return R(v[0]);
        if (s.kind == "tint") { float top = Math.Max(1e-6f, v.Max()); return v.Select(x => R(x / top)).Concat(new[] { (object)((bool)Get(part, "FogColorEnable") ? R(Math.Max(0, Math.Min(1, Numbers(Get(part, "FogColorCurve")).Sum()))) : 0d) }).ToArray(); }
        return v.Select(R).ToArray();
    }

    // ---- loading a map ----

    static readonly Regex Skip = new Regex("No_?Sun|ZeroSun|Sun_?OFF|DisableOutdoor|Outline|Gamewide|HighEnd|SpotMeter|Shadow|Cockpit|FieldGenerator|Flash|NoWeathering|_VFX_|FogSmoke", RegexOptions.IgnoreCase);
    static readonly Regex Film = new Regex("Cinematic|Outro|Intro|Cutscene|_Cin|CamVE|EOR|Lobby", RegexOptions.IgnoreCase);
    static string Short(string n) => n.Substring(n.LastIndexOf('/') + 1);
    static bool IsLayer(EbxAssetEntry e) => e.Type == "LayerData" || e.Type == "SubWorldData" || e.Type == "LevelData" || e.Type.Contains("Prefab");

    static string Friendly(string name, string map)
    {
        var words = Regex.Replace(Short(name), "([a-z])([A-Z])", "$1_$2").Split('_', '-').Where(w => w.Length > 1 && !Regex.IsMatch(w, @"^(VE|PV|MP|SP|Sky|CS|Space|[A-Z]{3}|\d+|[A-Z]\d.*)$") && !map.ToLower().Contains(w.ToLower())).Select(w => w.ToLower()).ToList();
        string s = string.Join(" ", words); return s == "" ? "Main" : char.ToUpper(s[0]) + s.Substring(1);
    }

    public override object Import(ImportContext c)
    {
        string map = Short(c.level.Name); var all = new Dictionary<Guid, EbxAssetEntry>(); foreach (var e in Am.EnumerateEbx("VisualEnvironmentBlueprint")) all[e.Guid] = e;
        var ours = all.Values.Where(e => e.Bundles.Any(c.bundles.Contains) && !Skip.IsMatch(Short(e.Name))).ToDictionary(e => e.Guid); if (ours.Count == 0) return null;
        var users = ours.Keys.ToDictionary(g => g, g => new List<EbxAssetEntry>()); var shadows = new List<string>(); var baked = new HashSet<Guid>(Am.EnumerateEbx("TextureAsset").Where(e => e.Name.ToLower().Contains("/distantshadowcachetexture/")).Select(e => e.Guid));
        foreach (var e in Am.EnumerateEbx()) if (IsLayer(e)) foreach (var d in e.EnumerateDependencies()) { if (users.TryGetValue(d, out var list)) list.Add(e); if (baked.Contains(d) && e.Name.ToLower().StartsWith(c.home)) shadows.Add(e.Name); }

        var looks = new List<Dictionary<string, object>>(); var names = new HashSet<string>(); int pictures = 0; float[] first = First(c.level);
        foreach (var e in ours.Values.OrderBy(e => e.Name, StringComparer.Ordinal))
        {
            var here = users[e.Guid].Where(u => u.Name.ToLower().StartsWith(c.home) || c.scene.layers.Any(l => l.file == u.Name)).ToList(); if (here.Count == 0) continue;
            var asset = Am.GetEbx(e, true); var parts = asset.Objects.ToList(); object sky = parts.FirstOrDefault(o => o.GetType().Name == "SkyComponentData"), sun = parts.FirstOrDefault(o => o.GetType().Name == "OutdoorLightComponentData"), fog = parts.FirstOrDefault(o => o.GetType().Name == "FogComponentData");
            var values = new Dictionary<string, object>(); var off = new List<string>();
            foreach (var s in Settings) { var part = Part(parts, s); if (part == null || !Game.Has(part, s.field)) continue; values[s.key] = Value(s, part); if (!Active(part, s.kind == "tint" ? "FogColorEnable" : s.field)) off.Add(s.key); }
            if (values.Count < 4) continue;
            var host = here.FirstOrDefault(u => !Film.IsMatch(Short(u.Name))); var picture = sky == null ? null : Game.Target(((dynamic)sky).PanoramicTexture) as EbxAssetEntry;
            string kind = host == null || Film.IsMatch(Short(e.Name)) ? "film" : sky != null && sun != null && fog != null && picture != null && Active(sun, "SunIntensity") && !Regex.IsMatch(Short(e.Name), "Interior|Hangar|Cave", RegexOptions.IgnoreCase) ? "outdoor" : Regex.IsMatch(e.Name, "Underwater|GroundFog|Fog") && sun == null ? "area" : "interior";
            string name = kind == "film" ? "Cutscene" : kind == "outdoor" && host.Type != "LevelData" && !Regex.IsMatch(Short(host.Name), "Schematic|^Lighting$") ? Friendly(Regex.Replace(Short(host.Name), "Lighting_?", ""), map) : Friendly(e.Name, map); string unique = name; for (int i = 2; !names.Add(unique); i++) unique = name + " " + i;
            var look = new Dictionary<string, object> { ["id"] = e.Name, ["name"] = unique, ["kind"] = kind, ["values"] = values, ["off"] = off };
            if (fog != null) look["fogCurve"] = Numbers(Get(fog, "Curve")).Select(x => Math.Round((double)x, 5)).ToArray();
            var others = users[e.Guid].Where(u => !here.Contains(u)).Select(u => MapOf(u.Name)).Where(n => n != null && n != map).Distinct().OrderBy(n => n).ToList(); if (others.Count > 0) look["shared"] = others;
            if (picture != null) try { var p = SkyPicture.Describe(sky, c.FileFor($"sky-{pictures}.jpg"), $"sky-{pictures}.jpg"); if (p != null) { look["sky"] = p; pictures++; } } catch (Exception x) { Console.Error.WriteLine("Sky picture skipped: " + x.Message); }
            if (kind == "outdoor" && values.ContainsKey("sunTurn")) { var d = Direction(Convert.ToSingle(values["sunTurn"]), Convert.ToSingle(values["sunHeight"])); look["match"] = first == null ? 0 : -(d[0] * first[0] + d[2] * first[2]) / Math.Max(1e-4, Math.Sqrt((d[0] * d[0] + d[2] * d[2]) * (first[0] * first[0] + first[2] * first[2]))); }
            looks.Add(look);
        }
        if (looks.Count == 0) return null;
        // The level lists its shadow directions with its standard weather first.
        var main = looks.Where(l => l.ContainsKey("match")).OrderByDescending(l => Math.Round((double)l["match"], 3)).FirstOrDefault() ?? looks[0]; main["main"] = true; foreach (var l in looks) l.Remove("match");
        var order = new[] { "outdoor", "area", "interior", "film" }; shadows = shadows.Distinct().Where(Outdoor).OrderBy(n => n).ToList();
        return new { looks = looks.OrderByDescending(l => l.ContainsKey("main")).ThenBy(l => Array.IndexOf(order, (string)l["kind"])).ToList(), settings = Settings.Where(s => looks.Any(l => ((Dictionary<string, object>)l["values"]).ContainsKey(s.key))).ToList(), farShadows = shadows.Count > 0 ? shadows : null };
    }

    static bool Outdoor(string layer) => !Regex.IsMatch(Short(layer), "Venator|Dreadn|Interior|Hangar|" + Film, RegexOptions.IgnoreCase);
    static string MapOf(string file) { var m = Regex.Match(file, @"/([A-Za-z]+_\d+)/", RegexOptions.RightToLeft); return m.Success ? m.Groups[1].Value : null; }
    static float[] First(EbxAssetEntry level) { foreach (dynamic o in Am.GetEbx(level, true).Objects) if (o.GetType().Name == "ShadowExtrusionLevelDataEntityData") foreach (var d in o.ExtrusionDirections) return Numbers(d); return null; }

    // Unit vector pointing at the sun, in map space.
    public static float[] Direction(float turn, float height) { double a = turn * Math.PI / 180, h = height * Math.PI / 180; return new[] { (float)(Math.Sin(a) * Math.Cos(h)), (float)Math.Sin(h), (float)(Math.Cos(a) * Math.Cos(h)) }; }

    // ---- making the mod ----

    public override void Export(ExportContext c, JToken edits)
    {
        var looks = edits["looks"] as JObject ?? new JObject(); var skies = edits["skies"] as JObject ?? new JObject(); var known = Known(c); int changed = 0, painted = 0;
        foreach (var name in looks.Properties().Select(p => p.Name).Concat(skies.Properties().Select(p => p.Name))) if (!known.ContainsKey(name)) throw new Exception("This project changes light the map does not have. Load the map from the game again.");
        foreach (var look in known)
        {
            var asked = looks[look.Key] as JObject; var picture = skies[look.Key] as JObject; if ((asked == null || asked.Count == 0) && picture == null) continue;
            bool cloned = c.ClonedVe.TryGetValue(look.Key, out var targetFile); string file = cloned ? targetFile : look.Key;
            var asset = cloned ? Am.GetEbx(Am.GetEbxEntry(file)) : c.Open(file); var parts = asset.Objects.ToList(); asked = asked ?? new JObject();
            foreach (var p in asked.Properties().OrderBy(q => q.Name == "fogTint")) { var s = Settings.FirstOrDefault(x => x.key == p.Name) ?? throw new Exception("Unknown light setting: " + p.Name); Apply(c, file, parts, s, p.Value); }
            Follow(c, file, look.Key, parts, asked); if (asked.Count > 0) changed++;
            if (picture != null) { SkyPicture.Replace(c, file, parts, picture, Set, asked["skyFlow"] == null); painted++; }
            if (cloned) { asset.Update(); Am.ModifyEbx(file, asset); }
        }
        string far = (string)edits["farShadows"]; if (far != null && far != "keep") FarShadows(c, far);
        if (changed > 0) c.Note(changed == 1 ? "light changed" : $"light changed in {changed} places"); if (painted > 0) c.Note("sky picture replaced");
    }

    static Dictionary<string, string> Known(ExportContext c) => c.scene.features.TryGetValue("light", out var f) && f is JObject o ? o["looks"].ToDictionary(l => (string)l["id"], l => (string)l["kind"]) : throw new Exception("This map has no light the editor can change.");

    static void Apply(ExportContext c, string file, List<object> parts, LightSetting s, JToken value)
    {
        var part = Part(parts, s) ?? throw new Exception($"\"{s.label}\" does not exist in this part of the map."); int i = parts.IndexOf(part); var now = Numbers(Get(part, s.field)); var v = value is JArray a ? a.Select(x => (float)x).ToArray() : new[] { value.Type == JTokenType.Boolean ? ((bool)value ? 1f : 0f) : (float)value };
        int need = s.kind == "pair" ? 2 : s.kind == "color" || s.kind == "glow" ? 3 : s.kind == "tint" ? 4 : 1; if (v.Length != need) throw new Exception($"The value for \"{s.label}\" is not valid.");
        float lo = (float)s.min, hi = (float)s.max; if (s.key == "sunTurn" || s.key == "windTurn") v[0] = (v[0] % 360 + 360) % 360; else if (s.key == "skyTurn") v[0] = (v[0] % 1 + 1) % 1; else if (s.kind != "switch") for (int k = 0; k < v.Length; k++) v[k] = Math.Max(lo, Math.Min(hi, v[k]));
        if (s.sum) { float sum = now.Sum(); now = sum > 0.02f ? now.Select(x => x * v[0] / sum).ToArray() : new[] { 0, 0, v[0], 0f }; Set(c, file, i, part, s.field, now); }
        else if (s.ratio) { float mean = now.Average(); Set(c, file, i, part, s.field, now.Select(x => mean > 1e-5f ? x * v[0] / mean : v[0]).ToArray()); }
        else if (s.param != null) Set(c, file, i, part, s.field, v[0], now[1], now[2], now[3]);
        else if (s.kind == "tint")
        {
            // The game mixes this colour in by distance; its strength has to match the brightness of the sky around it.
            dynamic sky = parts.FirstOrDefault(o => o.GetType().Name == "SkyComponentData"); float light = sky == null ? 1000 : (float)sky.LuminanceScale * 0.3f;
            Set(c, file, i, part, "FogColorEnable", v[3] > 0 ? 1 : 0); if (v[3] <= 0) return;
            Set(c, file, i, part, "FogColor", v[0] * light, v[1] * light, v[2] * light); Set(c, file, i, part, "FogColorStart", (float)Get(part, "Start")); Set(c, file, i, part, "FogColorEnd", (float)Get(part, "End")); Set(c, file, i, part, "FogColorCurve", 0, 0, v[3], 0);
        }
        else Set(c, file, i, part, s.field, v);
    }

    // Things that repeat the sun's direction have to go along with it.
    static void Follow(ExportContext c, string file, string origFile, List<object> parts, JObject asked)
    {
        if (asked["sunTurn"] == null && asked["sunHeight"] == null) return;
        object sun = parts.First(o => o.GetType().Name == "OutdoorLightComponentData"), sky = parts.FirstOrDefault(o => o.GetType().Name == "SkyComponentData"); float turn = (float)Get(sun, "SunRotationX"), height = (float)Get(sun, "SunRotationY");
        object before = Game.Load(origFile).Objects.ElementAt(parts.IndexOf(sun)); if ((bool)Get(sun, "ShadowSunRotationEnable") && Active(sun, "ShadowSunRotationEnable")) Set(c, file, parts.IndexOf(sun), sun, "ShadowSunRotationEnable", 0);
        if (sky != null && asked["skyTurn"] == null && asked["sunTurn"] != null) { double r = (float)Get(sky, "PanoramicRotation") + (turn - (float)Get(before, "SunRotationX")) / 360.0; Set(c, file, parts.IndexOf(sky), sky, "PanoramicRotation", (float)(r - Math.Floor(r))); }
        foreach (dynamic o in parts.Where(o => o.GetType().Name == "ShaderParamsComponentData")) if (o.ParameterName.ToString() == "SunDirection") { var d = Direction(turn, height); Set(c, file, parts.IndexOf((object)o), (object)o, "Vec4Value", d[0], d[1], d[2], (float)o.Vec4Value.w); }
    }

    // Shadows far from the camera are a stored picture made for the original sun. Space maps make them while playing instead; "live" copies those settings.
    public static void FarShadows(ExportContext c, string mode)
    {
        if (mode != "live" && mode != "off") throw new Exception("Unknown setting for far shadows."); var layers = (c.scene.features.TryGetValue("light", out var f) ? f as JObject : null)?["farShadows"] as JArray ?? new JArray(); int n = 0;
        foreach (string file in layers.Select(x => (string)x))
        {
            var asset = c.Open(file); int i = -1;
            foreach (dynamic o in asset.Objects)
            {
                i++; if (o.GetType().Name != "DistantShadowCacheVolumeEntityData") continue; n++;
                if (mode == "off") { o.Enabled = false; c.Allow(file, i + ".Enabled"); continue; }
                var p = ((object)o).GetType().GetProperty("Mode"); p.SetValue((object)o, Enum.Parse(p.PropertyType, "ShadowCacheMode_DynamicProd")); o.BakedTexture = new PointerRef(); c.Allow(file, i + ".Mode"); c.Allow(file, i + ".BakedTexture");
            }
        }
        if (n > 0) c.Note(mode == "live" ? "far shadows follow the sun" : "far shadows off");
    }

    // The ground of the map lies just below the one of meshes. For shadows the game draws it in coarse pieces, and in hollows these would stick out and throw boxy shadows.
    // The meshes throw the shadows of the land instead. The game's own space maps turn this off the same way.
    public static void NoGroundShadows(ExportContext c)
    {
        const string field = "CastTerrainShadowsEnable"; int n = 0;
        foreach (string look in Skies(c))
        {
            // A copy made for this planet has no original.
            bool cloned = c.ClonedVe.TryGetValue(look, out var target); string file = cloned ? target : look; 
            if (!GroundShadows(Am.GetEbx(Am.GetEbxEntry(file), !cloned))) continue;
            var asset = cloned ? Am.GetEbx(Am.GetEbxEntry(file)) : c.Open(file); var parts = asset.Objects.ToList(); object sun = Sun(asset); Set(c, file, parts.IndexOf(sun), sun, field, 0); n++;
            if (cloned) { asset.Update(); Am.ModifyEbx(file, asset); }
        }
        if (n == 0) c.Note("the sun of this map was not found, so hollows may get boxy shadows");
    }
    static object Sun(EbxAsset sky) => sky.Objects.FirstOrDefault(o => o.GetType().Name == "OutdoorLightComponentData");
    public static IEnumerable<string> Skies(ExportContext c) => c.scene.features.TryGetValue("light", out var f) && f is JObject o ? o["looks"].Select(l => (string)l["id"]).ToList() : new List<string>();
    // Whether this sky has a sun of its own that lets the ground of the map throw shadows.
    public static bool GroundShadows(EbxAsset sky) { object sun = Sun(sky); return sun != null && (bool)Get(sun, "CastTerrainShadowsEnable") && (Active(sun, "SunIntensity") || Active(sun, "CastTerrainShadowsEnable")); }

    // Some maps have two weathers, and the game picks one of them by chance when a match starts. Empty land always gets the main one, which is also what the editor shows:
    // the level tells one of its parts to load for each result, and here every result points to the same part.
    public static void OneWeather(ExportContext c)
    {
        string main = ((c.scene.features.TryGetValue("light", out var f) ? f as JObject : null)?["looks"] as JArray)?.FirstOrDefault(l => (bool?)l["main"] == true)?["id"]?.ToString(); if (main == null) return; var look = Am.GetEbxEntry(main); if (look == null) return;
        string home = c.scene.level.Substring(0, c.scene.level.LastIndexOf('/') + 1); EbxAssetEntry Part(object o) => Am.GetEbxEntry((string)((dynamic)o).BundleName);
        bool Has(EbxAssetEntry part) => part != null && (part.EnumerateDependencies().Contains(look.Guid) || part.EnumerateDependencies().Select(d => Am.GetEbxEntry(d)).Any(e => e != null && e.Type == "LayerData" && e.EnumerateDependencies().Contains(look.Guid)));
        foreach (var e in Am.EnumerateEbx("SubWorldData").Concat(Am.EnumerateEbx("LevelData")).Where(e => e.Name.StartsWith(home, StringComparison.OrdinalIgnoreCase) && e.Name.LastIndexOf('/') == home.Length - 1).ToList())
        {
            dynamic root = Game.Load(e.Name).RootObject; var links = (IList)root.EventConnections; var chance = new List<int>(); var parts = new Dictionary<int, object>();
            for (int i = 0; i < links.Count; i++) { dynamic l = links[i]; if (((PointerRef)l.Target).Type != PointerRefType.Internal || ((object)((PointerRef)l.Target).Internal).GetType().Name != "SubWorldReferenceObjectData" || Picker((PointerRef)l.Source) != "RandomMultiEventEntityData") continue; chance.Add(i); parts[i] = ((PointerRef)l.Target).Internal; }
            if (parts.Values.Distinct().Count() < 2) continue; var right = parts.Where(p => Has(Part(p.Value))).Select(p => p.Key).ToList(); if (right.Count == 0) continue;
            var asset = c.Open(e.Name); var ours = (IList)((dynamic)asset.RootObject).EventConnections; int at = c.IndexOf(asset, asset.RootObject);
            foreach (int i in chance.Where(i => !ReferenceEquals(parts[i], parts[right[0]]))) { ((dynamic)ours[i]).Target = ((dynamic)ours[right[0]]).Target; c.Allow(e.Name, $"{at}.EventConnections[{i}].Target"); }
            c.Note("always the same weather");
        }
        string Picker(PointerRef p)
        {
            if (p.Type == PointerRefType.Internal) return p.Internal.GetType().Name; if (p.Type != PointerRefType.External) return ""; var file = Am.GetEbxEntry(p.External.FileGuid); return file == null ? "" : Am.GetEbx(file, true).GetObject(p.External.ClassGuid)?.GetType().Name ?? "";
        }
    }
}
