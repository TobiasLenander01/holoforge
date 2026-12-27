// Every piece of music that can play on a map: found by following the game's own links, replaced or silenced one by one.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Frosty.Core;
using FrostySdk;
using FrostySdk.Ebx;
using FrostySdk.IO;
using FrostySdk.Managers;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

sealed class MusicFeature : Feature
{
    public override string Key => "music";
    static AssetManager Am => Game.Am;

    sealed class Group { public string id, name, info; }
    [JsonObject(ItemNullValueHandling = NullValueHandling.Ignore, ItemRequired = Required.Default)]
    sealed class Track
    {
        public string id, name, group; public double seconds; public double[] loop; public List<Guid> chunks = new List<Guid>();
        public int kb; public bool shared; public int maps; public List<int> modes; public int? offset, pool; public bool? @long;
    }
    sealed class Edit { public string file, same; public double start; public double volume = 1; public bool silent, @long; }

    static readonly Group[] Groups =
    {
        new Group { id = "start", name = "Round start", info = "Plays once when a match or a phase begins." },
        new Group { id = "action", name = "Action", info = "The game picks one of these in heated moments." },
        new Group { id = "high", name = "Background, high intensity", info = "Plays all match long. The game picks the next track at random, after a pause of up to 10 seconds." },
        new Group { id = "medium", name = "Background, medium intensity", info = "Plays all match long. The game picks the next track at random, after a pause of up to 10 seconds." },
        new Group { id = "tension", name = "Tension", info = "Plays when the end of the match is close." },
        new Group { id = "progress", name = "Objective in progress", info = "Repeats while an objective is being taken." },
        new Group { id = "phase", name = "Phase change", info = "Plays between two phases of a match." },
        new Group { id = "end", name = "Win and lose", info = "Plays when the match is over." },
        new Group { id = "loading", name = "Loading screen", info = "Plays on the loading screen and while waiting for players." },
        new Group { id = "cues", name = "Short cues", info = "Short signals when an objective is won or lost." },
        new Group { id = "hero", name = "Heroes", info = "Short themes when a player becomes a hero." },
        new Group { id = "world", name = "Music in the map", info = "Comes from a place in the map, such as a band." },
        new Group { id = "menu", name = "Menu medley", info = "One long recording with the menu themes." },
        new Group { id = "other", name = "Other music", info = "Other music this map can play." },
    };

    static readonly (string, string)[] Modes =
    {
        ("mode1", "Supremacy"), ("mode9", "Co-op"), ("fantasybattle", "Galactic Assault"), ("planetarymissions", "Strike"), ("teamdeathmatch_online", "Blast"), ("teamdeathmatch_skirmish", "Arcade"),
        ("heroarena", "Heroes vs. Villains"), ("heroesvsvillains", "Heroes vs. Villains"), ("heroesversusvillains", "Heroes vs. Villains"), ("mode6", "Hero Showdown"), ("mode3", "Ewok Hunt"), ("mode5", "Hero Starfighters"), ("spacebattles", "Starfighter Assault"),
    };

    static string Short(string name) => name.Substring(name.LastIndexOf('/') + 1);
    static string Home(string name) => name.Substring(0, name.LastIndexOf('/') + 1).ToLower();
    static bool IsMusic(EbxAssetEntry e) => e.Type.EndsWith("WaveAsset") && Regex.IsMatch(e.Name, "/music/", RegexOptions.IgnoreCase) && !e.Name.EndsWith("silence") && !e.Name.EndsWith("_Credits");
    static readonly Regex Stop = new Regex("WaveAsset|MeshAsset|TextureAsset|^LevelData|^SubWorldData|MixerAsset|EffectBlueprint|ObjectBlueprint|Registry|Database");
    const string LoadingPlayer = "Sound/Music/Loading/SW02_Music_Loading_Player";

    // ---------- which music belongs to the map ----------

    sealed class Found { public EbxAssetEntry wave; public HashSet<string> modes = new HashSet<string>(); public HashSet<string> maps; }

    static int PlanetIndex(string level)
    {
        foreach (var e in Am.EnumerateEbx("LevelInformationAsset"))
        {
            dynamic info = Am.GetEbx(e, true).RootObject; if (!string.Equals((string)info.LevelId, level, StringComparison.OrdinalIgnoreCase)) continue;
            EbxAssetEntry planet = Game.Target(info.Planet); if (planet != null) return (int)((dynamic)Am.GetEbx(planet, true).RootObject).PlanetIndex;
        }
        return -1;
    }

