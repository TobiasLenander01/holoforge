// Rules that every part of the untouched game follows. A mod that breaks one loads fine in tools like Frosty, but crashes the game while the map loads.
using System;
using System.Collections.Generic;
using System.Linq;
using FrostySdk.Ebx;
using FrostySdk.IO;
using FrostySdk.Managers;
using FrostySdk.Resources;

sealed class GameRules
{
    static AssetManager Am => Game.Am;
    readonly HashSet<int> loaded, map; readonly string home;
    static IEnumerable<int> In(AssetEntry e) => e.Bundles.Concat(e.AddedBundles);
    static string Short(string name) => name.Substring(name.LastIndexOf('/') + 1);
    static Exception Crash(string what) => new Exception("This mod would crash the game, so it was not made: " + what + ".");

    // without: a part of the map that is left out.
    public GameRules(string level, string without = null)
    {
        loaded = GameAssets.Loaded(Am.GetEbxEntry(level)); home = level.Substring(0, level.LastIndexOf('/') + 1).ToLower();
        map = new HashSet<int>(Am.EnumerateBundles().Where(b => b.Name.ToLower().Contains(home)).Where(b => without == null || !b.Name.EndsWith("/" + home + without, StringComparison.OrdinalIgnoreCase)).Select(b => Am.GetBundleId(b)));
    }

    // changed: the game's own files with changes. added: new files. brought: files of the game that now load with this map too.
    public void Check(IEnumerable<string> changed, IEnumerable<string> added, IEnumerable<string> brought)
    {
        var fresh = added.Concat(brought).Select(n => Am.GetEbxEntry(n) ?? throw Crash(Short(n) + " is missing")).ToList();
        foreach (var e in fresh) foreach (var id in References(e)) Needs(e, id);
        foreach (string n in changed)
        {
            var e = Am.GetEbxEntry(n); var had = new HashSet<Guid>(Game.Load(n).Dependencies); foreach (var id in References(e)) if (!had.Contains(id)) Needs(e, id);
            if (e.Type == "MeshVariationDatabase") Looks(e);
        }
        // The logic file of an object and its class always load together, though only a name links them.
        foreach (var e in fresh.Where(e => e.Type == "SchematicsAsset")) { var c = GameAssets.ClassOf(e); if (!In(c).Any(loaded.Contains) && !In(e).All(In(c).Contains)) throw Crash("the class of " + Short(e.Name) + " would not load"); }
        Pictures(fresh);
        foreach (var e in fresh.Where(GameAssets.IsModel)) if (!Am.EnumerateEbx("MeshVariationDatabase").Any(l => In(l).Any(In(e).Contains) && Am.GetEbx(l).Dependencies.Contains(e.Guid))) throw Crash(Short(e.Name) + " has no materials on this map");
    }

    // Shader files name their pictures by an inner id, which no tool shows as a reference. One that isn't there crashes the game.
    void Pictures(List<EbxAssetEntry> fresh)
    {
        var own = new Dictionary<Guid, EbxAssetEntry>(); foreach (var e in fresh.Where(e => e.Type.EndsWith("TextureAsset") || e.Type == "TextureArrayAsset")) own[(Guid)((dynamic)Am.GetEbx(e).RootObject).GetInstanceGuid().ExportedGuid] = e;
        foreach (var e in fresh.Where(e => GameAssets.IsModel(e) || e.Type == "ShaderGraph"))
        {
            var r = Am.GetResEntry(e.Type == "ShaderGraph" ? e.Name.ToLower() + "_graph/blocks" : Shaders.BlocksOf(e)); if (r == null) continue;
            foreach (var id in new Depot(Game.ReadAll(Am.GetRes(r)), Meta(r)).Pictures)
            {
                if (!own.TryGetValue(id, out var to) && !GameAssets.Textures.TryGetValue(id, out to)) throw Crash("a picture of " + Short(e.Name) + " does not exist");
                if (!In(to).Any(loaded.Contains) && !(e.AddedBundles.Count > 0 ? e.AddedBundles : e.Bundles).All(In(to).Contains)) throw Crash("the picture " + Short(to.Name) + " of " + Short(e.Name) + " would not load");
            }
        }
    }

    static IEnumerable<Guid> References(EbxAssetEntry e) => Am.GetEbx(e).Dependencies;

    // Whatever a file refers to has to be there when it loads.
    void Needs(EbxAssetEntry from, Guid id)
    {
        var to = Am.GetEbxEntry(id) ?? throw Crash(Short(from.Name) + " needs a file that does not exist");
        if (!In(to).Any(b => loaded.Contains(b) || map.Contains(b)) && !In(from).All(In(to).Contains)) throw Crash(Short(from.Name) + " needs " + Short(to.Name) + ", which would not load");
    }

    // The number of a material belongs to that material alone, and is the name of a block in the settings file of its model.
    static void Looks(EbxAssetEntry list)
    {
        var owner = new Dictionary<long, string>(); int before = ((dynamic)Game.Load(list.Name).RootObject).Entries.Count, i = 0;
        foreach (dynamic row in ((dynamic)Am.GetEbx(list).RootObject).Entries)
        {
            bool isNew = i++ >= before; PointerRef mesh = row.Mesh; HashSet<ulong> names = null; string file = isNew ? ((EbxAssetEntry)Game.Target(mesh)).Name : null;
            foreach (dynamic m in row.Materials)
            {
                long id = (long)m.MaterialId; string who = ((PointerRef)m.Material).External.ToString(); if (owner.TryGetValue(id, out var other) && other != who) throw Crash("two materials have the same number" + (file == null ? "" : ", one of them in " + Short(file)));
                owner[id] = who; if (!isNew || (uint)row.VariationAssetNameHash != 0) continue;
                if (names == null) { var r = Am.GetResEntry(file.ToLower() + "_mesh/blocks") ?? throw Crash(Short(file) + " has no settings"); var d = new Depot(Game.ReadAll(Am.GetRes(r)), Meta(r)); names = new HashSet<ulong>(d.Blocks.Where(b => b.kind == Depot.Kind.Names).Select(b => d.HashOf(b))); }
                if (!names.Contains(unchecked((ulong)id))) throw Crash("the settings of " + Short(file) + " can't be found");
            }
        }
    }
    static byte[] Meta(ResAssetEntry r) => r.ModifiedEntry?.ResMeta ?? r.ResMeta;
}
