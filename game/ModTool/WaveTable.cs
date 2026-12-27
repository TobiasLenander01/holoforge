// The table that comes with a NewWaveAsset: small column tables with the length, size and loop points of every sound.
using System;
using System.Collections.Generic;
using System.Linq;

sealed class WaveTable
{
    const uint Variations = 0xa29af127, Segments = 0x3fe2afd5, Chunks = 0xa28d4a0d;
    const uint ChunkOf = 0x4e5b3721, FirstSegment = 0xe4660a62, SegmentCount = 0xd00a6005, FirstLoop = 0x03da5b4e, LastLoop = 0x6b89f83e, Seconds = 0x6cfcce5b, Offset = 0xe8e591dd, Size = 0xdc19107b;
    sealed class Column { public int At, Rows, Type, Kind, Shift, Width, Step; public uint Base; public int Data; }
    public sealed class Variation { public int Chunk, First, Count, LoopFirst, LoopLast; }

    public readonly byte[] Data;
    readonly Dictionary<(uint, uint), Column> columns = new Dictionary<(uint, uint), Column>();
    uint U(int o) => BitConverter.ToUInt32(Data, o);

    public WaveTable(byte[] data)
    {
        Data = (byte[])data.Clone(); if (U(0) != 0x656c4253 || U(4) != data.Length) throw new Exception("not a sound table");
        for (int p = 0x50, t; (t = (int)U(p)) != 0 && t + 0x48 <= data.Length && U(t) == 0x44534554; p += 8)
        {
            int rows = (int)U(t + 0x38), count = BitConverter.ToUInt16(Data, t + 0x3c); uint id = U(t + 8);
            for (int c = 0; c < count; c++)
            {
                int o = t + 0x48 + c * 24;
                columns[(id, U(o))] = new Column { At = o, Rows = rows, Type = Data[o + 4], Kind = Data[o + 5], Shift = Data[o + 6], Width = Data[o + 7], Step = BitConverter.ToInt16(Data, o + 6), Base = U(o + 8), Data = (int)U(o + 16) };
            }
            if (U(p + 4) == 0xffffffff) break;
        }
    }

    uint Raw(int o, int width) { uint v = 0; for (int i = width - 1; i >= 0; i--) v = v << 8 | Data[o + i]; return v; }

    uint[] Read(uint table, uint name)
    {
        if (!columns.TryGetValue((table, name), out var c)) throw new Exception("unknown sound table");
        var v = new uint[c.Rows];
        for (int r = 0; r < c.Rows; r++)
        {
            if (c.Kind == 0) v[r] = c.Base;
            else if (c.Kind == 1) v[r] = (uint)(c.Base + c.Step * r);
            else if (c.Kind == 2) v[r] = c.Base + (Raw(c.Data + r * c.Width, c.Width) << c.Shift);
            else if (c.Kind == 3) // a list of distinct values, then packed positions in that list
            {
                int bit = r * c.Shift, at = c.Data + (int)c.Base * c.Width + bit / 8, i = (int)((Data[at] | (at + 1 < Data.Length ? Data[at + 1] : 0) << 8) >> bit % 8 & (1 << c.Shift) - 1);
                if (i >= c.Base) throw new Exception("damaged sound table"); v[r] = Raw(c.Data + i * c.Width, c.Width);
            }
            else throw new Exception("unknown sound table column");
        }
        return v;
    }

    static float F(uint v) => BitConverter.ToSingle(BitConverter.GetBytes(v), 0);
    public uint[] Sizes => Read(Chunks, Size);
    public float[] Lengths => Read(Segments, Seconds).Select(F).ToArray();
    public uint[] Offsets => Read(Segments, Offset).Select(v => v - 1).ToArray();
    public List<Variation> All()
    {
        uint[] chunk = Read(Variations, ChunkOf), first = Read(Variations, FirstSegment), count = Read(Variations, SegmentCount), a = Read(Variations, FirstLoop), b = Read(Variations, LastLoop);
        return chunk.Select((v, i) => new Variation { Chunk = (int)(v - 1) / 2, First = (int)first[i], Count = (int)count[i], LoopFirst = (int)a[i], LoopLast = (int)b[i] }).ToList();
    }

    // Changes one value where it stands. False: the packed column has no room for it.
    bool Write(uint table, uint name, int row, uint value)
    {
        var c = columns[(table, name)]; var all = Read(table, name); if (all[row] == value) return true;
        if (c.Kind == 0 && c.Rows == 1) { BitConverter.GetBytes(value).CopyTo(Data, c.At + 8); c.Base = value; return true; }
        if (c.Kind != 2 || value < c.Base || (value - c.Base & (1u << c.Shift) - 1) != 0 || c.Width < 4 && value - c.Base >> c.Shift >= 1u << c.Width * 8) return false;
        // A sorted copy of the packed values follows the column.
        int sorted = c.Data + c.Rows * c.Width; uint[] Sorted() => Enumerable.Range(0, c.Rows).Select(r => Raw(c.Data + r * c.Width, c.Width)).OrderBy(v => v).ToArray();
        void Put(int o, uint v) { for (int i = 0; i < c.Width; i++) Data[o + i] = (byte)(v >> i * 8); }
        var before = Sorted(); for (int r = 0; r < c.Rows; r++) if (Raw(sorted + r * c.Width, c.Width) != before[r]) return false;
        Put(c.Data + row * c.Width, value - c.Base >> c.Shift); var after = Sorted(); for (int r = 0; r < c.Rows; r++) Put(sorted + r * c.Width, after[r]);
        return true;
    }

    public bool SetLength(int chunk, int size, int segment, float seconds) =>
        Write(Chunks, Size, chunk, (uint)size) && Write(Segments, Seconds, segment, BitConverter.ToUInt32(BitConverter.GetBytes(seconds), 0));
}
