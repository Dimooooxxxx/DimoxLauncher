using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace DimoxLauncher.Utilities;

/// <summary>
/// Minimal, dependency-free Minecraft NBT reader/writer. It supports every tag type used by
/// level.dat and servers.dat (including gzip-compressed files) and deliberately keeps a
/// generic tree so unknown fields survive a read/modify/write cycle.
/// </summary>
public enum NbtTagType : byte
{
    End = 0,
    Byte = 1,
    Short = 2,
    Int = 3,
    Long = 4,
    Float = 5,
    Double = 6,
    ByteArray = 7,
    String = 8,
    List = 9,
    Compound = 10,
    IntArray = 11,
    LongArray = 12
}

public abstract class NbtTag
{
    public abstract NbtTagType Type { get; }
}

public sealed class NbtByte : NbtTag
{
    public NbtByte(byte value) => Value = value;
    public byte Value { get; set; }
    public override NbtTagType Type => NbtTagType.Byte;
}

public sealed class NbtShort : NbtTag
{
    public NbtShort(short value) => Value = value;
    public short Value { get; set; }
    public override NbtTagType Type => NbtTagType.Short;
}

public sealed class NbtInt : NbtTag
{
    public NbtInt(int value) => Value = value;
    public int Value { get; set; }
    public override NbtTagType Type => NbtTagType.Int;
}

public sealed class NbtLong : NbtTag
{
    public NbtLong(long value) => Value = value;
    public long Value { get; set; }
    public override NbtTagType Type => NbtTagType.Long;
}

public sealed class NbtFloat : NbtTag
{
    public NbtFloat(float value) => Value = value;
    public float Value { get; set; }
    public override NbtTagType Type => NbtTagType.Float;
}

public sealed class NbtDouble : NbtTag
{
    public NbtDouble(double value) => Value = value;
    public double Value { get; set; }
    public override NbtTagType Type => NbtTagType.Double;
}

public sealed class NbtString : NbtTag
{
    public NbtString(string value) => Value = value;
    public string Value { get; set; }
    public override NbtTagType Type => NbtTagType.String;
}

public sealed class NbtByteArray : NbtTag
{
    public NbtByteArray(byte[] value) => Value = value;
    public byte[] Value { get; set; }
    public override NbtTagType Type => NbtTagType.ByteArray;
}

public sealed class NbtIntArray : NbtTag
{
    public NbtIntArray(int[] value) => Value = value;
    public int[] Value { get; set; }
    public override NbtTagType Type => NbtTagType.IntArray;
}

public sealed class NbtLongArray : NbtTag
{
    public NbtLongArray(long[] value) => Value = value;
    public long[] Value { get; set; }
    public override NbtTagType Type => NbtTagType.LongArray;
}

public sealed class NbtList : NbtTag
{
    public NbtList() => Items = new List<NbtTag>();
    public NbtList(NbtTagType elementType, IEnumerable<NbtTag> items)
    {
        ElementType = elementType;
        Items = new List<NbtTag>(items);
    }

    public NbtTagType ElementType { get; set; } = NbtTagType.End;
    public List<NbtTag> Items { get; }

    public void Add(NbtTag tag)
    {
        if (Items.Count == 0)
            ElementType = tag.Type;
        Items.Add(tag);
    }

    public override NbtTagType Type => NbtTagType.List;
}

public sealed class NbtCompound : NbtTag
{
    public NbtCompound() => Children = new Dictionary<string, NbtTag>(StringComparer.Ordinal);
    public NbtCompound(IDictionary<string, NbtTag> children) => Children = new Dictionary<string, NbtTag>(children, StringComparer.Ordinal);

    public Dictionary<string, NbtTag> Children { get; }
    public override NbtTagType Type => NbtTagType.Compound;

    public NbtTag? this[string key]
    {
        get => Children.TryGetValue(key, out var value) ? value : null;
        set
        {
            if (value is null) Children.Remove(key);
            else Children[key] = value;
        }
    }

    public string? GetString(string key) => this[key] is NbtString value ? value.Value : null;
    public NbtCompound? GetCompound(string key) => this[key] as NbtCompound;
    public NbtList? GetList(string key) => this[key] as NbtList;