    // Players that switch between the planets' loading music: the planet's number picks the track.
    static void Switchers(EbxAssetEntry player, Action<List<EbxAssetEntry>> each)
    {
        foreach (dynamic o in Am.GetEbx(player, true).Objects)
        {
            if (((object)o).GetType().Name != "WaveSwitcherNodeData") continue;
            var list = new List<EbxAssetEntry>(); foreach (var w in o.Waves) list.Add(Game.Target(w));
            if (list.Count(w => w != null && w.Name.Contains("_Loading_")) > 4) each(list);
        }
    }

    static List<Found> Find(string level, IEnumerable<EbxAssetEntry> more)
    {
        string home = Home(level); int planet = PlanetIndex(level); bool space = level.ToLower().Contains("/space/");
        var found = new Dictionary<Guid, Found>(); var players = new HashSet<EbxAssetEntry>(); var supremacy = new HashSet<string>();
        Found Add(EbxAssetEntry wave, string mode) { if (!found.TryGetValue(wave.Guid, out var f)) found[wave.Guid] = f = new Found { wave = wave }; if (mode != null) f.modes.Add(mode); return f; }

        foreach (var start in Am.EnumerateEbx().Where(e => (e.Type == "LevelData" || e.Type == "SubWorldData") && e.Name.ToLower().StartsWith(home)).Concat(more).Distinct())
        {
            string key = Short(start.Name).ToLower(), mode = Modes.FirstOrDefault(m => m.Item1 == key).Item2;
            var seen = new HashSet<Guid> { start.Guid }; var todo = new Stack<EbxAssetEntry>(); todo.Push(start);
            while (todo.Count > 0) foreach (var id in todo.Pop().DependentAssets)
            {
                if (!seen.Add(id)) continue; var e = Am.GetEbxEntry(id); if (e == null) continue;
                if (IsMusic(e)) Add(e, mode);
                else if (!Stop.IsMatch(e.Type)) { todo.Push(e); if (e.Type == "SoundPatchAsset" && e.Name.ToLower().Contains("/music/")) { players.Add(e); if (e.Name.EndsWith("Titan_Player") && mode != null) supremacy.Add(mode); } }
            }
        }

        // Loading music: only this planet's.
        var loading = Am.GetEbxEntry(LoadingPlayer); if (planet >= 0 && loading != null) players.Add(loading);
        var mine = new HashSet<Guid>(); var others = new HashSet<Guid>();
        foreach (var p in players) Switchers(p, list =>
        {
            foreach (var w in list) if (w != null) others.Add(w.Guid);
            if (planet >= 0 && planet < list.Count && list[planet] != null && IsMusic(list[planet]) && (space || !list[planet].Name.Contains("SpaceBattles"))) mine.Add(list[planet].Guid);
        });
        foreach (var id in others) if (!mine.Contains(id)) found.Remove(id);
        foreach (var id in mine) Add(Am.GetEbxEntry(id), null).modes.Clear();
        if (planet >= 0 && loading != null) foreach (var id in loading.DependentAssets) { var e = Am.GetEbxEntry(id); if (e != null && IsMusic(e) && !others.Contains(id)) Add(e, null); }

        foreach (var f in found.Values) if (f.modes.Count == 0 && f.wave.Name.Contains("/Titan/")) f.modes.UnionWith(supremacy);
        Maps(found.Values.ToList()); // before loading music, which every map refers to through one player
        var planets = new Dictionary<string, int>();
        foreach (var e in Am.EnumerateEbx("LevelInformationAsset")) { dynamic info = Am.GetEbx(e, true).RootObject; EbxAssetEntry p = Game.Target(info.Planet); if (p != null) planets[(string)info.LevelId] = (int)((dynamic)Am.GetEbx(p, true).RootObject).PlanetIndex; }
        foreach (var f in found.Values) if (mine.Contains(f.wave.Guid)) f.maps = new HashSet<string>(planets.Where(p => p.Value == planet).Select(p => p.Key), StringComparer.OrdinalIgnoreCase);
            else if (planet >= 0 && loading.DependentAssets.Contains(f.wave.Guid)) f.maps = new HashSet<string>(planets.Keys, StringComparer.OrdinalIgnoreCase);
        return found.Values.ToList();
    }

