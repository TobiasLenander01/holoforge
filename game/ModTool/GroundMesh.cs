// Generates seamless, hardware-mipmapped BC7 PBR static-mesh terrain chunks ("GroundMesh") over playable/sculpted ground.
// Keeps TerrainEntityData (Visible = true) and HeightTree active ~2.4 cm underneath so native physics, vehicle driving,
// blaster raycasts, footsteps, water, 3D swaying grass tufts, and 8 km horizon mountains all continue working natively.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Frosty.Core;
using FrostySdk;
using FrostySdk.Ebx;
using FrostySdk.IO;
using FrostySdk.Managers;
using FrostySdk.Resources;
using MeshSetPlugin.Resources;
using Newtonsoft.Json.Linq;

static class GroundMesh
{
    public const int ChunkSize = 128; // 129 x 129 verts at 1 m spacing = 16,641 verts <= 65,535 ushort limit
    const float BaseClearance = 0.024f;
    const float RimTaper = 16f;
    const float RimOffset = -0.15f;
    const float MaxExcess = 0.12f;
    const string FarLodGroup = "LodGroups/LodGroupGenericGargantuan";
    const int MaxAtlasQuadsPerBatch = 15000; // 15,000 * 4 = 60,000 verts < 65,535

    static AssetManager Am => Game.Am;

    public sealed class Coverage
    {
        public readonly HashSet<(int cx, int cz)> Chunks = new HashSet<(int cx, int cz)>();
        public readonly int MinX, MaxX, MinZ, MaxZ;

        public Coverage(IEnumerable<(int cx, int cz)> chunks)
        {
            foreach (var ch in chunks) Chunks.Add(ch);
            if (Chunks.Count == 0) { MinX = MaxX = MinZ = MaxZ = 0; return; }
            MinX = Chunks.Min(c => c.cx) * ChunkSize;
            MaxX = (Chunks.Max(c => c.cx) + 1) * ChunkSize;
            MinZ = Chunks.Min(c => c.cz) * ChunkSize;
            MaxZ = (Chunks.Max(c => c.cz) + 1) * ChunkSize;
        }

        public bool Contains(float wx, float wz)
        {
            int cx = FloorDiv((int)Math.Floor(wx), ChunkSize);
            int cz = FloorDiv((int)Math.Floor(wz), ChunkSize);
            return Chunks.Contains((cx, cz));
        }
    }

    static int FloorDiv(int a, int b) => a >= 0 ? a / b : (a - b + 1) / b;

    // Determines the set of 128 m x 128 m chunks to cover with GroundMesh.
    public static Coverage ComputeCoverage(ExportContext c, HeightTree tree, GroundChange change)
    {
        var candidates = new HashSet<(int cx, int cz)>();
        foreach (var tile in change.tiles.Keys)
        {
            int tx0 = tile.Item1 * GroundChange.Side, tz0 = tile.Item2 * GroundChange.Side;
            int tx1 = tx0 + GroundChange.Side - 1, tz1 = tz0 + GroundChange.Side - 1;
            for (int cz = FloorDiv(tz0, ChunkSize); cz <= FloorDiv(tz1, ChunkSize); cz++)
                for (int cx = FloorDiv(tx0, ChunkSize); cx <= FloorDiv(tx1, ChunkSize); cx++)
                    candidates.Add((cx, cz));
        }

        if (c.scene.bare)
        {
            var points = new List<(double x, double z)>();
            if (c.scene.features.TryGetValue("ground", out var gObj) && gObj != null)
            {
                var spots = JObject.FromObject(gObj)["spots"] as JArray;
                if (spots != null)
                    foreach (var s in spots)
                        if (s is JArray a && a.Count >= 3) points.Add(((double)a[0], (double)a[2]));
            }
            if (points.Count == 0 && c.scene.start != null && c.scene.start.Length >= 3)
                points.Add((c.scene.start[0], c.scene.start[2]));

            const double pad = 320.0;
            foreach (var p in points)
            {
                int cx0 = FloorDiv((int)Math.Floor(p.x - pad), ChunkSize);
                int cx1 = FloorDiv((int)Math.Floor(p.x + pad), ChunkSize);
                int cz0 = FloorDiv((int)Math.Floor(p.z - pad), ChunkSize);
                int cz1 = FloorDiv((int)Math.Floor(p.z + pad), ChunkSize);
                for (int cz = cz0; cz <= cz1; cz++)
                    for (int cx = cx0; cx <= cx1; cx++)
                    {
                        double mx = (cx + 0.5) * ChunkSize, mz = (cz + 0.5) * ChunkSize;
                        if (Math.Abs(mx - p.x) <= pad + ChunkSize * 0.5 && Math.Abs(mz - p.z) <= pad + ChunkSize * 0.5)
                            candidates.Add((cx, cz));
                    }
            }
        }

        float maxStep = c.scene.bare ? 4f : 8f;
        var valid = new HashSet<(int cx, int cz)>();
        foreach (var (cx, cz) in candidates)
        {
            int x0 = cx * ChunkSize, z0 = cz * ChunkSize, x1 = x0 + ChunkSize, z1 = z0 + ChunkSize;
            if (x1 <= tree.root.x0 || x0 >= tree.root.x1 || z1 <= tree.root.z0 || z0 >= tree.root.z1) continue;
            bool ok = false;
            for (int z = z0; z < z1 && !ok; z += 8)
                for (int x = x0; x < x1 && !ok; x += 8)
                {
                    if (tree.Height(x, z) == null || tree.Height(x + 1, z) == null || tree.Height(x, z + 1) == null || tree.Height(x + 1, z + 1) == null) continue;
                    var node = tree.Finest(x + 0.5f, z + 0.5f);
                    if (node != null && tree.Step(node) <= maxStep) ok = true;
                }
            if (ok) valid.Add((cx, cz));
        }

        return valid.Count == 0 ? null : new Coverage(valid);
    }

    // Exact IEEE-754 Half (10-bit mantissa) spacing at magnitude absVal.
    static float HalfStep(float absVal)
    {
        if (absVal < 1f) return 1f / 1024f;
        int exp = (int)Math.Floor(Math.Log(absVal, 2));
        return (float)Math.Pow(2, exp - 10);
    }