    public long? GetLong(string key) => this[key] switch
    {
        NbtLong value => value.Value,
        NbtInt value => value.Value,
        NbtShort value => value.Value,
        _ => null
    };

    public int? GetInt(string key) => this[key] switch
    {
        NbtInt value => value.Value,
        NbtShort value => value.Value,
        NbtByte value => value.Value,
        _ => null
    };

    public NbtCompound DeepClone()
    {
        var clone = new NbtCompound();
        foreach (var (key, value) in Children)
            clone.Children[key] = Clone(value);
        return clone;
    }

    private static NbtTag Clone(NbtTag tag) => tag switch
    {
        NbtByte value => new NbtByte(value.Value),
        NbtShort value => new NbtShort(value.Value),
        NbtInt value => new NbtInt(value.Value),
        NbtLong value => new NbtLong(value.Value),
        NbtFloat value => new NbtFloat(value.Value),
        NbtDouble value => new NbtDouble(value.Value),
        NbtString value => new NbtString(value.Value),
        NbtByteArray value => new NbtByteArray((byte[])value.Value.Clone()),
        NbtIntArray value => new NbtIntArray((int[])value.Value.Clone()),
        NbtLongArray value => new NbtLongArray((long[])value.Value.Clone()),
        NbtList value => new NbtList(value.ElementType, value.Items.Select(Clone)),
        NbtCompound value => value.DeepClone(),
        _ => throw new NotSupportedException($"Unknown NBT tag {tag.Type}.")
    };
}