    // The other way round: which maps lead to each piece of music.
    static void Maps(List<Found> found)
    {
        var back = new Dictionary<Guid, List<EbxAssetEntry>>();
        foreach (var e in Am.EnumerateEbx()) if (!Stop.IsMatch(e.Type) || e.Type == "LevelData" || e.Type == "SubWorldData") foreach (var d in e.DependentAssets) { if (!back.TryGetValue(d, out var l)) back[d] = l = new List<EbxAssetEntry>(); l.Add(e); }
        var levels = Am.EnumerateEbx("LevelData").Select(e => (home: Home(e.Name), name: e.Name)).OrderByDescending(l => l.home.Length).ToList();
        var known = new Dictionary<string, HashSet<string>>();
        foreach (var f in found)
        {
            if (!back.TryGetValue(f.wave.Guid, out var parents)) { f.maps = new HashSet<string>(); continue; }
            string key = string.Join(",", parents.Select(p => p.Guid).OrderBy(g => g));
            if (!known.TryGetValue(key, out var maps))
            {
                known[key] = maps = new HashSet<string>(); var seen = new HashSet<Guid>(); var todo = new Stack<EbxAssetEntry>(parents);
                while (todo.Count > 0)
                {
                    var e = todo.Pop(); if (!seen.Add(e.Guid)) continue;
                    if (e.Type == "LevelData" || e.Type == "SubWorldData") { string n = e.Name.ToLower(), map = levels.FirstOrDefault(l => n.StartsWith(l.home)).name; if (map != null) maps.Add(map); }
                    else if (back.TryGetValue(e.Guid, out var up)) foreach (var u in up) todo.Push(u);
                }
            }
            f.maps = maps;
        }
    }

    // ---------- what is inside a sound file ----------

    sealed class Piece { public int first, count, loopFirst, loopLast; }
    sealed class Sound // one chunk of a wave asset
    {
        public Guid chunk; public int index, offset; public List<Piece> pieces = new List<Piece>(); public float[] lengths; public uint[] starts; // lengths and starts of all segments of the asset
        public IEnumerable<int> Segments => pieces.SelectMany(p => Enumerable.Range(p.first, p.count)).Distinct().OrderBy(i => starts[i]);
        public double Seconds => Segments.Sum(i => (double)lengths[i]);
    }

    static ResAssetEntry TableOf(EbxAssetEntry wave) => Am.GetResEntry(wave.Name.ToLower());

    static List<Sound> Sounds(EbxAssetEntry wave, dynamic root)
    {
        var list = new List<Sound>(); foreach (dynamic c in root.Chunks) list.Add(new Sound { chunk = (Guid)c.ChunkId, index = list.Count });
        if (list.Count == 0) return list;
        if (wave.Type == "NewWaveAsset")
        {
            var t = new WaveTable(Game.ReadAll(Am.GetRes(TableOf(wave)))); float[] lengths = t.Lengths; uint[] starts = t.Offsets;
            foreach (var v in t.All()) list[v.Chunk].pieces.Add(new Piece { first = v.First, count = v.Count, loopFirst = v.LoopFirst, loopLast = v.LoopLast });
            foreach (var s in list) { s.lengths = lengths; s.starts = starts; }
        }
        else
        {
            var lengths = new List<float>(); var starts = new List<uint>(); foreach (dynamic s in root.Segments) { lengths.Add((float)s.SegmentLength); starts.Add((uint)s.SamplesOffset); }
            foreach (dynamic v in root.RuntimeVariations) { var s = list[(int)v.ChunkIndex]; s.pieces.Add(new Piece { first = (int)v.FirstSegmentIndex, count = (int)v.SegmentCount, loopFirst = (int)v.FirstLoopSegmentIndex, loopLast = (int)v.LastLoopSegmentIndex }); s.offset = Math.Max(s.offset, (int)v.PersistentDataSize); }
            foreach (var s in list) { s.lengths = lengths.ToArray(); s.starts = starts.ToArray(); }
        }
        return list;
    }

    // ---------- import ----------

