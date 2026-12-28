// Frosty writes the fields of an object in the order .NET lists them, and the game reads them by place. .NET puts a property first
// once anything has asked for it by name, so the fields of that type land in each other's places: a distance becomes a pointer,
// and the game crashes while it loads the file. Listing every type before anything else, and holding on to the lists, keeps the order.
using System;
using System.Linq;
using System.Reflection;
using FrostySdk.Attributes;

static class FieldOrder
{
    const BindingFlags Own = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
    static (Type type, PropertyInfo[] fields)[] kept; // .NET forgets the order when nobody holds the lists

    public static void Keep() => kept = FrostySdk.TypeLibrary.GetType("LevelData").Assembly.GetTypes().Where(t => t.Namespace == "FrostySdk.Ebx" && !t.IsEnum).Select(t => (t, t.GetProperties(Own))).ToArray();

    // In every type of the game, each field lies behind the one before it.
    public static void Check()
    {
        if (kept == null || kept.Length < 1000) throw new Exception("The types of the game were not read.");
        foreach (var k in kept) if (!InOrder(k.type)) throw new Exception($"This mod would crash the game, so it was not made: the fields of {k.type.Name} are in the wrong order.");
    }

    static bool InOrder(Type t)
    {
        long last = -1;
        foreach (var p in t.GetProperties(Own))
        {
            if (p.Name == "__InstanceGuid" || p.IsDefined(typeof(IsTransientAttribute), false)) continue;
            var place = p.GetCustomAttribute<EbxFieldMetaAttribute>(false); if (place == null) continue;
            if (place.Offset < last) return false; last = place.Offset;
        }
        return true;
    }
}