public static class NbtFile
{
    public static NbtCompound Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return Read(stream, bigEndian: true);
    }

    internal static NbtCompound ReadLegacyLittleEndian(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return Read(stream, bigEndian: false);
    }

    public static NbtCompound Read(Stream stream) => Read(stream, bigEndian: true);

    private static NbtCompound Read(Stream stream, bool bigEndian)
    {
        using var buffered = new BufferedStream(stream, 8192);
        var first = buffered.ReadByte();
        if (first < 0) throw new InvalidDataException("The NBT file is empty.");
        var second = buffered.ReadByte();
        Stream input = buffered;
        GZipStream? gzipStream = null;
        if (first == 0x1F && second == 0x8B)
        {
            buffered.Position = 0;
            gzipStream = new GZipStream(buffered, CompressionMode.Decompress, leaveOpen: true);
            input = gzipStream;
        }
        else
        {
            buffered.Position = 0;
        }

        try
        {
            var type = (NbtTagType)ReadByte(input);
            if (type != NbtTagType.Compound)
                throw new InvalidDataException("The NBT root is not a compound.");
            ReadString(input, bigEndian); // root name
            return ReadCompoundPayload(input, bigEndian);
        }
        finally
        {
            gzipStream?.Dispose();
        }
    }

    public static void Write(string path, NbtCompound root, bool gzip = true)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        var temp = path + ".tmp";
        using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            Stream output = gzip ? new GZipStream(file, CompressionLevel.Optimal, leaveOpen: true) : file;
            try
            {
                output.WriteByte((byte)NbtTagType.Compound);
                WriteString(output, string.Empty);
                WriteCompoundPayload(output, root);
                output.Flush();
            }
            finally
            {
                if (gzip) output.Dispose();
            }
        }
        File.Move(temp, path, true);
    }

    private static NbtCompound ReadCompoundPayload(Stream input, bool bigEndian)
    {
        var compound = new NbtCompound();
        while (true)
        {
            var type = (NbtTagType)ReadByte(input);
            if (type == NbtTagType.End) break;
            var name = ReadString(input, bigEndian);
            compound.Children[name] = ReadPayload(input, type, bigEndian);
        }
        return compound;
    }

    private static NbtTag ReadPayload(Stream input, NbtTagType type, bool bigEndian) => type switch
    {
        NbtTagType.Byte => new NbtByte(ReadByte(input)),
        NbtTagType.Short => new NbtShort(ReadInt16(input, bigEndian)),
        NbtTagType.Int => new NbtInt(ReadInt32(input, bigEndian)),
        NbtTagType.Long => new NbtLong(ReadInt64(input, bigEndian)),
        NbtTagType.Float => new NbtFloat(ReadSingle(input, bigEndian)),
        NbtTagType.Double => new NbtDouble(ReadDouble(input, bigEndian)),
        NbtTagType.ByteArray => new NbtByteArray(ReadBytes(input, bigEndian)),
        NbtTagType.String => new NbtString(ReadString(input, bigEndian)),
        NbtTagType.List => ReadList(input, bigEndian),
        NbtTagType.Compound => ReadCompoundPayload(input, bigEndian),
        NbtTagType.IntArray => new NbtIntArray(ReadInts(input, bigEndian)),
        NbtTagType.LongArray => new NbtLongArray(ReadLongs(input, bigEndian)),
        _ => throw new InvalidDataException($"Unknown NBT tag type {(byte)type}.")
    };

    private static NbtList ReadList(Stream input, bool bigEndian)
    {
        var elementType = (NbtTagType)ReadByte(input);
        var count = ReadInt32(input, bigEndian);
        if (count < 0 || count > 10_000_000)
            throw new InvalidDataException("Invalid NBT list length.");
        var list = new NbtList { ElementType = elementType };
        for (var i = 0; i < count; i++)
            list.Items.Add(ReadPayload(input, elementType, bigEndian));
        return list;
    }

    private static void WriteCompoundPayload(Stream output, NbtCompound compound)
    {
        foreach (var (name, tag) in compound.Children)
        {
            output.WriteByte((byte)tag.Type);
            WriteString(output, name);
            WritePayload(output, tag);
        }
        output.WriteByte((byte)NbtTagType.End);
    }

    private static void WritePayload(Stream output, NbtTag tag)
    {
        switch (tag)
        {
            case NbtByte value: output.WriteByte(value.Value); break;
            case NbtShort value: WriteInt16(output, value.Value); break;
            case NbtInt value: WriteInt32(output, value.Value); break;
            case NbtLong value: WriteInt64(output, value.Value); break;
            case NbtFloat value: WriteSingle(output, value.Value); break;
            case NbtDouble value: WriteDouble(output, value.Value); break;
            case NbtByteArray value:
                WriteInt32(output, value.Value.Length);
                output.Write(value.Value);
                break;
            case NbtString value: WriteString(output, value.Value); break;
            case NbtList value:
                output.WriteByte((byte)(value.Items.Count == 0 ? NbtTagType.End : value.ElementType));
                WriteInt32(output, value.Items.Count);
                foreach (var item in value.Items) WritePayload(output, item);
                break;
            case NbtCompound value: WriteCompoundPayload(output, value); break;
            case NbtIntArray value:
                WriteInt32(output, value.Value.Length);
                foreach (var item in value.Value) WriteInt32(output, item);
                break;
            case NbtLongArray value:
                WriteInt32(output, value.Value.Length);
                foreach (var item in value.Value) WriteInt64(output, item);
                break;
            default:
                throw new NotSupportedException($"Unknown NBT tag {tag.Type}.");
        }
    }

    private static byte ReadByte(Stream input)
    {
        var value = input.ReadByte();
        if (value < 0) throw new InvalidDataException("Unexpected end of NBT stream.");
        return (byte)value;
    }

    private static void ReadExact(Stream input, Span<byte> buffer)
    {
        try
        {
            input.ReadExactly(buffer);
        }
        catch (EndOfStreamException ex)
        {
            throw new InvalidDataException("Truncated NBT payload.", ex);
        }
    }

    private static short ReadInt16(Stream input, bool bigEndian)
    {
        Span<byte> buffer = stackalloc byte[2];
        ReadExact(input, buffer);
        return bigEndian ? BinaryPrimitives.ReadInt16BigEndian(buffer) : BinaryPrimitives.ReadInt16LittleEndian(buffer);
    }

    private static ushort ReadUInt16(Stream input, bool bigEndian)
    {
        Span<byte> buffer = stackalloc byte[2];
        ReadExact(input, buffer);
        return bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(buffer) : BinaryPrimitives.ReadUInt16LittleEndian(buffer);
    }

    private static int ReadInt32(Stream input, bool bigEndian)
    {
        Span<byte> buffer = stackalloc byte[4];
        ReadExact(input, buffer);
        return bigEndian ? BinaryPrimitives.ReadInt32BigEndian(buffer) : BinaryPrimitives.ReadInt32LittleEndian(buffer);
    }

    private static long ReadInt64(Stream input, bool bigEndian)
    {
        Span<byte> buffer = stackalloc byte[8];
        ReadExact(input, buffer);
        return bigEndian ? BinaryPrimitives.ReadInt64BigEndian(buffer) : BinaryPrimitives.ReadInt64LittleEndian(buffer);
    }

    private static float ReadSingle(Stream input, bool bigEndian)
    {
        Span<byte> buffer = stackalloc byte[4];
        ReadExact(input, buffer);
        return bigEndian ? BinaryPrimitives.ReadSingleBigEndian(buffer) : BinaryPrimitives.ReadSingleLittleEndian(buffer);
    }

    private static double ReadDouble(Stream input, bool bigEndian)
    {
        Span<byte> buffer = stackalloc byte[8];
        ReadExact(input, buffer);
        return bigEndian ? BinaryPrimitives.ReadDoubleBigEndian(buffer) : BinaryPrimitives.ReadDoubleLittleEndian(buffer);
    }

    private static void WriteInt16(Stream output, short value)
    {
        Span<byte> buffer = stackalloc byte[2];
        BinaryPrimitives.WriteInt16BigEndian(buffer, value);
        output.Write(buffer);
    }

    private static void WriteUInt16(Stream output, ushort value)
    {
        Span<byte> buffer = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(buffer, value);
        output.Write(buffer);
    }

    private static void WriteInt32(Stream output, int value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, value);
        output.Write(buffer);
    }

    private static void WriteInt64(Stream output, long value)
    {
        Span<byte> buffer = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(buffer, value);
        output.Write(buffer);
    }

    private static void WriteSingle(Stream output, float value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteSingleBigEndian(buffer, value);
        output.Write(buffer);
    }

    private static void WriteDouble(Stream output, double value)
    {
        Span<byte> buffer = stackalloc byte[8];
        BinaryPrimitives.WriteDoubleBigEndian(buffer, value);
        output.Write(buffer);
    }

    private static string ReadString(Stream input, bool bigEndian)
    {
        var length = ReadUInt16(input, bigEndian);
        if (length == 0) return string.Empty;
        var bytes = new byte[length];
        ReadExact(input, bytes);
        return Encoding.UTF8.GetString(bytes);
    }

    private static void WriteString(Stream output, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
        if (bytes.Length > ushort.MaxValue)
            bytes = bytes[..ushort.MaxValue];
        WriteUInt16(output, (ushort)bytes.Length);
        output.Write(bytes);
    }

    private static byte[] ReadBytes(Stream input, bool bigEndian)
    {
        var length = ReadInt32(input, bigEndian);
        if (length < 0 || length > 100_000_000) throw new InvalidDataException("Invalid NBT byte array length.");
        var bytes = new byte[length];
        ReadExact(input, bytes);
        return bytes;
    }

    private static int[] ReadInts(Stream input, bool bigEndian)
    {
        var length = ReadInt32(input, bigEndian);
        if (length < 0 || length > 10_000_000) throw new InvalidDataException("Invalid NBT int array length.");
        var values = new int[length];
        for (var i = 0; i < length; i++) values[i] = ReadInt32(input, bigEndian);
        return values;
    }

    private static long[] ReadLongs(Stream input, bool bigEndian)
    {
        var length = ReadInt32(input, bigEndian);
        if (length < 0 || length > 10_000_000) throw new InvalidDataException("Invalid NBT long array length.");
        var values = new long[length];
        for (var i = 0; i < length; i++) values[i] = ReadInt64(input, bigEndian);
        return values;
    }

    /// <summary>Big-endian helpers for callers that need to inspect raw payloads.</summary>
    public static int ReadBigEndianInt(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadInt32BigEndian(data);
}