    static (string group, string name) Label(string path)
    {
        string n = Short(path), p = path.ToLower(), last = Regex.Replace(n, @"^.*Music_|^SW\d+\w*?_", ""); bool Is(string s) => Regex.IsMatch(p, s);
        if (Is("/hero/")) { var m = Regex.Match(path, "/Hero/([^/]+)/", RegexOptions.IgnoreCase); string who = Regex.Replace(m.Groups[1].Value, "(?<=[a-z])(?=[A-Z])", " "); return ("hero", who + (Is("introshort") ? ", short arrival" : Is("intro") ? ", arrival" : ", leaving")); }
        if (Is("medley")) return ("menu", "Menu medley");
        if (Is("loading_lobby")) return ("loading", "Waiting for players");
        if (Is("loading")) { var m = Regex.Match(n, "SpaceBattles_([A-Za-z]+)_Loading|_Loading_([A-Za-z]+)"); return ("loading", "Loading screen, " + (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)); }
        if (Is("highintensity")) return ("high", "High intensity"); if (Is("mediumintensity")) return ("medium", "Medium intensity");
        if (Is("eor_win|victory|win_\\d|win_nond|rebelwin")) return ("end", "Win"); if (Is("eor_lose|defeat")) return ("end", "Lose"); if (Is("eor_draw")) return ("end", "Draw"); if (Is("eor_tension")) return ("tension", "Tension"); if (Is("eor")) return ("end", "Match over");
        if (Is("roundstart|gamestarted")) return ("start", "Round start"); if (Is("initialspawn")) return ("start", "First spawn"); if (Is("hvv_\\w*intro|duel_01")) return ("start", "Duel intro");
        if (Is("tension")) return ("tension", Is("intro") ? "Tension, intro" : "Tension"); if (Is("phaseprogression")) return ("phase", "Phase change"); if (Is("phase\\w*nearcomplete")) return ("progress", "Phase nearly over"); if (Is("phase\\w*complete")) return ("phase", "Phase over");
        if (Is("progress_loop|progressloop")) return ("progress", "In progress"); if (Is("posend")) return ("cues", "Objective won"); if (Is("negend")) return ("cues", "Objective lost"); if (Is("stingerpos")) return ("cues", "Good news"); if (Is("stingerneg")) return ("cues", "Bad news"); if (Is("mutual")) return ("cues", "Neutral news");
        if (Is("titan_\\w*action|swells|firstkill")) return ("action", Is("swells") ? "Swell" : "Action"); if (Is("progress|reinforcements|playerdeath|spotted")) return ("cues", Is("playerdeath") ? "Player defeated" : Is("reinforcements") ? "Reinforcements" : "Progress cue");
        if (Is("/music/inworld|/planets/")) return ("world", Is("ewok") ? "Ewok feast" : Is("jabba") ? "Palace band" : "Music in the map");
        return ("other", Regex.Replace(last, "_(VAR_)?\\d+$", "").Replace('_', ' '));
    }

