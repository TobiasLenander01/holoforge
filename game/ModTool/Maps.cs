// The list for the start screen: every map with its name, planet, description and modes, as the game's own menu shows them.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Frosty.Core;
using FrostySdk.Ebx;
using FrostySdk.IO;
using FrostySdk.Managers;
using FrostySdk.Resources;
using Newtonsoft.Json;

static class Maps
{
    public const int Format = 2;
    static AssetManager Am => Game.Am;

    sealed class Entry { public string level, name, title, planet, description; public List<string> modes = new List<string>(), play = new List<string>(); public bool bare; public int picture = -1; } // play: ids of the modes a new planet can offer. bare: its land can be used without the scenery

    public static void List(string output)
    {
        var texts = Texts(); string T(PointerRef id) { if (id.Type != PointerRefType.Internal) return null; texts.TryGetValue(unchecked((uint)(int)((dynamic)id.Internal).StringHash), out string s); return s; }
        var maps = Am.EnumerateEbx("LevelData").OrderBy(e => e.Name).Where(e => !e.Name.Contains("RootLevel") && !e.Name.EndsWith("/Frontend"))
            .Select(e => new Entry { level = e.Name, name = e.Name.Substring(e.Name.LastIndexOf('/') + 1) }).ToDictionary(m => m.level, StringComparer.OrdinalIgnoreCase);

        Game.Progress(40, "Reading map names");
        var pictures = Am.EnumerateEbx("TextureAsset").Where(e => e.Name.IndexOf("/T_PlanetFronten", StringComparison.OrdinalIgnoreCase) > 0 && !e.Name.Contains("Atmosphere") && !e.Name.Contains("Rings"))
            .ToDictionary(e => Path.GetFileName(Path.GetDirectoryName(e.Name)).ToLower(), e => e);
        var data = new MemoryStream(); var stored = new Dictionary<string, int>(); var images = new List<TextureInfo>(); var infos = new Dictionary<Guid, Entry>();
        foreach (var e in Am.EnumerateEbx("LevelInformationAsset").OrderBy(e => e.Name.Length))
        {
            dynamic info = Am.GetEbx(e, true).RootObject; if (!maps.TryGetValue((string)info.LevelId, out var map)) continue;
            infos[e.Guid] = map; if (map.title != null) continue;
            map.title = T(info.LevelName); map.description = T(info.LevelDescription); var planet = Game.Target(info.Planet); if (planet == null) continue;
            map.planet = T(((dynamic)Am.GetEbx(planet, true).RootObject).PlanetName);
            string key = ((string)planet.Name).Substring(((string)planet.Name).LastIndexOf('/') + 1).ToLower(); key = key == "yavin" ? "yavin4" : key == "deathstar02" ? "deathstarii" : key == "endor_02" ? "endor" : key == "jabbaspalace" ? "tatooine" : key;
            if (!stored.TryGetValue(key, out int at)) stored[key] = at = pictures.TryGetValue(key, out var p) ? Picture(p, images, data) : -1;
            map.picture = at;
        }
        foreach (var e in Am.EnumerateEbx("GameModeInformationAsset"))
        {
            dynamic mode = Am.GetEbx(e, true).RootObject; string name = T(mode.GameModeName); if (string.IsNullOrWhiteSpace(name)) continue;
            foreach (PointerRef l in mode.Levels) if (l.Type == PointerRefType.External && infos.TryGetValue(l.External.FileGuid, out Entry map) && !map.modes.Contains(name)) map.modes.Add(name);
        }
        Game.Progress(70, "Reading game modes"); foreach (var m in maps.Values) { m.play = Play(m.level); m.bare = m.play.Count > 0 && NewMaps.Scenery(Am.GetEbxEntry(m.level)) != null; }
        File.WriteAllBytes(Path.ChangeExtension(output, ".bin"), data.ToArray());
        File.WriteAllText(output, JsonConvert.SerializeObject(new { format = Format, game = App.FileSystem.Head, pictures = images, maps = maps.Values }));
        Game.Progress(100, $"Found {maps.Count} maps");
    }

