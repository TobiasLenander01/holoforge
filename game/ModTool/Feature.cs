// Each editing tool (music, light, ground, ...) is a feature: one class in its own Feature.*.cs file.
// A feature describes what the map has when it is loaded, and applies the user's changes when a mod is made.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FrostySdk.IO;
using FrostySdk.Managers;
using Newtonsoft.Json.Linq;

abstract class Feature
{
    public abstract string Key { get; }                              // name in scene.features and in the project's features
    public abstract object Import(ImportContext c);                  // JSON for the editor, or null if the map has nothing to edit
    public abstract void Export(ExportContext c, JToken edits);      // called only when the project has changes for this key
    public virtual void Command(string[] args) => throw new Exception("Nothing to do.");  // ModTool feature <frosty> <game> <key> <args...>

    public static readonly Feature[] All = { new MusicFeature(), new PlanetFeature(), new WaterFeature(), new TexturesFeature(), new GroundFeature(), new BoundaryFeature(), new LightFeature(), new ModelsFeature(), new AssetsFeature() };
}

sealed class ImportContext
{
    public Scene scene; public string folder, home; public EbxAssetEntry level;
    public HashSet<int> bundles;                                     // the bundles of the level's own files
    public Dictionary<Guid, int> previews;                           // texture asset -> index in scene.textures
    public Func<Guid, int> Preview;                                  // the same, but adds the picture when it isn't there yet; -1 when it can't be shown
    public Func<Guid, Guid> TextureFile;                             // inner texture id, as shader settings use it -> texture asset (empty when it isn't in the level's bundles)
    public bool Holds(int bundle) => !scene.bare || level.Bundles.Contains(bundle); // on bare land, new objects go to the part that is always there: the others belong to a game mode
    public string FileFor(string name) => Path.Combine(folder, name); // extra files the editor may fetch, e.g. "ground.bin"
}

sealed class ExportContext
{
    readonly Exporter exporter; readonly string projectFiles;
    public readonly Scene scene; public readonly string folder;      // the loaded map
    public readonly Dictionary<string, string> ClonedVe = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // original VE -> per-planet cloned VE
    public readonly HashSet<Guid> ReplacedTextures = new HashSet<Guid>();
    public ExportContext(Exporter exporter, Scene scene, string folder, string projectFiles) { this.exporter = exporter; this.scene = scene; this.folder = folder; this.projectFiles = projectFiles; }

    public bool Skip(string kind) => exporter.Skip(kind); public int Fade => exporter.Fade; public bool MeshGround; // the ground of the map lies hidden below one of meshes

    // Where an object of the map ends up, null when the user removed it.
    public float[] Placed(int i) => exporter.Placed(i);

    // A file the user added to the project. Names only, never paths.
    public string UserFile(string name)
    {
        if (string.IsNullOrEmpty(name) || name != Path.GetFileName(name)) throw new Exception("A file name in the project is not valid.");
        string path = Path.Combine(projectFiles, name); if (!File.Exists(path)) throw new Exception($"The file \"{name}\" is missing from this project. Choose it again."); return path;
    }

    // Existing game files. Everything not allowed must stay exactly as it was, or the export stops.
    // Paths look like "12.SunColor" (object 12 in the file) or "3.MemberDatas[0].InstanceTransforms[5]"; everything below a path is allowed too.
    public EbxAsset Open(string file) => exporter.Open(file);
    public void Allow(string file, string path) => exporter.Allow(file, path);
    public int IndexOf(EbxAsset asset, object o) { int i = 0; foreach (var x in asset.Objects) { if (ReferenceEquals(x, o)) return i; i++; } throw new Exception("Object not found."); }
    public void Res(string name, byte[] data, byte[] meta = null) => exporter.PutRes(name, data, meta);
    public byte[] Changed(string res) => exporter.resources.TryGetValue(res, out var data) ? data : null; // what the mod has for it so far
    public void Chunk(Guid id, byte[] data) => exporter.PutChunk(id, data);
    public bool HasChunk(Guid id) => exporter.chunks.ContainsKey(id);

    // For whatever Frosty itself added or changed (new assets): call this for each, so the finished mod is checked against it.
    public void AddedEbx(string name) => exporter.addedEbx.Add(name);
    public void AddedRes(string name, byte[] data) => exporter.addedRes[name] = data;
    public void AddedChunk(Guid id, byte[] data) => exporter.addedChunks[id] = data;
    // A game file, unchanged, that has to load with another part of the map too. The mod only holds its name.
    public void Bring(AssetEntry e, int bundle) { if (!e.IsInBundle(bundle)) e.AddToBundle(bundle); exporter.Bring(e, bundle); }
    public void Note(string text) => exporter.notes.Add(text);       // "3 textures replaced", shown when the mod is ready
}
