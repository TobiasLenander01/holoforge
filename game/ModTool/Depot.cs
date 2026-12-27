// Reads and patches the game's "ShaderBlockDepot" files, which hold the shader settings and textures of a model per level of detail and section.
// Everything is changed in place, so all bytes this code doesn't know stay as the game wrote them.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Frosty.Hash;

sealed class Depot
{
    public enum Kind { Lod, Settings, Group, Mesh, Variation, Names }
    public sealed class Value { public uint name, type; public int at, size; }
    public sealed class Block { public Kind kind; public int at; public List<Block> children = new List<Block>(); public List<Value> values = new List<Value>(); }
    public const uint Texture = 0xad0abfd3;

    public readonly byte[] Data; public readonly List<Block> Blocks = new List<Block>();
    public IEnumerable<Block> Lods => Blocks.Where(b => b.kind == Kind.Lod);
    public static uint Hash(string name) => (uint)Fnv1.HashString(name.ToLower());
    // How the game finds the settings of a model: name of the mesh set, name of the look, level of detail.
    public static ulong LodHash(uint mesh, uint variation, int lod) => CityHash.Hash64(BitConverter.GetBytes(mesh).Concat(BitConverter.GetBytes(variation)).Concat(BitConverter.GetBytes(lod)).ToArray());

    public Depot(byte[] data, byte[] meta)
    {
        Data = data; int count = BitConverter.ToInt32(meta, 12); if (count < 0 || count * 16 > data.Length) throw new Exception("Unknown shader file.");
        for (int i = 0; i < count; i++) { int kind = I32(i * 16 + 8); if (kind < 0 || kind > 5) throw new Exception("Unknown shader file."); Blocks.Add(new Block { kind = (Kind)kind, at = I32(i * 16) }); }
        foreach (var b in Blocks)
        {
            if (b.kind == Kind.Names || b.kind == Kind.Variation) continue;
            int from = I32(b.at + 8), n = I32(b.at + 16);
            if (b.kind == Kind.Lod || b.kind == Kind.Group) { for (int i = 0; i < n; i++) { int k = I32(from + i * 4); if (k < 0 || k >= count) throw new Exception("Unknown shader file."); b.children.Add(Blocks[k]); } continue; }
            int p = from + 4; n = I32(from);
            for (int i = 0; i < n; i++)
            {
                uint type = BitConverter.ToUInt32(data, p + 8), name = (uint)(BitConverter.ToUInt16(data, p + 14) << 16 | BitConverter.ToUInt16(data, p + 6)); int size = type == Texture ? 16 : I32(p + 16);
                b.values.Add(new Value { name = name, type = type, at = p + 20, size = size }); p += 20 + size;
            }
        }
    }

    int I32(int at) => BitConverter.ToInt32(Data, at);
    public ulong HashOf(Block b) => BitConverter.ToUInt64(Data, b.kind == Kind.Names ? b.at + 8 : b.at);
    public Guid GuidAt(int at) { var b = new byte[16]; Buffer.BlockCopy(Data, at, b, 0, 16); return new Guid(b); }

    static IEnumerable<Block> Under(Block b) => new[] { b }.Concat(b.children.SelectMany(Under));
    // All settings below a block, e.g. of one section: lods[0].children[section].
    public IEnumerable<Value> Values(Block b) => Under(b).SelectMany(x => x.values);
    // Every picture the file names, in any block.
    public IEnumerable<Guid> Pictures => Blocks.SelectMany(b => b.values).Where(v => v.type == Texture).Select(v => GuidAt(v.at)).Where(id => id != Guid.Empty).Distinct();
    public IEnumerable<(uint name, Guid id)> Textures(Block b) => Values(b).Where(v => v.type == Texture).Select(v => (v.name, GuidAt(v.at)));
}