    public override object Import(ImportContext c)
    {
        var found = Find(c.level.Name, c.scene.layers.Select(l => Am.GetEbxEntry(l.file)).Where(e => e != null && (e.Type == "SubWorldData" || e.Type == "LevelData")));
        var modes = found.SelectMany(f => f.modes).Distinct().OrderBy(m => Array.FindIndex(Modes, x => x.Item2 == m)).ToList(); var maps = found.SelectMany(f => f.maps).Distinct().OrderBy(m => m).ToList();
        var shares = new List<List<int>>(); var pools = new List<HashSet<int>>(); var tracks = new List<Track>(); var used = new HashSet<Guid>();
        int Order(string g) => Array.FindIndex(Groups, x => x.id == g);
        foreach (var f in found.Select(f => (f, label: Label(f.wave.Name))).OrderBy(x => Order(x.label.group)).ThenBy(x => x.f.wave.Name.Contains("/Titan/") ? 0 : x.label.name.StartsWith("Waiting") ? 2 : 1).ThenBy(x => x.f.wave.Name, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var wave = f.f.wave; object root = Am.GetEbx(wave, true).RootObject; var sounds = Sounds(wave, root).Where(s => s.pieces.Count > 0 && Am.GetChunkEntry(s.chunk) != null && used.Add(s.chunk)).ToList(); if (sounds.Count == 0) continue;
                var share = f.f.maps.Select(m => maps.IndexOf(m)).OrderBy(i => i).ToList(); int at = shares.FindIndex(s => s.SequenceEqual(share)); if (at < 0) { at = shares.Count; shares.Add(share); }
                bool shared = f.f.maps.Any(m => !string.Equals(m, c.level.Name, StringComparison.OrdinalIgnoreCase));
                Track Make(string part) => new Track { id = wave.Name + ":" + part, name = f.label.name, group = f.label.group, shared = shared, maps = at, modes = f.f.modes.Count == 0 ? null : f.f.modes.Select(m => modes.IndexOf(m)).OrderBy(i => i).ToList() };
                if (sounds.Count > 16 && wave.Type == "SoundWaveAsset") { var t = Make("*"); t.seconds = Math.Round(sounds.Sum(s => s.Seconds), 1); t.kb = sounds.Sum(s => Size(root, s.index)) / 1024; t.chunks.AddRange(InOrder(sounds, root)); tracks.Add(t); continue; } // one recording cut into many small files
                foreach (var s in sounds)
                {
                    var t = Make(s.index.ToString()); t.seconds = Math.Round(s.Seconds, 1); t.chunks.Add(s.chunk); t.kb = Size(root, s.index) / 1024; if (s.offset > 0) t.offset = s.offset;
                    var loop = s.pieces.FirstOrDefault(p => p.loopLast > 0); if (loop != null && s.pieces.Count == 1) t.loop = new[] { Math.Round(Enumerable.Range(loop.first, loop.loopFirst).Sum(i => (double)s.lengths[i]), 2), Math.Round(Enumerable.Range(loop.first, loop.loopLast + 1).Sum(i => (double)s.lengths[i]), 2) };
                    if (t.seconds >= 30 && s.offset == 0 && Longer(wave, root, s, 4000000, 600, null)) t.@long = true;
                    if ((t.group == "high" || t.group == "medium") && Simple(wave, sounds)) { t.pool = pools.FindIndex(p => p.SetEquals(wave.Bundles)); if (t.pool < 0) { t.pool = pools.Count; pools.Add(new HashSet<int>(wave.Bundles)); } }
                    tracks.Add(t);
                }
            }
            catch (Exception e) { Console.Error.WriteLine($"Skipped music {f.f.wave.Name}: {e.Message}"); }
        }
        foreach (var same in tracks.GroupBy(t => t.name)) if (same.Count() > 1) { int n = 1; foreach (var t in same) t.name += " " + n++; }
        if (tracks.Count == 0) return null;
        return new { modes, maps, shares, groups = Groups.Where(g => tracks.Any(t => t.group == g.id)), tracks };
    }

    static int Size(dynamic root, int chunk) => (int)(uint)root.Chunks[chunk].ChunkSize;
    static bool Simple(EbxAssetEntry wave, List<Sound> sounds) => wave.Type == "SoundWaveAsset" && sounds.Count == 1 && sounds[0].pieces.Count == 1 && sounds[0].pieces[0].count == 1 && sounds[0].lengths.Length == 1 && sounds[0].offset == 0;

    static IEnumerable<Guid> InOrder(List<Sound> sounds, dynamic root)
    {
        var order = new List<int>(); foreach (dynamic v in root.RuntimeVariations) if (!order.Contains((int)v.ChunkIndex)) order.Add((int)v.ChunkIndex);
        return sounds.OrderBy(s => order.IndexOf(s.index)).Select(s => s.chunk);
    }

    // ---------- export ----------

