// Clean lighting and terrain occlusion fixes applied to scratch-built bare planets.
// Never modifies shared VisualEnvironment assets in place: clones per planet inside the weather subworld.
using System;
using System.Collections.Generic;
using System.Linq;
using Frosty.Core;
using FrostySdk.Ebx;
using FrostySdk.IO;
using FrostySdk.Managers;

static class SurfaceBiome
{
    static AssetManager Am => Game.Am;

    // Disables terrain occlusion on bare maps so reshaped hills, shadows and grass tufts never vanish by view angle.
    public static void DisableTerrainOccluder(ExportContext c, string home)
    {
        var tdEntry = Am.EnumerateEbx("TerrainData").FirstOrDefault(e => e.Name.ToLower().StartsWith(home));
        if (tdEntry == null) return;
        var td = c.Open(tdEntry.Name);
        dynamic root = td.RootObject;
        if (!(bool)root.OccluderEnable) return;
        root.OccluderEnable = false;
        c.Allow(tdEntry.Name, c.IndexOf(td, (object)root) + ".OccluderEnable");
    }

    // Turns off harsh static canopy cloud shadows (e.g. Takodana's CloudShadowExponent=4 canopy texture)
    // by cloning the weather VisualEnvironment per planet so the original map stays untouched.
    public static void ClearCloudShadows(ExportContext c, string home)
    {
        if (!c.scene.level.EndsWith("/Takodana_01", StringComparison.OrdinalIgnoreCase)) return;
        const string cloudyPath = "Levels/MP/Takodana_01/Cloudy";
        const string origVePath = "Levels/Lighting/Takodana/VE_PV_Takodana_Cloudy_01";
        var cloudyEntry = Am.GetEbxEntry(cloudyPath);
        var origVe = Am.GetEbxEntry(origVePath);
        if (cloudyEntry == null || origVe == null) return;

        int changed = OwnSky(c, origVe, new[] { cloudyEntry }, "VE_Cloudy_Clear", sun => LightFeature.SetRaw(sun, "CloudShadowEnable", 0f));
        if (changed > 0) c.Note("canopy cloud shadows off");
    }

    // Some skies are shared between maps. A planet with ground of meshes changes its suns (LightFeature.NoGroundShadows), so it gets its own copy of each of those,
    // and the original map stays as it is. Skies in the folder of the level get a copy anyway (NewMap.Move.cs).
    public static void OwnSuns(ExportContext c, string home, IEnumerable<string> skies)
    {
        string tail = home.Substring(Math.Max(0, home.IndexOf("levels/")));
        foreach (string name in skies.Where(n => !c.ClonedVe.ContainsKey(n)).ToList())
        {
            var sky = Am.GetEbxEntry(name); if (sky == null || sky.Name.ToLower().StartsWith(home)) continue;
            if (sky.Name.ToLower().Contains(tail) && sky.Bundles.All(b => Am.GetBundleEntry(b).Name.StartsWith("win32/" + home, StringComparison.OrdinalIgnoreCase))) continue;
            if (!LightFeature.GroundShadows(Am.GetEbx(sky, true))) continue;
            var users = Am.EnumerateEbx().Where(e => !e.IsAdded && e.Name.ToLower().StartsWith(home) && e.EnumerateDependencies().Contains(sky.Guid)).ToArray();
            if (users.Length > 0) OwnSky(c, sky, users, sky.Name.Split('/').Last(), null);
        }
    }

    // Copies a sky for this planet and lets the given parts of the level use the copy. Returns how many places use it now.
    static int OwnSky(ExportContext c, EbxAssetEntry sky, EbxAssetEntry[] users, string name, Action<object> change)
    {
        string tag = string.IsNullOrWhiteSpace(c.scene.name) ? "Bare" : c.scene.name;
        string first = $"Custom/Levels/{tag}/Lighting/{name}", veName = first;
        for (int n = 2; Am.GetEbxEntry(veName) != null; n++) veName = $"{first}_{n}";

        var ve = ModelAssets.Copy(sky, veName);
        var sun = ve.Objects.FirstOrDefault(x => x.GetType().Name == "OutdoorLightComponentData");
        if (sun != null) change?.Invoke(sun);
        ve.Update();
        Am.AddEbx(veName, ve, users.SelectMany(u => u.Bundles).Distinct().ToArray());
        c.AddedEbx(veName);
        c.ClonedVe[sky.Name] = veName;

        int changed = 0;
        foreach (var user in users)
        {
            var part = c.Open(user.Name);
            int idx = -1, here = 0;
            foreach (dynamic o in part.Objects)
            {
                idx++;
                if (o.GetType().Name != "VisualEnvironmentReferenceObjectData") continue;
                PointerRef bp = o.Blueprint;
                if (bp.Type != PointerRefType.External || bp.External.FileGuid != sky.Guid) continue;
                o.Blueprint = ModelAssets.To(ve);
                c.Allow(user.Name, idx + ".Blueprint");
                here++;
            }
            if (here > 0) part.AddDependency(ve.FileGuid);
            changed += here;
        }
        return changed;
    }
}