    static readonly float[] SrgbToLinear = Enumerable.Range(0, 256).Select(i => { double v = i / 255.0; return (float)(v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4)); }).ToArray();
    static float ToLinear(double srgb01) => (float)(srgb01 <= 0.04045 ? srgb01 / 12.92 : Math.Pow((srgb01 + 0.055) / 1.055, 2.4));
    static byte ToSrgbByte(float lin)
    {
        double v = lin <= 0f ? 0.0 : lin >= 1f ? 1.0 : lin;
        double s = v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1.0 / 2.4) - 0.055;
        return (byte)Math.Max(0, Math.Min(255, (int)(s * 255.0 + 0.5)));
    }
    static byte ClampByte(double v) => v <= 0 ? (byte)0 : v >= 255 ? (byte)255 : (byte)(v + 0.5);

    struct LayerSource
    {
        public string ColourName;
        public byte[] Plain; // one colour everywhere instead of a picture
        public TexFile Colour, Normal;
        public bool Replaced;
        public bool IsSnow;
    }

    // Seamless periodic linear-light RGBA + Normal layer buffer (e.g. 1024x1024 covering TileM x TileM metres).
    sealed class LayerTile
    {
        public readonly int Size;
        public readonly double TileM;
        public readonly float[] LinRgb; // Size * Size * 3
        public readonly float[] Smooth; // Size * Size (0..255)
        public readonly float[] Norm;   // Size * Size * 3 (unit normals, x, y, z where z >= 0)
        public readonly float[] Lum;    // Size * Size (-0.5..+0.5 centered detail height)

        public LayerTile(int size, double tileM, float[] linRgb, float[] smooth, float[] norm, float[] lum)
        {
            Size = size; TileM = tileM; LinRgb = linRgb; Smooth = smooth; Norm = norm; Lum = lum;
        }

        public void Sample(double wx, double wz, out float r, out float g, out float b, out float sm, out float nx, out float ny, out float nz, out float lum)
        {
            double fu = wx / TileM; fu -= Math.Floor(fu);
            double fv = wz / TileM; fv -= Math.Floor(fv);
            double x = fu * Size - 0.5, y = fv * Size - 0.5;
            int x0 = ((int)Math.Floor(x)) % Size; if (x0 < 0) x0 += Size;
            int y0 = ((int)Math.Floor(y)) % Size; if (y0 < 0) y0 += Size;
            int x1 = (x0 + 1) % Size, y1 = (y0 + 1) % Size;
            float tx = (float)(x - Math.Floor(x)), ty = (float)(y - Math.Floor(y));
            float w00 = (1 - tx) * (1 - ty), w10 = tx * (1 - ty), w01 = (1 - tx) * ty, w11 = tx * ty;
            int i00 = y0 * Size + x0, i10 = y0 * Size + x1, i01 = y1 * Size + x0, i11 = y1 * Size + x1;
            int c00 = i00 * 3, c10 = i10 * 3, c01 = i01 * 3, c11 = i11 * 3;
            r = LinRgb[c00] * w00 + LinRgb[c10] * w10 + LinRgb[c01] * w01 + LinRgb[c11] * w11;
            g = LinRgb[c00 + 1] * w00 + LinRgb[c10 + 1] * w10 + LinRgb[c01 + 1] * w01 + LinRgb[c11 + 1] * w11;
            b = LinRgb[c00 + 2] * w00 + LinRgb[c10 + 2] * w10 + LinRgb[c01 + 2] * w01 + LinRgb[c11 + 2] * w11;
            sm = Smooth[i00] * w00 + Smooth[i10] * w10 + Smooth[i01] * w01 + Smooth[i11] * w11;
            nx = Norm[c00] * w00 + Norm[c10] * w10 + Norm[c01] * w01 + Norm[c11] * w11;
            ny = Norm[c00 + 1] * w00 + Norm[c10 + 1] * w10 + Norm[c01 + 1] * w01 + Norm[c11 + 1] * w11;
            nz = Norm[c00 + 2] * w00 + Norm[c10 + 2] * w10 + Norm[c01 + 2] * w01 + Norm[c11 + 2] * w11;
            float nl = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (nl > 1e-5f) { nx /= nl; ny /= nl; nz /= nl; } else { nx = 0; ny = 0; nz = 1; }
            lum = Lum[i00] * w00 + Lum[i10] * w10 + Lum[i01] * w01 + Lum[i11] * w11;
        }
    }

    static Pic DecodeTex(TexFile tf, bool isNormal)
    {
        if (tf == null) return null;
        var p = tf.Read(0);
        if (isNormal && tf.Kind == "BC3")
        {
            double meanR = 0, meanA = 0; int n = p.W * p.H;
            for (int i = 0; i < p.Px.Length; i += 4) { meanR += p.Px[i]; meanA += p.Px[i + 3]; }
            meanR /= n; meanA /= n;
            if ((meanR < 8 || meanR > 247) && Math.Abs(meanA - 128) < 40)
                p = p.Map((q, i) => q[i] = q[i + 3]);
        }
        return p;
    }

    static (float r, float g, float b, float a) SamplePicWrapped(Pic p, double u, double v, bool srgb)
    {
        u -= Math.Floor(u); v -= Math.Floor(v);
        double x = u * p.W - 0.5, y = v * p.H - 0.5;
        int x0 = ((int)Math.Floor(x)) % p.W; if (x0 < 0) x0 += p.W;
        int y0 = ((int)Math.Floor(y)) % p.H; if (y0 < 0) y0 += p.H;
        int x1 = (x0 + 1) % p.W, y1 = (y0 + 1) % p.H;
        float tx = (float)(x - Math.Floor(x)), ty = (float)(y - Math.Floor(y));
        float w00 = (1 - tx) * (1 - ty), w10 = tx * (1 - ty), w01 = (1 - tx) * ty, w11 = tx * ty;
        int i00 = (y0 * p.W + x0) * 4, i10 = (y0 * p.W + x1) * 4, i01 = (y1 * p.W + x0) * 4, i11 = (y1 * p.W + x1) * 4;
        float C(int idx, int k) => srgb ? SrgbToLinear[p.Px[idx + k]] : p.Px[idx + k] / 255f;
        float r = C(i00, 0) * w00 + C(i10, 0) * w10 + C(i01, 0) * w01 + C(i11, 0) * w11;
        float g = C(i00, 1) * w00 + C(i10, 1) * w10 + C(i01, 1) * w01 + C(i11, 1) * w11;
        float b = C(i00, 2) * w00 + C(i10, 2) * w10 + C(i01, 2) * w01 + C(i11, 2) * w11;
        float a = (p.Px[i00 + 3] * w00 + p.Px[i10 + 3] * w10 + p.Px[i01 + 3] * w01 + p.Px[i11 + 3] * w11);
        return (r, g, b, a);
    }

    static EbxAssetEntry FindTextureBySuffix(string suffix) =>
        Am.EnumerateEbx("TextureAsset").FirstOrDefault(e => e.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

    static TexFile SafeTex(EbxAssetEntry e)
    {
        if (e == null) return null;
        try { var t = new TexFile(e); return t.Why() == null ? t : null; } catch (Exception) { return null; }
    }

    static TexFile FindNormalFor(EbxAssetEntry colour, List<TexFile> layerTextures)
    {
        string name = colour.Name;
        var m = Regex.Match(name, @"^(.*)_(CS|CC|C|D|BC|RGBA)$", RegexOptions.IgnoreCase);
        if (m.Success)
        {
            string stem = m.Groups[1].Value;
            foreach (string ext in new[] { "_NHA", "_NOH", "_NAM", "_NM", "_NS", "_N" })
            {
                var found = SafeTex(Am.GetEbxEntry(stem + ext));
                if (found != null) return found;
            }
            // Fallback search by folder + stem case-insensitive.
            string stemLow = stem.ToLowerInvariant();
            var match = Am.EnumerateEbx("TextureAsset")
                .Where(e => e.Name.ToLowerInvariant().StartsWith(stemLow + "_") && Regex.IsMatch(e.Name, @"_(NHA|NOH|NAM|NM|NS|N)$", RegexOptions.IgnoreCase))
                .Select(SafeTex).FirstOrDefault(t => t != null);
            if (match != null) return match;
        }
        return layerTextures?.FirstOrDefault(t => t.Channels.StartsWith("N") || Regex.IsMatch(t.Asset.Name, @"_(NHA|NOH|NAM|NM|NS|N)$", RegexOptions.IgnoreCase));
    }

    static List<TexFile> LayerShaderTextures(string home, int layer)
    {
        var list = new List<TexFile>();
        var td = Am.EnumerateEbx("TerrainData").FirstOrDefault(e => e.Name.ToLower().StartsWith(home));
        if (td == null) return list;
        string tFolder = td.Name.Substring(0, td.Name.LastIndexOf('/') + 1).ToLower();
        var depots = Am.EnumerateRes((uint)ResourceType.ShaderBlockDepot)
            .Where(r => r.Name.ToLower().StartsWith(tFolder) && r.Name.Contains("__2d__"))
            .Select(r =>
            {
                var m = Regex.Match(r.Name, @"__2d__([0-9_]+)_graph/blocks", RegexOptions.IgnoreCase);
                if (!m.Success) return (r, layers: (int[])null);
                return (r, layers: m.Groups[1].Value.Split('_').Select(s => int.TryParse(s, out int v) ? v : -1).Where(v => v >= 0).ToArray());
            })
            .Where(x => x.layers != null && x.layers.Contains(layer))
            .OrderBy(x => x.layers.Length)
            .ToList();

        HashSet<Guid> baseGuids = new HashSet<Guid>();
        if (layer > 0)
        {
            var zeroDepot = Am.EnumerateRes((uint)ResourceType.ShaderBlockDepot)
                .FirstOrDefault(r => r.Name.ToLower().StartsWith(tFolder) && Regex.IsMatch(r.Name, @"__2d__0_graph/blocks$", RegexOptions.IgnoreCase));
            if (zeroDepot != null)
            {
                try { foreach (var g in new Depot(Game.ReadAll(Am.GetRes(zeroDepot)), zeroDepot.ResMeta).Pictures) baseGuids.Add(g); } catch (Exception) { }
            }
        }

        foreach (var (res, _) in depots.Take(3))
        {
            try
            {
                var dep = new Depot(Game.ReadAll(Am.GetRes(res)), res.ResMeta);
                var pics = dep.Pictures.ToList();
                var filtered = layer > 0 && pics.Any(g => !baseGuids.Contains(g)) ? pics.Where(g => !baseGuids.Contains(g)) : pics;
                foreach (var g in filtered)
                {
                    if (!GameAssets.Textures.TryGetValue(g, out var e)) continue;
                    var tf = SafeTex(e);
                    if (tf != null && !list.Any(x => x.Asset.Guid == tf.Asset.Guid)) list.Add(tf);
                }
                if (list.Count > 0) break;
            }
            catch (Exception) { }
        }
        return list;
    }

    static LayerSource ResolveLayerSource(ExportContext c, string home, string levelKey, int layer, string explicitName)
    {
        var shaderTex = LayerShaderTextures(home, layer);
        EbxAssetEntry colEntry = null;
        if (!string.IsNullOrEmpty(explicitName)) colEntry = Am.GetEbxEntry(explicitName);

        if (colEntry == null)
        {
            if (levelKey == "geonosis_01" || levelKey == "geonosis_02")
                colEntry = FindTextureBySuffix("/T_GEO_BaseSandFlat_01_CS");
            else if (levelKey == "takodana_01")
                colEntry = FindTextureBySuffix("/T_NAT_TAK_TakodanaBase_Grass_01_CS");
            else if (levelKey == "hoth_01")
            {
                // The snow of Hoth has no colour picture, only bumps: the game's two colour pictures there are for snow with rocks. One that the user replaced is used as it is.
                colEntry = new[] { "/T_ArcticBase_SnowRocky_02_C", "/T_ArcticBase_SnowRocky_04_C" }.Select(FindTextureBySuffix).FirstOrDefault(e => e != null && c.ReplacedTextures.Contains(e.Guid));
                var bumps = SafeTex(FindTextureBySuffix("/T_ArcticBase_SnowPacked_04_N"));
                if (colEntry == null && bumps != null) return new LayerSource { ColourName = "plain snow", Plain = new byte[] { 242, 242, 243, 255 }, Normal = bumps, IsSnow = true }; // the snow between the rocks of SnowRocky_04
            }
            else if (levelKey == "kashyyyk_02")
            {
                if (layer == 2) colEntry = FindTextureBySuffix("/T_KashyyykBase_Grass_01_C");
                else if (layer == 5) colEntry = FindTextureBySuffix("/T_KashyyykBase_Sand_Waves_01_C");
                else if (layer == 16) colEntry = FindTextureBySuffix("/T_Naboo_CliffDistance_02_C");
            }
        }

        TexFile colour = SafeTex(colEntry);
        if (colour == null)
        {
            colour = shaderTex
                .Where(t => Regex.IsMatch(t.Asset.Name, @"_(CS|CC|C|D|BC|RGBA)$", RegexOptions.IgnoreCase) && !Regex.IsMatch(t.Asset.Name, @"Mask|Colormap|Decal|Water", RegexOptions.IgnoreCase))
                .OrderByDescending(t => t.W * t.H)
                .FirstOrDefault();
        }
        if (colour == null) throw new Exception($"Could not find a terrain texture for layer {layer} on {levelKey}.");

        var normal = FindNormalFor(colour.Asset, shaderTex);
        bool replaced = c.ReplacedTextures.Contains(colour.Asset.Guid);
        bool isSnow = Regex.IsMatch(colour.Asset.Name, @"Snow|Ice|Arctic", RegexOptions.IgnoreCase);
        return new LayerSource { ColourName = colour.Asset.Name, Colour = colour, Normal = normal, Replaced = replaced, IsSnow = isSnow };
    }

    static LayerTile BuildPureTile(LayerSource src, Pic secondaryColour, float[] harmonyRgb, int size, double tileM, bool superTile)
    {
        var colPic = src.Plain != null ? new Pic(4, 4, Enumerable.Repeat(src.Plain, 16).SelectMany(b => b).ToArray()) : DecodeTex(src.Colour, false);
        var normPic = DecodeTex(src.Normal, true);
        bool hasSmooth = src.Plain == null && src.Colour.Channels.EndsWith("S", StringComparison.OrdinalIgnoreCase);

        double meanR = 0, meanG = 0, meanB = 0, meanA = 0; int np = colPic.W * colPic.H;
        for (int i = 0; i < colPic.Px.Length; i += 4)
        {
            meanR += SrgbToLinear[colPic.Px[i]];
            meanG += SrgbToLinear[colPic.Px[i + 1]];
            meanB += SrgbToLinear[colPic.Px[i + 2]];
            meanA += colPic.Px[i + 3];
        }
        meanR /= np; meanG /= np; meanB /= np; meanA /= np;

        // Detect snow even when a user texture replaces a non-snow slot (e.g. Alderaan snow replacing Sand_Waves).
        double meanSrgbLum = 0.2126 * Math.Pow(Math.Max(0, meanR), 1 / 2.2) + 0.7152 * Math.Pow(Math.Max(0, meanG), 1 / 2.2) + 0.0722 * Math.Pow(Math.Max(0, meanB), 1 / 2.2);
        bool snow = src.IsSnow || (src.Replaced && meanSrgbLum > 0.65);
        float baseSmooth = snow ? 46f : 28f;

        // Gentle linear color harmony calibration toward donor horizon colour ONLY for unreplaced vanilla textures.
        float mulR = 1f, mulG = 1f, mulB = 1f;
        if (!src.Replaced && src.Plain == null && harmonyRgb != null && meanR > 1e-4 && meanG > 1e-4 && meanB > 1e-4)
        {
            float tR = ToLinear(harmonyRgb[0] / 255.0), tG = ToLinear(harmonyRgb[1] / 255.0), tB = ToLinear(harmonyRgb[2] / 255.0);
            mulR = Clamp((float)(1.0 + 0.55 * (tR / meanR - 1.0)), 0.65f, 1.45f);
            mulG = Clamp((float)(1.0 + 0.55 * (tG / meanG - 1.0)), 0.65f, 1.45f);
            mulB = Clamp((float)(1.0 + 0.55 * (tB / meanB - 1.0)), 0.65f, 1.45f);
        }

        double secR = 0, secG = 0, secB = 0;
        if (secondaryColour != null)
        {
            int sn = secondaryColour.W * secondaryColour.H;
            for (int i = 0; i < secondaryColour.Px.Length; i += 4)
            {
                secR += SrgbToLinear[secondaryColour.Px[i]];
                secG += SrgbToLinear[secondaryColour.Px[i + 1]];
                secB += SrgbToLinear[secondaryColour.Px[i + 2]];
            }
            secR /= sn; secG /= sn; secB /= sn;
        }

        var linRgb = new float[size * size * 3];
        var smooth = new float[size * size];
        var norm = new float[size * size * 3];
        var lum = new float[size * size];
        double avgLum = 0;

        float fMeanR = (float)meanR, fMeanG = (float)meanG, fMeanB = (float)meanB;

        Parallel.For(0, size, y =>
        {
            double v = (y + 0.5) / size;
            for (int x = 0; x < size; x++)
            {
                double u = (x + 0.5) / size;
                float r, g, b, a, nx = 0, ny = 0, nz = 1;
                if (superTile)
                {
                    // Dual-phase variance-preserving translation blend (period 4 across 16 m super-tile, zero rotation so wind ripples & DX normals stay aligned).
                    double wu = 2.0 * Math.PI * u, wv = 2.0 * Math.PI * v;
                    float blend = (float)(0.5 + 0.28 * Math.Sin(wu + 0.7 * Math.Cos(wv)) + 0.14 * Math.Cos(2 * wu - wv));
                    blend = Math.Max(0.15f, Math.Min(0.85f, blend));
                    float invBlend = 1f - blend;
                    float invNorm = 1f / (float)Math.Sqrt(blend * blend + invBlend * invBlend);

                    var sA = SamplePicWrapped(colPic, 4.0 * u, 4.0 * v, true);
                    var sB = SamplePicWrapped(colPic, 4.0 * u + 0.37, 4.0 * v + 0.61, true);
                    r = fMeanR + ((sA.r - fMeanR) * blend + (sB.r - fMeanR) * invBlend) * invNorm;
                    g = fMeanG + ((sA.g - fMeanG) * blend + (sB.g - fMeanG) * invBlend) * invNorm;
                    b = fMeanB + ((sA.b - fMeanB) * blend + (sB.b - fMeanB) * invBlend) * invNorm;
                    a = sA.a * blend + sB.a * invBlend;

                    // Subtle 16 m-periodic macro variation (+-4.5%) so open plains never look flat/repetitive.
                    float macro = (float)(1.0 + 0.032 * Math.Sin(wu * 1.0 - wv * 1.0 + 0.8) + 0.020 * Math.Cos(wu * 2.0 + wv * 1.0 - 0.5));
                    if (secondaryColour != null)
                    {
                        var sec = SamplePicWrapped(secondaryColour, 2.0 * u + 0.13, 2.0 * v + 0.29, true);
                        float mw = Math.Max(0.1f, Math.Min(0.32f, 0.20f + 0.12f * (float)Math.Sin(wu + wv + 1.1)));
                        r = r * (1 - mw) + sec.r * mw;
                        g = g * (1 - mw) + sec.g * mw;
                        b = b * (1 - mw) + sec.b * mw;
                    }
                    r *= macro * mulR; g *= macro * mulG; b *= macro * mulB;

                    if (normPic != null)
                    {
                        var nA = SamplePicWrapped(normPic, 4.0 * u, 4.0 * v, false);
                        var nB = SamplePicWrapped(normPic, 4.0 * u + 0.37, 4.0 * v + 0.61, false);
                        float ax = nA.r * 2f - 1f, ay = nA.g * 2f - 1f, az = (float)Math.Sqrt(Math.Max(0.0, 1.0 - ax * ax - ay * ay));
                        float bx = nB.r * 2f - 1f, by = nB.g * 2f - 1f, bz = (float)Math.Sqrt(Math.Max(0.0, 1.0 - bx * bx - by * by));
                        nx = ax * blend + bx * invBlend; ny = ay * blend + by * invBlend; nz = az * blend + bz * invBlend;
                        float nl = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
                        if (nl > 1e-5f) { nx /= nl; ny /= nl; nz /= nl; } else { nx = 0; ny = 0; nz = 1; }
                    }
                }
                else
                {
                    var s = SamplePicWrapped(colPic, u, v, true);
                    r = s.r * mulR; g = s.g * mulG; b = s.b * mulB; a = s.a;
                    if (normPic != null)
                    {
                        var ns = SamplePicWrapped(normPic, u, v, false);
                        nx = ns.r * 2f - 1f; ny = ns.g * 2f - 1f; nz = (float)Math.Sqrt(Math.Max(0.0, 1.0 - nx * nx - ny * ny));
                    }
                }

                r = Math.Max(0f, Math.Min(1f, r));
                g = Math.Max(0f, Math.Min(1f, g));
                b = Math.Max(0f, Math.Min(1f, b));
                int idx = y * size + x, cIdx = idx * 3;
                linRgb[cIdx] = r; linRgb[cIdx + 1] = g; linRgb[cIdx + 2] = b;
                smooth[idx] = hasSmooth ? Clamp(baseSmooth + (a - (float)meanA) * 0.25f, 14f, 62f) : baseSmooth;
                norm[cIdx] = nx; norm[cIdx + 1] = ny; norm[cIdx + 2] = nz;
                lum[idx] = 0.2126f * r + 0.7152f * g + 0.0722f * b;
            }
        });

        for (int i = 0; i < lum.Length; i++) avgLum += lum[i];
        avgLum /= lum.Length;
        for (int i = 0; i < lum.Length; i++) lum[i] = Math.Max(-0.5f, Math.Min(0.5f, (float)((lum[i] - avgLum) * 2.5)));

        return new LayerTile(size, tileM, linRgb, smooth, norm, lum);
    }

    static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;

    static (Pic cs, Pic nam) TileToPics(LayerTile tile)
    {
        int n = tile.Size;
        var cs = new Pic(n, n);
        var nam = new Pic(n, n);
        Parallel.For(0, n * n, i =>
        {
            int c = i * 3, p = i * 4;
            cs.Px[p] = ToSrgbByte(tile.LinRgb[c]);
            cs.Px[p + 1] = ToSrgbByte(tile.LinRgb[c + 1]);
            cs.Px[p + 2] = ToSrgbByte(tile.LinRgb[c + 2]);
            cs.Px[p + 3] = ClampByte(tile.Smooth[i]);
            nam.Px[p] = ClampByte(tile.Norm[c] * 127.5 + 127.5);
            nam.Px[p + 1] = ClampByte(tile.Norm[c + 1] * 127.5 + 127.5);
            nam.Px[p + 2] = 25;
            nam.Px[p + 3] = 0;
        });
        return (cs, nam);
    }

    // Isolated per-cell mip generation for transition atlases so mip levels 1..k never bleed across cell boundaries.
    static List<Pic> BuildAtlasMips(Pic mip0, int cellSize, bool srgb)
    {
        var mips = new List<Pic> { mip0 };
        int curCell = cellSize;
        while (mips.Last().W > 1 || mips.Last().H > 1)
        {
            var prev = mips.Last();
            int nw = Math.Max(1, prev.W / 2), nh = Math.Max(1, prev.H / 2);
            if (curCell >= 2)
            {
                var next = new Pic(nw, nh);
                int halfCell = curCell / 2;
                Parallel.For(0, nh, y =>
                {
                    int cy = y / halfCell, ly = y % halfCell, py0 = cy * curCell + ly * 2, py1 = py0 + 1;
                    for (int x = 0; x < nw; x++)
                    {
                        int cx = x / halfCell, lx = x % halfCell, px0 = cx * curCell + lx * 2, px1 = px0 + 1;
                        int i00 = (py0 * prev.W + px0) * 4, i10 = (py0 * prev.W + px1) * 4, i01 = (py1 * prev.W + px0) * 4, i11 = (py1 * prev.W + px1) * 4;
                        int q = (y * nw + x) * 4;
                        for (int ch = 0; ch < 4; ch++)
                        {
                            if (srgb && ch < 3)
                            {
                                float avg = 0.25f * (SrgbToLinear[prev.Px[i00 + ch]] + SrgbToLinear[prev.Px[i10 + ch]] + SrgbToLinear[prev.Px[i01 + ch]] + SrgbToLinear[prev.Px[i11 + ch]]);
                                next.Px[q + ch] = ToSrgbByte(avg);
                            }
                            else
                            {
                                next.Px[q + ch] = (byte)((prev.Px[i00 + ch] + prev.Px[i10 + ch] + prev.Px[i01 + ch] + prev.Px[i11 + ch] + 2) >> 2);
                            }
                        }
                    }
                });
                mips.Add(next);
                curCell = halfCell;
            }
            else
            {
                mips.Add(prev.Resize(nw, nh, srgb));
            }
        }
        return mips;
    }

    // Encodes an M=2 simplex state (sum of L non-negative integers == 2) into a compact int.
    static int QuantizeSimplex2(float[] w, int[] outQ, int L)
    {
        float bestFrac0 = -1, bestFrac1 = -1; int rem = 2;
        for (int k = 0; k < L; k++) { int q = (int)Math.Floor(w[k] * 2f); outQ[k] = q; rem -= q; }
        for (int r = 0; r < rem; r++)
        {
            int bestK = 0; float bestF = -1f;
            for (int k = 0; k < L; k++)
            {
                float f = w[k] * 2f - outQ[k];
                if (f > bestF) { bestF = f; bestK = k; }
            }
            outQ[bestK]++;
        }
        _ = bestFrac0; _ = bestFrac1;
        // Pack up to 4 channels * 2 bits = 8 bits
        int code = 0;
        for (int k = 0; k < L; k++) code |= (outQ[k] & 3) << (k * 2);
        return code;
    }

    static float[] DecodeSimplex2(int code, int L)
    {
        var w = new float[L];
        for (int k = 0; k < L; k++) w[k] = ((code >> (k * 2)) & 3) * 0.5f;
        return w;
    }

    static int PureLayerOfState(int code, int L)
    {
        for (int k = 0; k < L; k++) if (((code >> (k * 2)) & 3) == 2) return k;
        return -1;
    }

    struct AtlasSlot { public int AtlasIndex, CellX, CellY; }

    sealed class QuadBatch
    {
        public int MatId;
        public readonly List<(int qx, int qz)> Quads = new List<(int qx, int qz)>();
    }

    public static void Build(ExportContext c, string home, HeightTree tree, GroundChange change, PaintPlan paintPlan, JObject paintJson, Coverage coverage)
    {
        if (coverage == null || coverage.Chunks.Count == 0) return;
        var level = Am.GetEbxEntry(c.scene.level);
        string levelKey = c.scene.level.Split('/').Last().ToLowerInvariant();
        string preferredDonor = null;
        if (c.scene.features.TryGetValue("models", out var mObj) && mObj != null)
        {
            var mj = JObject.FromObject(mObj);
            if ((bool?)mj["possible"] == true) preferredDonor = (string)mj["donor"];
        }

        var donor = Donor.Resolve(c.scene, level, true, preferredDonor, out int bundleId, out LayerInfo hostLayer, out _);
        if (donor == null || bundleId < 0 || hostLayer == null)
        {
            c.Note("ground surface overlay skipped (no suitable prop model found on this map)");
            return;
        }

        // ---- 1. Global grid evaluation, taper, upper-envelope twist, and bit-exact Half snapping ----
        int gx0 = coverage.MinX - 1, gz0 = coverage.MinZ - 1;
        int gw = (coverage.MaxX + 1) - gx0 + 1;
        int gh = (coverage.MaxZ + 1) - gz0 + 1;
        var rawH = new float[gw * gh];
        var validH = new bool[gw * gh];
        int GIdx(int x, int z) => (z - gz0) * gw + (x - gx0);

        // Mark which grid vertices belong to covered chunks (plus 1 m neighbor margin for normals).
        var needVert = new bool[gw * gh];
        foreach (var (cx, cz) in coverage.Chunks)
        {
            int x0 = cx * ChunkSize - 1, z0 = cz * ChunkSize - 1;
            int x1 = (cx + 1) * ChunkSize + 1, z1 = (cz + 1) * ChunkSize + 1;
            for (int z = z0; z <= z1; z++)
            {
                int row = (z - gz0) * gw;
                for (int x = x0; x <= x1; x++) needVert[row + (x - gx0)] = true;
            }
        }

        Parallel.For(0, gh, j =>
        {
            int wz = gz0 + j, row = j * gw;
            for (int i = 0; i < gw; i++)
            {
                int idx = row + i;
                if (!needVert[idx]) continue;
                float? h = tree.Height(gx0 + i, wz);
                if (h.HasValue) { rawH[idx] = h.Value; validH[idx] = true; }
            }
        });

        // Determine valid 1 m x 1 m quads inside covered chunks.
        int qw = gw - 1, qh = gh - 1;
        var quadCovered = new bool[qw * qh];
        var finalChunks = new HashSet<(int cx, int cz)>();
        foreach (var (cx, cz) in coverage.Chunks)
        {
            int x0 = cx * ChunkSize, z0 = cz * ChunkSize, x1 = x0 + ChunkSize, z1 = z0 + ChunkSize;
            int count = 0;
            for (int z = z0; z < z1; z++)
                for (int x = x0; x < x1; x++)
                {
                    if (validH[GIdx(x, z)] && validH[GIdx(x + 1, z)] && validH[GIdx(x, z + 1)] && validH[GIdx(x + 1, z + 1)])
                    {
                        quadCovered[(z - gz0) * qw + (x - gx0)] = true;
                        count++;
                    }
                }
            if (count > 0) finalChunks.Add((cx, cz));
        }
        if (finalChunks.Count == 0) return;

        // Distance in metres to any uncovered or hole 1 m x 1 m quad touching a vertex (for smooth outer rim taper).
        var isBoundary = new bool[gw * gh];
        for (int j = 0; j < gh; j++)
            for (int i = 0; i < gw; i++)
            {
                int idx = j * gw + i;
                if (!validH[idx]) { isBoundary[idx] = true; continue; }
                bool q00 = i > 0 && j > 0 && quadCovered[(j - 1) * qw + (i - 1)];
                bool q10 = i < qw && j > 0 && quadCovered[(j - 1) * qw + i];
                bool q01 = i > 0 && j < qh && quadCovered[j * qw + (i - 1)];
                bool q11 = i < qw && j < qh && quadCovered[j * qw + i];
                if (!q00 || !q10 || !q01 || !q11) isBoundary[idx] = true;
            }
        var borderDist = NewLand.Distance(isBoundary, gw, gh);

        // Compute per-quad upper-envelope twist / sub-meter excess so overlay never dips under VisualTerrain.
        var vertExcess = new float[gw * gh];
        for (int j = 0; j < qh; j++)
            for (int i = 0; i < qw; i++)
            {
                if (!quadCovered[j * qw + i]) continue;
                int i00 = j * gw + i, i10 = i00 + 1, i01 = i00 + gw, i11 = i01 + 1;
                float h00 = rawH[i00], h10 = rawH[i10], h01 = rawH[i01], h11 = rawH[i11];
                float excess = 0.25f * Math.Abs((h00 + h11) - (h10 + h01));
                if (!c.scene.bare)
                {
                    float? mid = tree.Height(gx0 + i + 0.5f, gz0 + j + 0.5f);
                    if (mid.HasValue) excess = Math.Max(excess, mid.Value - 0.5f * Math.Max(h00 + h11, h10 + h01));
                }
                if (excess > MaxExcess) excess = MaxExcess;
                if (excess > vertExcess[i00]) vertExcess[i00] = excess;
                if (excess > vertExcess[i10]) vertExcess[i10] = excess;
                if (excess > vertExcess[i01]) vertExcess[i01] = excess;
                if (excess > vertExcess[i11]) vertExcess[i11] = excess;
            }

        var targetY = new float[gw * gh];
        for (int idx = 0; idx < targetY.Length; idx++)
        {
            if (!validH[idx]) continue;
            float dist = borderDist[idx];
            float interior = BaseClearance + vertExcess[idx];
            float off = dist >= RimTaper ? interior : RimOffset * (1f - NewLand.Smooth(dist / RimTaper)) + interior * NewLand.Smooth(dist / RimTaper);
            targetY[idx] = rawH[idx] + off;
        }

        // Per-chunk integer vertical origin so local |y - yOrigin| stays small (high Half precision).
        var yOrigin = new Dictionary<(int cx, int cz), float>();
        foreach (var ch in finalChunks)
        {
            int x0 = ch.cx * ChunkSize, z0 = ch.cz * ChunkSize, x1 = x0 + ChunkSize, z1 = z0 + ChunkSize;
            float lo = float.MaxValue, hi = float.MinValue;
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    int idx = GIdx(x, z);
                    if (!validH[idx]) continue;
                    float y = targetY[idx];
                    if (y < lo) lo = y;
                    if (y > hi) hi = y;
                }
            yOrigin[ch] = (float)Math.Round(0.5 * (lo + hi));
        }

        // Compute max |targetY - yOrigin[C]| across ALL chunks sharing each vertex so snappedY is bit-exact in EVERY chunk.
        var maxLocal = new float[gw * gh];
        foreach (var ch in finalChunks)
        {
            float yO = yOrigin[ch];
            int x0 = ch.cx * ChunkSize, z0 = ch.cz * ChunkSize, x1 = x0 + ChunkSize, z1 = z0 + ChunkSize;
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    int idx = GIdx(x, z);
                    if (!validH[idx]) continue;
                    float d = Math.Abs(targetY[idx] - yO);
                    if (d > maxLocal[idx]) maxLocal[idx] = d;
                }
        }

        var snappedY = new float[gw * gh];
        for (int idx = 0; idx < snappedY.Length; idx++)
        {
            if (!validH[idx]) continue;
            float step = HalfStep(maxLocal[idx] + 0.25f);
            snappedY[idx] = (float)(Math.Ceiling(targetY[idx] / step) * step);
        }

        // Assert zero-seam bit-exactness across every chunk border vertex.
        foreach (var ch in finalChunks)
        {
            float yO = yOrigin[ch];
            int x0 = ch.cx * ChunkSize, z0 = ch.cz * ChunkSize, x1 = x0 + ChunkSize, z1 = z0 + ChunkSize;
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    int idx = GIdx(x, z);
                    if (!validH[idx]) continue;
                    float y = snappedY[idx];
                    float back = HalfUtils.Unpack(HalfUtils.Pack(y - yO)) + yO;
                    if (Math.Abs(back - y) > 1e-6f) throw new Exception($"GroundMesh Float16 seam check failed at ({x},{z}): {y} vs {back} (yO={yO}).");
                }
        }

        // Coarse versions lie at or below the fine one everywhere. A coarse one above it, in a hollow, would throw boxy shadows on the ground.
        int[] coarseSteps = { 2, 4, 8 };
        var lowered = coarseSteps.Select(step => Lowered(step, finalChunks, GIdx, gw, validH, snappedY, maxLocal)).ToArray();

        // Global central-difference normals and tangents (matching shared/modelfile.js convention: T along +U=+X, tw=-1).
        var nrm = new float[gw * gh * 3];
        var tan = new float[gw * gh * 3];
        Parallel.For(0, gh, j =>
        {
            for (int i = 0; i < gw; i++)
            {
                int idx = j * gw + i;
                if (!validH[idx]) continue;
                bool lm = i > 0 && validH[idx - 1], rp = i + 1 < gw && validH[idx + 1];
                bool bm = j > 0 && validH[idx - gw], tp = j + 1 < gh && validH[idx + gw];
                float dhdx = lm && rp ? 0.5f * (snappedY[idx + 1] - snappedY[idx - 1]) : rp ? (snappedY[idx + 1] - snappedY[idx]) : lm ? (snappedY[idx] - snappedY[idx - 1]) : 0f;
                float dhdz = bm && tp ? 0.5f * (snappedY[idx + gw] - snappedY[idx - gw]) : tp ? (snappedY[idx + gw] - snappedY[idx]) : bm ? (snappedY[idx] - snappedY[idx - gw]) : 0f;
                float nx = -dhdx, ny = 1f, nz = -dhdz;
                float nl = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
                int o = idx * 3;
                nrm[o] = nx / nl; nrm[o + 1] = ny / nl; nrm[o + 2] = nz / nl;
                float tx = 1f, ty = dhdx, tz = 0f;
                float tl = (float)Math.Sqrt(tx * tx + ty * ty);
                tan[o] = tx / tl; tan[o + 1] = ty / tl; tan[o + 2] = tz;
            }
        });

        // ---- 2. Materials & textures ----
        var assets = new ModelAssets(c, donor, bundleId);
        var farGroup = Am.GetEbxEntry(FarLodGroup) ?? throw new Exception("The game's settings for far scenery are missing.");
        var cargo = new Cargo(GameAssets.Loaded(level, bundleId));
        cargo.Add(farGroup); cargo.Load(c, bundleId);
        PointerRef? far = ModelAssets.To(Am.GetEbx(farGroup, true));

        string planetSlug = Regex.Replace(c.scene.name.ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');
        if (planetSlug == "") planetSlug = "planet";
        string prefix = $"custom/{planetSlug}/ground/";

        float[] donorMedian = null;
        if (paintPlan == null)
        {
            try
            {
                int cAt = new GroundPaint(tree.d, tree.End).End;
                donorMedian = new GroundColour(tree.d, cAt).MedianRgb(coverage.MinX, coverage.MinZ, coverage.MaxX, coverage.MaxZ);
            }
            catch (Exception) { donorMedian = null; }
        }

        var matPairs = new List<(EbxAsset colour, EbxAsset normal)>();
        float pureTileM;
        var chunkBatches = new Dictionary<(int cx, int cz), List<QuadBatch>>();
        Dictionary<(int qx, int qz), AtlasSlot> quadAtlasSlot = null;
        int atlasCellSize = 64, atlasGutter = 8, atlasInner = 48, atlasSize = 2048;

        if (paintPlan == null)
        {
            // Case A: Single 2048x2048 (16 m x 16 m = 128 px/m) aperiodic dual-phase super-tile.
            pureTileM = 16f;
            int near = GroundFeature.Near.TryGetValue(levelKey, out int nl) && !c.Skip("near") ? nl : 0;
            var src = ResolveLayerSource(c, home, levelKey, near, null);
            Pic secondary = null;
            if (levelKey == "takodana_01" && !src.Replaced)
                secondary = DecodeTex(SafeTex(FindTextureBySuffix("/T_Takodana_Grass_Distance_01_CS")), false);
            var tile = BuildPureTile(src, secondary, donorMedian, 2048, 16.0, true);
            var (cs, nam) = TileToPics(tile);
            matPairs.Add((assets.Texture(prefix + "ground_cs", Donor.Colour, cs), assets.Texture(prefix + "ground_nam", Donor.Normal, nam)));

            foreach (var ch in finalChunks)
            {
                var b = new QuadBatch { MatId = 0 };
                int x0 = ch.cx * ChunkSize, z0 = ch.cz * ChunkSize, x1 = x0 + ChunkSize, z1 = z0 + ChunkSize;
                for (int z = z0; z < z1; z++)
                    for (int x = x0; x < x1; x++)
                        if (quadCovered[(z - gz0) * qw + (x - gx0)]) b.Quads.Add((x, z));
                chunkBatches[ch] = new List<QuadBatch> { b };
            }
            Console.Error.WriteLine($"GroundMesh [{planetSlug}]: unpainted {finalChunks.Count} chunks, tex={src.ColourName}, norm={src.Normal?.Asset.Name ?? "none"}, replaced={src.Replaced}, donorMedian={(donorMedian == null ? "none" : string.Join(",", donorMedian.Select(v => v.ToString("0"))))}");
        }
        else
        {
            // Case B: Painted multi-layer map (1024x1024 4m pure tiles = 256 px/m + M=2 Wang simplex transition atlases).
            pureTileM = 4f;
            int L = 1 + paintPlan.tops.Length;
            var layers = new int[L]; layers[0] = paintPlan.bottom;
            for (int k = 0; k < paintPlan.tops.Length; k++) layers[k + 1] = paintPlan.tops[k];
            var showArr = paintJson?["show"] as JArray;
            var topOrder = Enumerable.Range(0, paintPlan.tops.Length).OrderBy(t => paintPlan.tops[t]).ToArray();

            var tiles = new LayerTile[L];
            for (int k = 0; k < L; k++)
            {
                string explicitName = showArr != null && k < showArr.Count ? (string)showArr[k] : null;
                var src = ResolveLayerSource(c, home, levelKey, layers[k], explicitName);
                float[] col = paintPlan.colours != null && k < paintPlan.colours.Length ? paintPlan.colours[k] : null;
                tiles[k] = BuildPureTile(src, null, col, 1024, 4.0, false);
                var (cs, nam) = TileToPics(tiles[k]);
                matPairs.Add((assets.Texture(prefix + $"layer_{k}_cs", Donor.Colour, cs), assets.Texture(prefix + $"layer_{k}_nam", Donor.Normal, nam)));
                Console.Error.WriteLine($"GroundMesh [{planetSlug}]: layer {k} (id {layers[k]}) tex={src.ColourName}, norm={src.Normal?.Asset.Name ?? "none"}, replaced={src.Replaced}");
            }

            // Evaluate M=2 simplex state at every valid grid vertex.
            var vertState = new int[gw * gh];
            Parallel.For(0, gh, j =>
            {
                var w = new float[L];
                var q = new int[L];
                int wz = gz0 + j, row = j * gw;
                for (int i = 0; i < gw; i++)
                {
                    int idx = row + i;
                    if (!validH[idx]) continue;
                    int wx = gx0 + i;
                    w[0] = 1f; for (int k = 1; k < L; k++) w[k] = 0f;
                    foreach (int t in topOrder)
                    {
                        float s = paintPlan.Strength(t, wx, wz);
                        if (s <= 0f) continue;
                        for (int k = 0; k < L; k++) w[k] *= 1f - s;
                        w[t + 1] = s;
                    }
                    vertState[idx] = QuantizeSimplex2(w, q, L);
                }
            });

            // Classify quads and collect unique transition keys.
            long MakeKey(int px, int pz, int s00, int s10, int s01, int s11) =>
                ((long)(pz * 4 + px) << 32) | ((long)(s00 & 0xFF) << 24) | ((long)(s10 & 0xFF) << 16) | ((long)(s01 & 0xFF) << 8) | (long)(s11 & 0xFF);

            var uniqueKeys = new Dictionary<long, int>();
            var keyList = new List<(int px, int pz, int s00, int s10, int s01, int s11)>();
            var quadPure = new int[qw * qh];
            var quadKeyId = new int[qw * qh];
            for (int i = 0; i < quadPure.Length; i++) { quadPure[i] = -1; quadKeyId[i] = -1; }

            foreach (var ch in finalChunks)
            {
                int x0 = ch.cx * ChunkSize, z0 = ch.cz * ChunkSize, x1 = x0 + ChunkSize, z1 = z0 + ChunkSize;
                for (int z = z0; z < z1; z++)
                    for (int x = x0; x < x1; x++)
                    {
                        int qi = (z - gz0) * qw + (x - gx0);
                        if (!quadCovered[qi]) continue;
                        int s00 = vertState[GIdx(x, z)], s10 = vertState[GIdx(x + 1, z)], s01 = vertState[GIdx(x, z + 1)], s11 = vertState[GIdx(x + 1, z + 1)];
                        int pure = s00 == s10 && s00 == s01 && s00 == s11 ? PureLayerOfState(s00, L) : -1;
                        if (pure >= 0) quadPure[qi] = pure;
                        else
                        {
                            int px = x & 3, pz = z & 3;
                            long key = MakeKey(px, pz, s00, s10, s01, s11);
                            if (!uniqueKeys.TryGetValue(key, out int id))
                            {
                                id = keyList.Count;
                                uniqueKeys[key] = id;
                                keyList.Add((px, pz, s00, s10, s01, s11));
                            }
                            quadKeyId[qi] = id;
                        }
                    }
            }

            // Pick cell size so atlas count stays small (<= 4 atlases = <= 45 MB uncompressed).
            int periodMask = 3;
            if (keyList.Count > 4096) { atlasCellSize = 32; atlasGutter = 4; atlasInner = 24; }
            if (keyList.Count > 16384)
            {
                // Extreme 4-channel fallback: fold period to 2 m
                periodMask = 1;
                uniqueKeys.Clear(); keyList.Clear();
                foreach (var ch in finalChunks)
                {
                    int x0 = ch.cx * ChunkSize, z0 = ch.cz * ChunkSize, x1 = x0 + ChunkSize, z1 = z0 + ChunkSize;
                    for (int z = z0; z < z1; z++)
                        for (int x = x0; x < x1; x++)
                        {
                            int qi = (z - gz0) * qw + (x - gx0);
                            if (!quadCovered[qi] || quadPure[qi] >= 0) continue;
                            int s00 = vertState[GIdx(x, z)], s10 = vertState[GIdx(x + 1, z)], s01 = vertState[GIdx(x, z + 1)], s11 = vertState[GIdx(x + 1, z + 1)];
                            int px = x & periodMask, pz = z & periodMask;
                            long key = MakeKey(px, pz, s00, s10, s01, s11);
                            if (!uniqueKeys.TryGetValue(key, out int id)) { id = keyList.Count; uniqueKeys[key] = id; keyList.Add((px, pz, s00, s10, s01, s11)); }
                            quadKeyId[qi] = id;
                        }
                }
            }

            int cellsPerSide = atlasSize / atlasCellSize;
            int cellsPerAtlas = cellsPerSide * cellsPerSide;
            int atlasCount = keyList.Count == 0 ? 0 : (keyList.Count + cellsPerAtlas - 1) / cellsPerAtlas;
            int atlasMatStart = matPairs.Count;

            for (int a = 0; a < atlasCount; a++)
            {
                var cs = new Pic(atlasSize, atlasSize);
                var nam = new Pic(atlasSize, atlasSize);
                int startIdx = a * cellsPerAtlas;
                int count = Math.Min(cellsPerAtlas, keyList.Count - startIdx);

                Parallel.For(0, count, localIdx =>
                {
                    var key = keyList[startIdx + localIdx];
                    int cellX = localIdx % cellsPerSide, cellY = localIdx / cellsPerSide;
                    int ox = cellX * atlasCellSize, oy = cellY * atlasCellSize;
                    float[] w00 = DecodeSimplex2(key.s00, L), w10 = DecodeSimplex2(key.s10, L), w01 = DecodeSimplex2(key.s01, L), w11 = DecodeSimplex2(key.s11, L);
                    var w = new float[L]; var wp = new float[L];
                    var lr = new float[L]; var lg = new float[L]; var lb = new float[L]; var lsm = new float[L];
                    var lnx = new float[L]; var lny = new float[L]; var lnz = new float[L]; var llum = new float[L];

                    for (int ty = 0; ty < atlasCellSize; ty++)
                    {
                        double lv = (ty + 0.5 - atlasGutter) / atlasInner;
                        float cv = (float)Math.Max(0.0, Math.Min(1.0, lv));
                        int rowAt = (oy + ty) * atlasSize;
                        for (int tx = 0; tx < atlasCellSize; tx++)
                        {
                            double lu = (tx + 0.5 - atlasGutter) / atlasInner;
                            float cu = (float)Math.Max(0.0, Math.Min(1.0, lu));
                            double wx = key.px + lu, wz = key.pz + lv;
                            float sum = 0f;
                            for (int k = 0; k < L; k++)
                            {
                                float wk = (w00[k] * (1 - cu) + w10[k] * cu) * (1 - cv) + (w01[k] * (1 - cu) + w11[k] * cu) * cv;
                                w[k] = wk;
                                if (wk <= 0f) { wp[k] = 0f; continue; }
                                tiles[k].Sample(wx, wz, out lr[k], out lg[k], out lb[k], out lsm[k], out lnx[k], out lny[k], out lnz[k], out llum[k]);
                                float adj = wk >= 1f ? 1f : wk * Math.Max(0.05f, 1f + 1.4f * wk * (1f - wk) * llum[k]);
                                wp[k] = adj; sum += adj;
                            }
                            float invSum = sum > 1e-6f ? 1f / sum : 1f;
                            float r = 0, g = 0, b = 0, sm = 0, nx = 0, ny = 0, nz = 0;
                            for (int k = 0; k < L; k++)
                            {
                                float f = wp[k] * invSum; if (f <= 0f) continue;
                                r += lr[k] * f; g += lg[k] * f; b += lb[k] * f; sm += lsm[k] * f;
                                nx += lnx[k] * f; ny += lny[k] * f; nz += lnz[k] * f;
                            }
                            float nl = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
                            if (nl > 1e-5f) { nx /= nl; ny /= nl; nz /= nl; } else { nx = 0; ny = 0; nz = 1; }
                            int p = (rowAt + ox + tx) * 4;
                            cs.Px[p] = ToSrgbByte(r); cs.Px[p + 1] = ToSrgbByte(g); cs.Px[p + 2] = ToSrgbByte(b); cs.Px[p + 3] = ClampByte(sm);
                            nam.Px[p] = ClampByte(nx * 127.5 + 127.5); nam.Px[p + 1] = ClampByte(ny * 127.5 + 127.5); nam.Px[p + 2] = 25; nam.Px[p + 3] = 0;
                        }
                    }
                });

                var csMips = BuildAtlasMips(cs, atlasCellSize, true);
                var namMips = BuildAtlasMips(nam, atlasCellSize, false);
                matPairs.Add((assets.Texture(prefix + $"atlas_{a}_cs", Donor.Colour, cs, csMips), assets.Texture(prefix + $"atlas_{a}_nam", Donor.Normal, nam, namMips)));
            }

            quadAtlasSlot = new Dictionary<(int qx, int qz), AtlasSlot>();
            foreach (var ch in finalChunks)
            {
                var byMat = new Dictionary<int, QuadBatch>();
                int x0 = ch.cx * ChunkSize, z0 = ch.cz * ChunkSize, x1 = x0 + ChunkSize, z1 = z0 + ChunkSize;
                for (int z = z0; z < z1; z++)
                    for (int x = x0; x < x1; x++)
                    {
                        int qi = (z - gz0) * qw + (x - gx0);
                        if (!quadCovered[qi]) continue;
                        int matId;
                        if (quadPure[qi] >= 0) matId = quadPure[qi];
                        else
                        {
                            int kid = quadKeyId[qi];
                            int ai = kid / cellsPerAtlas, local = kid % cellsPerAtlas;
                            quadAtlasSlot[(x, z)] = new AtlasSlot { AtlasIndex = ai, CellX = local % cellsPerSide, CellY = local / cellsPerSide };
                            matId = atlasMatStart + ai;
                        }
                        if (!byMat.TryGetValue(matId, out var batch)) byMat[matId] = batch = new QuadBatch { MatId = matId };
                        batch.Quads.Add((x, z));
                    }
                chunkBatches[ch] = byMat.Values.OrderBy(b => b.MatId).ToList();
            }
            Console.Error.WriteLine($"GroundMesh [{planetSlug}]: painted {finalChunks.Count} chunks, {L} pure layers, {keyList.Count} unique transition cells -> {atlasCount} atlases ({atlasCellSize}px cell, {atlasInner}px/m)");
        }

        // ---- 3. Build LOD0..LOD3 RigidMeshAsset chunks and place in hostLayer ----
        int totalMeshes = 0;
        bool IsAtlasMat(int matId) => paintPlan != null && matId >= 1 + paintPlan.tops.Length;

        foreach (var ch in finalChunks.OrderBy(k => k.cz).ThenBy(k => k.cx))
        {
            int x0 = ch.cx * ChunkSize, z0 = ch.cz * ChunkSize, x1 = x0 + ChunkSize, z1 = z0 + ChunkSize;
            float cxMid = x0 + ChunkSize * 0.5f, czMid = z0 + ChunkSize * 0.5f, yO = yOrigin[ch];
            var batches = chunkBatches[ch];
            var matChunkCounts = new Dictionary<int, int>();

            // Build per-(chunk, matId) coarse cell ownership map for LOD1 (2m), LOD2 (4m), LOD3 (8m).
            var quadMat = new Dictionary<(int, int), int>();
            foreach (var b in batches) foreach (var q in b.Quads) quadMat[q] = b.MatId;

            foreach (var b in batches)
            {
                bool isAtlas = IsAtlasMat(b.MatId);
                int maxQ = isAtlas ? MaxAtlasQuadsPerBatch : b.Quads.Count;
                for (int offset = 0; offset < b.Quads.Count; offset += Math.Max(1, maxQ))
                {
                    int take = Math.Min(b.Quads.Count - offset, Math.Max(1, maxQ));
                    var slice = offset == 0 && take == b.Quads.Count ? b.Quads : b.Quads.GetRange(offset, take);
                    bool firstBatchForMat = offset == 0;
                    var lods = new List<Dictionary<int, ModelFile.Part>>(4);

                    // LOD0
                    lods.Add(new Dictionary<int, ModelFile.Part> { [0] = BuildLod0(slice, isAtlas, cxMid, czMid, yO, pureTileM, gx0, gz0, gw, snappedY, nrm, tan, quadAtlasSlot, atlasSize, atlasCellSize, atlasGutter, atlasInner) });

                    // LOD1 (2m), LOD2 (4m), LOD3 (8m)
                    float localMinY = 0f;
                    for (int vi = 1; vi < lods[0][0].V.Length; vi += 12) localMinY = Math.Min(localMinY, lods[0][0].V[vi]);
                    int[] steps = coarseSteps; float[] skirts = { 0.45f, 0.85f, 1.50f };
                    for (int li = 0; li < 3; li++)
                    {
                        var part = firstBatchForMat
                            ? BuildCoarseLod(x0, z0, x1, z1, steps[li], skirts[li], b.MatId, isAtlas, quadMat, cxMid, czMid, yO, pureTileM, gx0, gz0, gw, validH, snappedY, lowered[li], nrm, tan, quadAtlasSlot, atlasSize, atlasCellSize, atlasGutter, atlasInner, localMinY)
                            : BuildBuriedDummy(localMinY);
                        lods.Add(new Dictionary<int, ModelFile.Part> { [0] = part });
                    }

                    var wholeBox = ModelFile.Box(lods.Select(l => l[0]));
                    string tag = $"c_{ch.cx}_{ch.cz}_m{b.MatId}" + (offset > 0 ? $"_p{offset / maxQ}" : "");
                    var mf = new ModelFile(tag, lods);
                    var mesh = assets.Mesh(prefix + tag, mf, 0, matPairs[b.MatId], far, wholeBox, isAtlas ? 0 : pureTileM);
                    var bp = assets.Blueprint(prefix + tag + "_bp", mesh, wholeBox, null);
                    assets.Place(hostLayer, bp, new[] { 1f, 0, 0, 0, 1, 0, 0, 0, 1, cxMid, yO, czMid });
                    totalMeshes++;
                    matChunkCounts[b.MatId] = matChunkCounts.TryGetValue(b.MatId, out int mc) ? mc + 1 : 1;
                }
            }
        }

        assets.Check();
        c.Note($"high-detail ground surface built ({totalMeshes} sections)");
    }

    static void AddVert(List<float> v, int wx, int wz, float lx, float ly, float lz, int idx, float[] nrm, float[] tan, float u, float vt)
    {
        int o = idx * 3;
        v.Add(lx); v.Add(ly); v.Add(lz);
        v.Add(nrm[o]); v.Add(nrm[o + 1]); v.Add(nrm[o + 2]);
        v.Add(tan[o]); v.Add(tan[o + 1]); v.Add(tan[o + 2]);
        v.Add(-1f); // binormal sign matching shared/modelfile.js for +U=+X, +V=+Z
        v.Add(u); v.Add(vt);
    }

    // The heights of a coarse version: at its points, the fine heights minus what the coarse surface would stick out around them.
    static float[] Lowered(int step, IEnumerable<(int cx, int cz)> chunks, Func<int, int, int> at, int gw, bool[] validH, float[] y, float[] maxLocal)
    {
        var sink = new float[y.Length];
        foreach (var ch in chunks)
        {
            int x0 = ch.cx * ChunkSize, z0 = ch.cz * ChunkSize;
            for (int z = z0; z < z0 + ChunkSize; z += step) for (int x = x0; x < x0 + ChunkSize; x += step)
            {
                int i00 = at(x, z), i10 = at(x + step, z), i01 = at(x, z + step), i11 = at(x + step, z + step);
                if (!validH[i00] || !validH[i10] || !validH[i01] || !validH[i11]) continue;
                float y00 = y[i00], y10 = y[i10], y01 = y[i01], y11 = y[i11], over = 0; bool main = y00 + y11 >= y10 + y01; // the same split as AddQuadTris
                float Coarse(float u, float v) => main ? (u >= v ? y00 + (y10 - y00) * u + (y11 - y10) * v : y00 + (y11 - y01) * u + (y01 - y00) * v)
                                                       : (u + v <= 1 ? y00 + (y10 - y00) * u + (y01 - y00) * v : y11 + (y01 - y11) * (1 - u) + (y10 - y11) * (1 - v));
                for (int k = 0; k <= step; k++) for (int i = 0; i <= step; i++)
                {
                    int p = i00 + k * gw + i; if (!validH[p]) continue;
                    over = Math.Max(over, Coarse(i / (float)step, k / (float)step) - y[p]);
                    if (i == step || k == step || !validH[p + 1] || !validH[p + gw] || !validH[p + gw + 1]) continue;
                    over = Math.Max(over, Coarse((i + 0.5f) / step, (k + 0.5f) / step) - 0.5f * Math.Max(y[p] + y[p + gw + 1], y[p + 1] + y[p + gw])); // the fine surface folds upwards here
                }
                foreach (int p in new[] { i00, i10, i01, i11 }) sink[p] = Math.Max(sink[p], over);
            }
        }
        var low = (float[])y.Clone();
        for (int p = 0; p < y.Length; p++) if (validH[p] && sink[p] > 0) { float half = HalfStep(maxLocal[p] + sink[p] + 0.25f); low[p] = (float)(Math.Floor((y[p] - sink[p]) / half) * half); }
        return low;
    }

    // Upper-envelope diagonal split with +Y counter-clockwise winding: cross(b-a, c-a).y > 0.
    static void AddQuadTris(List<int> ind, int i00, int i10, int i01, int i11, float y00, float y10, float y01, float y11)
    {
        if (y00 + y11 >= y10 + y01)
        {
            ind.Add(i00); ind.Add(i01); ind.Add(i11);
            ind.Add(i00); ind.Add(i11); ind.Add(i10);
        }
        else
        {
            ind.Add(i00); ind.Add(i01); ind.Add(i10);
            ind.Add(i10); ind.Add(i01); ind.Add(i11);
        }
    }

    // The game repeats the colours of a prop, but not its bumps: outside 0 to 1 they smear ("UV0 Normal Clamp Mode", which is All unless a model says otherwise).
    // So every tile of the picture gets points of its own, and texture positions never leave 0 to 1.
    static ModelFile.Part BuildLod0(List<(int qx, int qz)> quads, bool isAtlas, float cxMid, float czMid, float yO, float tileM, int gx0, int gz0, int gw, float[] snappedY, float[] nrm, float[] tan, Dictionary<(int, int), AtlasSlot> atlasSlots, int atlasSize, int cellSize, int gutter, int inner)
    {
        var verts = new List<float>();
        var inds = new List<int>(quads.Count * 6);
        int GIdx(int x, int z) => (z - gz0) * gw + (x - gx0);

        if (!isAtlas)
        {
            var map = new Dictionary<(int, int, int), int>();
            int tile = (int)tileM;
            foreach (var (qx, qz) in quads)
            {
                int tx = FloorDiv(qx, tile), tz = FloorDiv(qz, tile);
                int GetV(int wx, int wz)
                {
                    int gi = GIdx(wx, wz);
                    if (map.TryGetValue((gi, tx, tz), out int id)) return id;
                    id = verts.Count / 12;
                    map[(gi, tx, tz)] = id;
                    AddVert(verts, wx, wz, wx - cxMid, snappedY[gi] - yO, wz - czMid, gi, nrm, tan, (wx - tx * tile) / tileM, (wz - tz * tile) / tileM);
                    return id;
                }
                int a = GetV(qx, qz), b = GetV(qx + 1, qz), cc = GetV(qx, qz + 1), d = GetV(qx + 1, qz + 1);
                AddQuadTris(inds, a, b, cc, d, snappedY[GIdx(qx, qz)], snappedY[GIdx(qx + 1, qz)], snappedY[GIdx(qx, qz + 1)], snappedY[GIdx(qx + 1, qz + 1)]);
            }
        }
        else
        {
            foreach (var (qx, qz) in quads)
            {
                var slot = atlasSlots[(qx, qz)];
                float u0 = (slot.CellX * cellSize + gutter) / (float)atlasSize;
                float u1 = (slot.CellX * cellSize + gutter + inner) / (float)atlasSize;
                float v0 = (slot.CellY * cellSize + gutter) / (float)atlasSize;
                float v1 = (slot.CellY * cellSize + gutter + inner) / (float)atlasSize;
                int g00 = GIdx(qx, qz), g10 = GIdx(qx + 1, qz), g01 = GIdx(qx, qz + 1), g11 = GIdx(qx + 1, qz + 1);
                int a = verts.Count / 12;
                AddVert(verts, qx, qz, qx - cxMid, snappedY[g00] - yO, qz - czMid, g00, nrm, tan, u0, v0);
                AddVert(verts, qx + 1, qz, qx + 1 - cxMid, snappedY[g10] - yO, qz - czMid, g10, nrm, tan, u1, v0);
                AddVert(verts, qx, qz + 1, qx - cxMid, snappedY[g01] - yO, qz + 1 - czMid, g01, nrm, tan, u0, v1);
                AddVert(verts, qx + 1, qz + 1, qx + 1 - cxMid, snappedY[g11] - yO, qz + 1 - czMid, g11, nrm, tan, u1, v1);
                AddQuadTris(inds, a, a + 1, a + 2, a + 3, snappedY[g00], snappedY[g10], snappedY[g01], snappedY[g11]);
            }
        }
        return new ModelFile.Part { V = verts.ToArray(), I = inds.ToArray() };
    }

    static ModelFile.Part BuildCoarseLod(int x0, int z0, int x1, int z1, int step, float skirt, int matId, bool isAtlas, Dictionary<(int, int), int> quadMat, float cxMid, float czMid, float yO, float tileM, int gx0, int gz0, int gw, bool[] validH, float[] snappedY, float[] lowY, float[] nrm, float[] tan, Dictionary<(int, int), AtlasSlot> atlasSlots, int atlasSize, int cellSize, int gutter, int inner, float localMinY)
    {
        var verts = new List<float>();
        var inds = new List<int>();
        int GIdx(int x, int z) => (z - gz0) * gw + (x - gx0);
        int nx = (x1 - x0) / step, nz = (z1 - z0) / step;
        var owned = new bool[nx * nz];

        for (int cz = 0; cz < nz; cz++)
            for (int cx = 0; cx < nx; cx++)
            {
                int wx0 = x0 + cx * step, wz0 = z0 + cz * step;
                if (!validH[GIdx(wx0, wz0)] || !validH[GIdx(wx0 + step, wz0)] || !validH[GIdx(wx0, wz0 + step)] || !validH[GIdx(wx0 + step, wz0 + step)]) continue;
                int bestMat = -1, bestCount = 0;
                var tally = new Dictionary<int, int>();
                for (int dz = 0; dz < step; dz++)
                    for (int dx = 0; dx < step; dx++)
                        if (quadMat.TryGetValue((wx0 + dx, wz0 + dz), out int m))
                        {
                            int cnt = tally.TryGetValue(m, out int prev) ? prev + 1 : 1;
                            tally[m] = cnt;
                            if (cnt > bestCount) { bestCount = cnt; bestMat = m; }
                        }
                if (bestMat == matId) owned[cz * nx + cx] = true;
            }

        var map = new Dictionary<(int, int, int), int>();
        int tile = Math.Max((int)tileM, step); // far away one picture may cover a whole step
        int GetV(int wx, int wz, int tx, int tz)
        {
            int gi = GIdx(wx, wz);
            if (map.TryGetValue((gi, tx, tz), out int id)) return id;
            id = verts.Count / 12;
            map[(gi, tx, tz)] = id;
            AddVert(verts, wx, wz, wx - cxMid, lowY[gi] - yO, wz - czMid, gi, nrm, tan, (wx - tx * tile) / (float)tile, (wz - tz * tile) / (float)tile);
            return id;
        }

        void AddSkirt(int ax, int az, int bx, int bz, float uA, float vA, float uB, float vB)
        {
            int ga = GIdx(ax, az), gb = GIdx(bx, bz);
            int topA = verts.Count / 12;
            AddVert(verts, ax, az, ax - cxMid, lowY[ga] - yO, az - czMid, ga, nrm, tan, uA, vA);
            AddVert(verts, bx, bz, bx - cxMid, lowY[gb] - yO, bz - czMid, gb, nrm, tan, uB, vB);
            AddVert(verts, ax, az, ax - cxMid, lowY[ga] - yO - skirt, az - czMid, ga, nrm, tan, uA, vA);
            AddVert(verts, bx, bz, bx - cxMid, lowY[gb] - yO - skirt, bz - czMid, gb, nrm, tan, uB, vB);
            inds.Add(topA); inds.Add(topA + 1); inds.Add(topA + 2);
            inds.Add(topA + 1); inds.Add(topA + 3); inds.Add(topA + 2);
        }

        for (int cz = 0; cz < nz; cz++)
            for (int cx = 0; cx < nx; cx++)
            {
                if (!owned[cz * nx + cx]) continue;
                int wx0 = x0 + cx * step, wz0 = z0 + cz * step, wx1 = wx0 + step, wz1 = wz0 + step;
                int g00 = GIdx(wx0, wz0), g10 = GIdx(wx1, wz0), g01 = GIdx(wx0, wz1), g11 = GIdx(wx1, wz1);
                if (!isAtlas)
                {
                    int tx = FloorDiv(wx0, tile), tz = FloorDiv(wz0, tile);
                    float U(int wx) => (wx - tx * tile) / (float)tile; float V(int wz) => (wz - tz * tile) / (float)tile;
                    int a = GetV(wx0, wz0, tx, tz), b = GetV(wx1, wz0, tx, tz), cc = GetV(wx0, wz1, tx, tz), d = GetV(wx1, wz1, tx, tz);
                    AddQuadTris(inds, a, b, cc, d, snappedY[g00], snappedY[g10], snappedY[g01], snappedY[g11]);
                    if (cx == 0 || !owned[cz * nx + cx - 1]) AddSkirt(wx0, wz1, wx0, wz0, U(wx0), V(wz1), U(wx0), V(wz0));
                    if (cx == nx - 1 || !owned[cz * nx + cx + 1]) AddSkirt(wx1, wz0, wx1, wz1, U(wx1), V(wz0), U(wx1), V(wz1));
                    if (cz == 0 || !owned[(cz - 1) * nx + cx]) AddSkirt(wx0, wz0, wx1, wz0, U(wx0), V(wz0), U(wx1), V(wz0));
                    if (cz == nz - 1 || !owned[(cz + 1) * nx + cx]) AddSkirt(wx1, wz1, wx0, wz1, U(wx1), V(wz1), U(wx0), V(wz1));
                }
                else
                {
                    AtlasSlot slot = default; bool found = false;
                    for (int dz = 0; dz < step && !found; dz++)
                        for (int dx = 0; dx < step && !found; dx++)
                            if (atlasSlots.TryGetValue((wx0 + dx, wz0 + dz), out slot)) found = true;
                    float u0 = (slot.CellX * cellSize + gutter) / (float)atlasSize;
                    float u1 = (slot.CellX * cellSize + gutter + inner) / (float)atlasSize;
                    float v0 = (slot.CellY * cellSize + gutter) / (float)atlasSize;
                    float v1 = (slot.CellY * cellSize + gutter + inner) / (float)atlasSize;
                    int a = verts.Count / 12;
                    AddVert(verts, wx0, wz0, wx0 - cxMid, lowY[g00] - yO, wz0 - czMid, g00, nrm, tan, u0, v0);
                    AddVert(verts, wx1, wz0, wx1 - cxMid, lowY[g10] - yO, wz0 - czMid, g10, nrm, tan, u1, v0);
                    AddVert(verts, wx0, wz1, wx0 - cxMid, lowY[g01] - yO, wz1 - czMid, g01, nrm, tan, u0, v1);
                    AddVert(verts, wx1, wz1, wx1 - cxMid, lowY[g11] - yO, wz1 - czMid, g11, nrm, tan, u1, v1);
                    AddQuadTris(inds, a, a + 1, a + 2, a + 3, snappedY[g00], snappedY[g10], snappedY[g01], snappedY[g11]);
                    if (cx == 0 || !owned[cz * nx + cx - 1]) AddSkirt(wx0, wz1, wx0, wz0, u0, v1, u0, v0);
                    if (cx == nx - 1 || !owned[cz * nx + cx + 1]) AddSkirt(wx1, wz0, wx1, wz1, u1, v0, u1, v1);
                    if (cz == 0 || !owned[(cz - 1) * nx + cx]) AddSkirt(wx0, wz0, wx1, wz0, u0, v0, u1, v0);
                    if (cz == nz - 1 || !owned[(cz + 1) * nx + cx]) AddSkirt(wx1, wz1, wx0, wz1, u1, v1, u0, v1);
                }
            }

        return inds.Count == 0 ? BuildBuriedDummy(localMinY) : new ModelFile.Part { V = verts.ToArray(), I = inds.ToArray() };
    }

    static ModelFile.Part BuildBuriedDummy(float localMinY)
    {
        float y = localMinY - 0.5f;
        return new ModelFile.Part
        {
            V = new[]
            {
                0f, y, 0f, 0, 1, 0, 1, 0, 0, -1, 0.1f, 0.1f,
                0f, y, 0.05f, 0, 1, 0, 1, 0, 0, -1, 0.1f, 0.11f,
                0.05f, y, 0f, 0, 1, 0, 1, 0, 0, -1, 0.11f, 0.1f
            },
            I = new[] { 0, 1, 2 }
        };
    }
}
