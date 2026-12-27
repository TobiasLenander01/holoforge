// Reads the ".model" files that modelfile.js writes from the user's GLB and OBJ files.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

sealed class ModelFile
{
    public sealed class Material { public string name, texture, normal, surface; public float[] color = { 1, 1, 1 }; public float metal, rough = 0.8f; }
    sealed class Range { public int material, vertices, vertex, indices, index; }
    sealed class Header { public string name; public float[] box; public List<Material> materials; public List<List<Range>> lods; }
    // V holds 12 numbers per point: position 3, normal 3, tangent 4, texture position 2.
    public sealed class Part { public float[] V; public int[] I; public int Points => V.Length / 12; }

    public readonly string Name; public readonly List<Material> Materials; public readonly List<Dictionary<int, Part>> Lods;

    public ModelFile(string name, List<Dictionary<int, Part>> lods) { Name = name; Lods = lods; }

    public ModelFile(string file)
    {
        try
        {
            var b = File.ReadAllBytes(file); if (BitConverter.ToUInt32(b, 0) != 0x444d4642 || BitConverter.ToInt32(b, 4) != 1) throw new Exception("header");
            int n = BitConverter.ToInt32(b, 8), at = 12 + n; var h = JsonConvert.DeserializeObject<Header>(Encoding.UTF8.GetString(b, 12, n)); Name = h.name ?? "model"; Materials = h.materials;
            Lods = h.lods.Select(l => l.ToDictionary(r => r.material, r =>
            {
                var p = new Part { V = new float[checked(r.vertices * 12)], I = new int[r.indices] }; Buffer.BlockCopy(b, at + r.vertex, p.V, 0, p.V.Length * 4); Buffer.BlockCopy(b, at + r.index, p.I, 0, p.I.Length * 4);
                if (r.material < 0 || r.material >= Materials.Count || p.I.Length == 0 || p.I.Length % 3 != 0 || p.Points > 65535 || p.I.Any(i => i < 0 || i >= p.Points) || p.V.Any(v => float.IsNaN(v) || Math.Abs(v) > 10000)) throw new Exception("contents");
                return p;
            })).ToList();
            if (Lods.Count == 0 || Materials.Count == 0 || Materials.Count > 8 || Lods.Any(l => l.Count != Materials.Count) || Materials.Any(m => m.color?.Length != 3)) throw new Exception("contents");
        }
        catch (Exception e) when (!(e is OutOfMemoryException)) { throw new Exception($"The model file \"{Path.GetFileName(file)}\" is damaged. Import the model again."); }
    }

    public static float[] Box(IEnumerable<Part> parts)
    {
        var box = new[] { 1e9f, 1e9f, 1e9f, -1e9f, -1e9f, -1e9f };
        foreach (var p in parts) for (int i = 0; i < p.V.Length; i += 12) for (int k = 0; k < 3; k++) { box[k] = Math.Min(box[k], p.V[i + k]); box[k + 3] = Math.Max(box[k + 3], p.V[i + k]); }
        return box;
    }
}