    public override void Export(ExportContext c, JToken edits)
    {
        var list = edits["tracks"]?.ToObject<Dictionary<string, Edit>>(); if (list == null || list.Count == 0) return;
        var known = ((JObject)c.scene.features["music"])["tracks"].ToObject<List<Track>>().ToDictionary(t => t.id);
        foreach (var e in list)
        {
            if (!known.ContainsKey(e.Key)) throw new Exception("This project changes music that this map doesn't have. Load the map from the game again.");
            if (e.Value == null || !e.Value.silent && string.IsNullOrEmpty(e.Value.file) && string.IsNullOrEmpty(e.Value.same)) throw new Exception($"Choose a music file for \"{known[e.Key].name}\".");
            if (double.IsNaN(e.Value.start) || e.Value.start < 0 || e.Value.start > 36000 || double.IsNaN(e.Value.volume) || e.Value.volume < 0 || e.Value.volume > 4) throw new Exception($"The settings of \"{known[e.Key].name}\" are not valid.");
        }
        foreach (var e in list.Where(e => !e.Value.silent && !string.IsNullOrEmpty(e.Value.same)))
            if (known[e.Key].pool == null || !list.TryGetValue(e.Value.same, out var from) || from.silent || !string.IsNullOrEmpty(from.same) || known[e.Value.same].pool != known[e.Key].pool) throw new Exception($"\"{known[e.Key].name}\" cannot play the sound of another track.");
        int done = 0, copies = 0, replaced = 0, silent = 0, longer = 0; double worst = 99; long total = 0; string open = null; Music.Song song = null; var songs = new Dictionary<int, Music.Song>();
        bool Same(Edit e) => !e.silent && !string.IsNullOrEmpty(e.same);
        foreach (var e in list.Where(e => !Same(e.Value)).OrderBy(e => e.Value.silent ? "" : e.Value.file, StringComparer.Ordinal).ThenBy(e => e.Key, StringComparer.Ordinal))
        {
            var track = known[e.Key]; var edit = e.Value; Game.Progress(25 + 40 * done++ / list.Count, (edit.silent ? "Silencing " : "Converting ") + track.name);
            if (!edit.silent && open != edit.file) { songs.Clear(); open = edit.file; }
            var wave = Am.GetEbxEntry(e.Key.Substring(0, e.Key.LastIndexOf(':'))); object root = Am.GetEbx(wave, true).RootObject; var sounds = Sounds(wave, root); double at = edit.start;
            foreach (var id in track.chunks)
            {
                var s = sounds.FirstOrDefault(x => x.chunk == id) ?? throw new Exception("The game's music has changed. Load the map from the game again."); if (c.HasChunk(id)) continue;
                byte[] data = Game.ReadAll(Am.GetChunk(Am.GetChunkEntry(id))); int size = data.Length; var look = Music.Look(data, s.offset); if (look.Parts.Count != s.Segments.Count()) throw new Exception($"\"{track.name}\" has an unknown layout.");
                if (edit.silent) { Music.Fill(data, s.offset, Pieces(s, look), null, 0, 0, 0); c.Chunk(id, data); total += size; continue; }
                if (!songs.TryGetValue(look.Rate, out song)) songs[look.Rate] = song = new Music.Song(Music.Read(c.UserFile(edit.file), look.Rate), look.Rate);
                double loud = Music.LoudnessOf(data, s.offset); long from = (long)(at * look.Rate);
                if (edit.@long && track.@long == true)
                {
                    long want = Math.Min(song.Length - from % song.Length, look.Rate * 900L), extra = want - look.Samples;
                    if (extra > look.Rate)
                    {
                        int last = look.Parts.Count - 1; look.Parts[last] += extra; look.Samples += extra; data = Music.Blank(look.Channels, look.Rate, look.Parts);
                        if (!Longer(wave, root, s, data.Length, (float)(look.Parts[last] / (double)look.Rate), c)) throw new Exception($"\"{track.name}\" cannot be made longer."); longer++;
                    }
                }
                worst = Math.Min(worst, Music.Fill(data, s.offset, Pieces(s, look), song, from, edit.volume, loud)); at += look.Samples / (double)look.Rate;
                var check = Music.Look(data, s.offset); if (!check.Parts.SequenceEqual(look.Parts) || check.Channels != look.Channels) throw new Exception($"\"{track.name}\" was not written correctly.");
                c.Chunk(id, data); total += data.Length;
            }
            if (edit.silent) silent++; else replaced++;
            if (total > 1500L << 20) throw new Exception("There is too much new music for one mod. Silence some tracks, or replace fewer.");
        }
        // Several tracks that play one file: the mod holds the song once.
        foreach (var e in list.Where(e => Same(e.Value)))
        {
            string name = e.Key.Substring(0, e.Key.LastIndexOf(':')), other = e.Value.same.Substring(0, e.Value.same.LastIndexOf(':')); EbxAsset asset = c.Open(name); dynamic to = asset.RootObject, source = c.Open(other).RootObject; int i = c.IndexOf(asset, asset.RootObject);
            dynamic a = to.Chunks[0], b = source.Chunks[0], p = to.Segments[0], q = source.Segments[0]; a.ChunkId = b.ChunkId; a.ChunkSize = b.ChunkSize; p.SegmentLength = q.SegmentLength; to.Chunks[0] = a; to.Segments[0] = p; c.Allow(name, i + ".Chunks[0]"); c.Allow(name, i + ".Segments[0].SegmentLength"); copies++;
        }
        if (worst < 10) throw new Exception($"The music lost too much quality ({worst:F0} dB). Try a different file.");
        if (replaced > 0) c.Note(replaced == 1 ? "1 music track replaced" : replaced + " music tracks replaced"); if (silent > 0) c.Note(silent == 1 ? "1 music track silenced" : silent + " music tracks silenced");
        if (copies > 0) c.Note(copies + " play the same song (new, please test in a match)");
        if (longer > 0) c.Note(longer + " made longer (new, please test in a match)");
    }

