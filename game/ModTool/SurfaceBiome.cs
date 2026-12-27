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

        int cloudyBundle = cloudyEntry.Bundles[0];
        string tag = string.IsNullOrWhiteSpace(c.scene.name) ? "Bare" : c.scene.name;
        string veName = $"Custom/Levels/{tag}/Lighting/VE_Cloudy_Clear";
        for (int n = 2; Am.GetEbxEntry(veName) != null; n++) veName = $"Custom/Levels/{tag}/Lighting/VE_Cloudy_Clear_{n}";

        var ve = ModelAssets.Copy(origVe, veName);
        var sun = ve.Objects.FirstOrDefault(x => x.GetType().Name == "OutdoorLightComponentData");
        if (sun != null) LightFeature.SetRaw(sun, "CloudShadowEnable", 0f);
        ve.Update();
        Am.AddEbx(veName, ve, cloudyBundle);
        c.AddedEbx(veName);
        c.ClonedVe[origVePath] = veName;

        var cloudy = c.Open(cloudyPath);
        int idx = -1, changed = 0;
        foreach (dynamic o in cloudy.Objects)
        {
            idx++;
            if (o.GetType().Name != "VisualEnvironmentReferenceObjectData") continue;
            PointerRef bp = o.Blueprint;
            if (bp.Type != PointerRefType.External || bp.External.FileGuid != origVe.Guid) continue;
            o.Blueprint = ModelAssets.To(ve);
            cloudy.AddDependency(ve.FileGuid);
            c.Allow(cloudyPath, idx + ".Blueprint");
            changed++;
        }
        if (changed > 0) c.Note("canopy cloud shadows off");
    }
}
