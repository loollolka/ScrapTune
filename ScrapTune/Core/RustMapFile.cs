using K4os.Compression.LZ4;

namespace ScrapTune.Core;

/// <summary>Terrain heights in metres on an N×N grid. Row 0 is the south edge, column 0 the west edge (like Rust+ coordinates).</summary>
public sealed record Terrain(int WorldSize, int N, float[] Heights, string File)
{
    public float At(int row, int col) => Heights[row * N + col];
}

/// <summary>
/// Reads the island's relief from the .map file Rust keeps in its «maps» folder for every server you join.
/// Only the «terrain» height map is read; prefabs and the other layers are skipped. The file is never changed.
/// </summary>
public static class RustMapFile
{
    public static string? MapsFolder => RustGame.Folder is { } f && Directory.Exists(Path.Combine(f, "maps")) ? Path.Combine(f, "maps") : null;

    /// <summary>The newest map file of this world size written after the wipe (Rust saves it when you join the server).</summary>
    public static FileInfo? FindFor(int worldSize, DateTime? wipeUtc)
    {
        if (MapsFolder is not { } folder || worldSize <= 0) return null;
        var candidates = new DirectoryInfo(folder).GetFiles("*.map")
            .Where(f => f.Length > 1_000_000)
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Take(25)
            .Where(f => SizeOf(f.FullName) == worldSize)
            .ToList();
        if (wipeUtc is { } wipe && candidates.FirstOrDefault(f => f.LastWriteTimeUtc >= wipe.AddHours(-1)) is { } fresh) return fresh;
        return candidates.FirstOrDefault();
    }

    /// <summary>World size from the first field of the map, without reading the rest.</summary>
    public static int SizeOf(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            using var data = Open(file);
            var reader = new ProtoReader(data);
            while (reader.NextField(out int field, out int wire))
            {
                if (field == 1 && wire == 0) return (int)reader.Varint();
                reader.Skip(wire);
            }
        }
        catch (Exception e)
        {
            Log.Error("map size " + Path.GetFileName(path), e);
        }
        return 0;
    }

    public static Terrain Load(string path, int n)
    {
        using var file = File.OpenRead(path);
        using var data = Open(file);
        var reader = new ProtoReader(data);
        int size = 0;
        while (reader.NextField(out int field, out int wire))
        {
            if (field == 1 && wire == 0) { size = (int)reader.Varint(); continue; }
            if (field != 2 || wire != 2) { reader.Skip(wire); continue; } // prefabs and paths come after the maps

            long end = reader.Position + (long)reader.Varint();
            string name = "";
            byte[]? heights = null;
            while (reader.Position < end && reader.NextField(out int inner, out int innerWire))
            {
                if (inner == 1 && innerWire == 2) name = reader.String();
                else if (inner == 2 && innerWire == 2 && name == "terrain") heights = reader.Bytes();
                else reader.Skip(innerWire);
            }
            if (heights != null) return Downsample(heights, size, n, path);
        }
        throw new InvalidDataException(Loc.T("В файле карты нет рельефа.", "The map file has no terrain."));
    }

    static Terrain Downsample(byte[] raw, int size, int n, string path)
    {
        int res = (int)Math.Sqrt(raw.Length / 2);
        var heights = new float[n * n];
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
            {
                int sr = (int)((long)r * (res - 1) / (n - 1)), sc = (int)((long)c * (res - 1) / (n - 1));
                // Rust stores heights as 0…32767 over 1000 m, starting 500 m below sea level.
                heights[r * n + c] = BitConverter.ToUInt16(raw, (sr * res + sc) * 2) / 32767f * 1000f - 500f;
            }
        return new Terrain(size, n, heights, path);
    }

    /// <summary>Version (and, from version 10, a timestamp), then lz4net «LZ4Stream» chunks with the protobuf world data.</summary>
    static Stream Open(FileStream file)
    {
        var header = new BinaryReader(file);
        uint version = header.ReadUInt32();
        if (version >= 10) header.ReadInt64();
        return new ChunkStream(file);
    }

    /// <summary>The lz4net chunk format: varint flags, varint length, varint stored length when compressed, then an LZ4 block.</summary>
    sealed class ChunkStream(Stream inner) : Stream
    {
        byte[] _buffer = Array.Empty<byte>();
        byte[] _source = Array.Empty<byte>();
        int _pos, _len;
        long _total;

        ulong Varint()
        {
            ulong result = 0;
            for (int shift = 0; ; shift += 7)
            {
                int b = inner.ReadByte();
                if (b < 0) throw new EndOfStreamException();
                result |= (ulong)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) return result;
            }
        }

        bool Next()
        {
            if (inner.Position >= inner.Length) return false;
            int flags = (int)Varint();
            int original = (int)Varint();
            bool compressed = (flags & 1) != 0;
            int stored = compressed ? (int)Varint() : original;
            if (_source.Length < stored) _source = new byte[stored];
            inner.ReadExactly(_source, 0, stored);
            if (_buffer.Length < original) _buffer = new byte[original];
            if (compressed)
            {
                _len = LZ4Codec.Decode(_source, 0, stored, _buffer, 0, original);
                if (_len != original) throw new InvalidDataException(Loc.T("Файл карты повреждён.", "The map file is damaged."));
            }
            else
            {
                Array.Copy(_source, _buffer, stored);
                _len = stored;
            }
            _pos = 0;
            return true;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_pos >= _len && !Next()) return 0;
            int n = Math.Min(count, _len - _pos);
            Array.Copy(_buffer, _pos, buffer, offset, n);
            _pos += n;
            _total += n;
            return n;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _total; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>Just enough protobuf reading for the world file.</summary>
    sealed class ProtoReader(Stream s)
    {
        readonly byte[] _scratch = new byte[81920];
        public long Position { get; private set; }

        int Byte()
        {
            int b = s.ReadByte();
            if (b >= 0) Position++;
            return b;
        }

        public bool NextField(out int field, out int wire)
        {
            field = wire = 0;
            ulong tag = 0;
            for (int shift = 0; ; shift += 7)
            {
                int b = Byte();
                if (b < 0) return false;
                tag |= (ulong)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) break;
            }
            field = (int)(tag >> 3);
            wire = (int)(tag & 7);
            return field != 0;
        }

        public ulong Varint()
        {
            ulong result = 0;
            for (int shift = 0; ; shift += 7)
            {
                int b = Byte();
                if (b < 0) throw new EndOfStreamException();
                result |= (ulong)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) return result;
            }
        }

        public byte[] Bytes()
        {
            var data = new byte[(int)Varint()];
            s.ReadExactly(data);
            Position += data.Length;
            return data;
        }

        public string String() => System.Text.Encoding.UTF8.GetString(Bytes());

        public void Skip(int wire)
        {
            switch (wire)
            {
                case 0: Varint(); break;
                case 1: SkipBytes(8); break;
                case 2: SkipBytes((long)Varint()); break;
                case 5: SkipBytes(4); break;
                default: throw new InvalidDataException(Loc.T("Неизвестный формат файла карты.", "Unknown map file format."));
            }
        }

        void SkipBytes(long count)
        {
            while (count > 0)
            {
                int n = s.Read(_scratch, 0, (int)Math.Min(_scratch.Length, count));
                if (n <= 0) throw new EndOfStreamException();
                count -= n;
                Position += n;
            }
        }
    }
}