    static List<Music.Piece> Pieces(Sound s, Music.Layout look)
    {
        var from = new Dictionary<int, long>(); var to = new Dictionary<int, long>(); long at = 0; int k = 0; foreach (int i in s.Segments) { from[i] = at; at += look.Parts[k++]; to[i] = at; }
        var list = new List<Music.Piece>();
        foreach (var p in s.pieces)
        {
            bool joined = Enumerable.Range(p.first, p.count - 1).All(i => to[i] == from[i + 1]);
            if (joined) list.Add(new Music.Piece { Start = from[p.first], End = to[p.first + p.count - 1], Loop = p.loopLast > 0 ? from[p.first + p.loopFirst] : 0, LoopEnd = p.loopLast > 0 ? to[p.first + p.loopLast] : 0 });
            else foreach (int i in Enumerable.Range(p.first, p.count)) list.Add(new Music.Piece { Start = from[i], End = to[i] });
        }
        return list.GroupBy(p => p.Start).Select(g => g.First()).OrderBy(p => p.Start).ToList();
    }

    // Makes the last part of a file longer. c null: only answers whether that is possible.
    static bool Longer(EbxAssetEntry wave, dynamic root, Sound s, int size, float seconds, ExportContext c)
    {
        int last = s.Segments.Last(); if (s.pieces.Count != 1 || last != s.pieces[0].first + s.pieces[0].count - 1) return false;
        if (s.pieces[0].loopLast > 0 && s.pieces[0].loopLast != s.pieces[0].count - 1) return false; // an ending after the repeats
        WaveTable table = null; ResAssetEntry res = null;
        if (wave.Type == "NewWaveAsset") { res = TableOf(wave); table = new WaveTable(c != null && c.Open(wave.Name) != null && tables.TryGetValue(wave.Name, out var made) ? made : Game.ReadAll(Am.GetRes(res))); if (!table.SetLength(s.index, size, last, seconds)) return false; }
        if (c == null) return true;
        var asset = c.Open(wave.Name); dynamic to = asset.RootObject; int i = c.IndexOf(asset, asset.RootObject); dynamic chunk = to.Chunks[s.index]; chunk.ChunkSize = (uint)size; to.Chunks[s.index] = chunk; c.Allow(wave.Name, $"{i}.Chunks[{s.index}].ChunkSize");
        if (table != null) { tables[wave.Name] = table.Data; c.Res(res.Name, table.Data); return true; }
        dynamic segment = to.Segments[last]; segment.SegmentLength = seconds; to.Segments[last] = segment; c.Allow(wave.Name, $"{i}.Segments[{last}].SegmentLength"); return true;
    }
    static readonly Dictionary<string, byte[]> tables = new Dictionary<string, byte[]>();

    // ---------- listening ----------

    // music dump <folder> <id,id,...>: raw sound files as <id>.xas, for xas.js. Files that exist are kept.
    public override void Command(string[] a)
    {
        if (a.Length < 3 || a[0] != "dump") throw new Exception("Usage: music dump <folder> <chunk id,chunk id,...>");
        Directory.CreateDirectory(a[1]); int n = 0;
        foreach (string text in a[2].Split(',', ';'))
        {
            if (!Guid.TryParse(text, out var id)) throw new Exception("Not a sound id: " + text);
            string file = Path.Combine(a[1], id + ".xas"); if (File.Exists(file)) { n++; continue; }
            var entry = Am.GetChunkEntry(id) ?? throw new Exception("That sound is not in the game."); byte[] data = Game.ReadAll(Am.GetChunk(entry));
            File.WriteAllBytes(file + ".tmp", data); File.Move(file + ".tmp", file); n++;
        }
        Game.Progress(100, n + " sounds ready");
    }
}
