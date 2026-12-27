// Single objects as small files the page can draw: thumbnails, placing, and opening a project again.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FrostySdk.IO;
using FrostySdk.Managers;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

static class AssetPreview
{
    // <hash>.asset for each name, plus previews.json, which keeps what was made earlier.
    public static void Make(string folder, string[] names)
    {
        Directory.CreateDirectory(folder); var made = new Dictionary<string, object>(); string list = Path.Combine(folder, "previews.json"); int done = 0;
        if (File.Exists(list)) try { foreach (var p in JObject.Parse(File.ReadAllText(list))) made[p.Key] = p.Value; } catch (JsonException) { }
        foreach (string name in names.Distinct())
        {
            Game.Progress(10 + 88 * done++ / names.Length, "Reading " + name.Substring(name.LastIndexOf('/') + 1));
            try { string file = TexturesFeature.FileName(name) + ".asset"; File.WriteAllBytes(Path.Combine(folder, file), new Importer(null, null).Asset(Game.Am.GetEbxEntry(name) ?? throw new Exception("Not in the game."))); made[name] = new { file }; }
            catch (Exception e) { made[name] = new { error = e.Message }; }
        }
        File.WriteAllText(list, JsonConvert.SerializeObject(made)); Game.Progress(100, names.Length + " previews");
    }
}

sealed partial class Importer
{
    // One object as one mesh in its own space. The layout is in CONTRACT.md.
    public byte[] Asset(EbxAssetEntry blueprint)
    {
        triangles = 5000; pixels = 256; inner = GameAssets.Textures.ToDictionary(t => t.Key, t => t.Value.Guid); var parts = new List<PartInfo>(); Parts(blueprint, Mat.Identity, parts, 0); if (parts.Count == 0) throw new Exception("It has no visible model.");
        var from = meshData.ToArray(); var points = new MemoryStream(); var w = new BinaryWriter(points); var indices = new List<uint>(); var sections = new List<object>(); var box = new[] { 1e9f, 1e9f, 1e9f, -1e9f, -1e9f, -1e9f }; int count = 0;
        foreach (var part in parts)
        {
            var mesh = scene.meshes[part.mesh]; var m = part.m == null ? Mat.Identity : new Mat(part.m);
            for (int i = 0; i < mesh.vertices; i++)
            {
                int at = mesh.vertex + i * 16; var (x, y, z) = m.Point(BitConverter.ToSingle(from, at), BitConverter.ToSingle(from, at + 4), BitConverter.ToSingle(from, at + 8)); w.Write(x); w.Write(y); w.Write(z); w.Write(BitConverter.ToUInt32(from, at + 12));
                box[0] = Math.Min(box[0], x); box[1] = Math.Min(box[1], y); box[2] = Math.Min(box[2], z); box[3] = Math.Max(box[3], x); box[4] = Math.Max(box[4], y); box[5] = Math.Max(box[5], z);
            }
            foreach (var s in mesh.sections) sections.Add(new { start = indices.Count + s.start, s.count, s.tex, s.cut });
            for (int i = 0; i < mesh.indices; i++) indices.Add(BitConverter.ToUInt32(from, mesh.index + i * 4) + (uint)count);
            count += mesh.vertices;
        }
        int first = (int)points.Position; foreach (uint i in indices) w.Write(i); int pictures = (int)points.Position; w.Write(textureData.ToArray());
        string head = JsonConvert.SerializeObject(new { name = blueprint.Name, box, vertices = new { offset = 0, count }, indices = new { offset = first, count = indices.Count }, sections, textures = scene.textures.Select(t => new { offset = pictures + t.offset, t.size, t.width, t.height, t.format }) }); head = head.PadRight((Encoding.UTF8.GetByteCount(head) + 3) / 4 * 4 - Encoding.UTF8.GetByteCount(head) + head.Length);
        var file = new MemoryStream(); var o = new BinaryWriter(file); var text = Encoding.UTF8.GetBytes(head); o.Write(Encoding.ASCII.GetBytes("BFAS")); o.Write(1); o.Write(text.Length); o.Write(text); o.Write(points.ToArray()); return file.ToArray();
    }
}