    // The modes that both the level and the menus know.
    static Dictionary<string, HashSet<string>> offered;
    public static List<string> Play(string level)
    {
        if (offered == null)
        {
            offered = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase); var names = new Dictionary<Guid, string>(); foreach (var e in Am.EnumerateEbx("LevelInformationAsset").Where(e => !e.IsAdded)) names[e.Guid] = (string)((dynamic)Am.GetEbx(e, true).RootObject).LevelId;
            foreach (var e in Am.EnumerateEbx("GameModeInformationAsset")) { dynamic r = Am.GetEbx(e, true).RootObject; foreach (PointerRef p in r.Levels) if (p.Type == PointerRefType.External && names.TryGetValue(p.External.FileGuid, out var n)) { if (!offered.TryGetValue(n, out var l)) offered[n] = l = new HashSet<string>(); l.Add((string)r.GameModeId); } }
        }
        var about = Am.GetEbxEntry(level + "/description"); return about == null || !offered.TryGetValue(level, out var menu) ? new List<string>() : NewMaps.Modes(Am.GetEbx(about, true).RootObject).Where(m => menu.Contains(m) && !NewMaps.IsOffline(m)).ToList();
    }

    static int Picture(EbxAssetEntry entry, List<TextureInfo> images, MemoryStream output)
    {
        try
        {
            dynamic asset = Am.GetEbx(entry, true).RootObject; var t = Am.GetResAs<Texture>(Am.GetResEntry((ulong)asset.Resource)); string format = t.PixelFormat; byte[] data = Game.ReadAll(t.Data);
            int mip = 0, w = t.Width, h = t.Height; while (mip < t.MipCount - 1 && Math.Max(w, h) > 512) { mip++; w /= 2; h /= 2; }
            long at = 0; for (int k = 0; k < mip; k++) at += (long)t.MipSizes[k]; int block = format.StartsWith("BC1") ? 8 : 16, size = (w + 3) / 4 * ((h + 3) / 4) * block;
            if (!format.StartsWith("BC1") && !format.StartsWith("BC3") && !format.StartsWith("BC7")) throw new Exception("format " + format);
            images.Add(new TextureInfo { offset = (int)output.Position, size = size, width = w, height = h, format = format.Substring(0, 3) }); output.Write(data, (int)at, size); return images.Count - 1;
        }
        catch (Exception e) { Console.Error.WriteLine($"Skipped picture {entry.Name}: {e.Message}"); return -1; }
    }

    // English menu texts by id.
    static Dictionary<uint, string> Texts()
    {
        var all = new Dictionary<uint, string>();
        foreach (var e in Am.EnumerateEbx("LocalizationAsset")) foreach (PointerRef p in ((dynamic)Am.GetEbx(e, true).RootObject).LocalizedTexts)
        {
            var file = Game.Target(p); if (file == null) continue; dynamic text = Am.GetEbx(file, true).RootObject; if (text.Language.ToString() != "LanguageFormat_English") continue;
            var letters = new List<ushort>(); var table = Am.GetChunkEntry((Guid)text.HistogramChunk); var body = Am.GetChunkEntry((Guid)text.BinaryChunk); if (table == null || body == null) continue;
            using (var r = new NativeReader(Am.GetChunk(table))) { r.ReadUInt(); uint size = r.ReadUInt(); r.ReadUInt(); for (int i = 0; i < size / 2; i++) letters.Add(r.ReadUShort()); }
            var d = Game.ReadAll(Am.GetChunk(body)); if (BitConverter.ToUInt32(d, 0) != 0x39000) continue;
            uint list = BitConverter.ToUInt32(d, 12), strings = BitConverter.ToUInt32(d, 16);
            for (uint at = list + 8; at < strings + 8; at += 8)
            {
                var s = new System.Text.StringBuilder(); int j = (int)(strings + BitConverter.ToUInt32(d, (int)at + 4) + 8);
                for (; d[j] != 0; j++) { if (d[j] < 0x80) { s.Append((char)d[j]); continue; } ushort c = letters[d[j]]; if (c >= 0x80) s.Append((char)c); else if (d[++j] >= 0x80) s.Append((char)letters[d[j] - 0x80 + (c << 7)]); }
                all[BitConverter.ToUInt32(d, (int)at)] = s.ToString();
            }
        }
        return all;
    }
}
