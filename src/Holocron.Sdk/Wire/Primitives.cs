namespace Holocron.Sdk.Wire;

using System.Buffers.Binary;
using System.IO;
using System.Text;
using Holocron.Sdk.Errors;

/// <summary>Low-level primitive encoders/decoders used by every request and response.</summary>
/// <remarks>
/// Big-endian framing everywhere — matches <c>encoding/binary.BigEndian</c> on the Go side.
/// Reads validate buffer length and throw <see cref="WireFormatException"/> on truncation;
/// writes append to a growable <see cref="MemoryStream"/>.
/// </remarks>
internal static class Primitives
{
    public static void WriteUInt32(Stream s, uint v)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(buf, v);
        s.Write(buf);
    }

    public static void WriteInt32(Stream s, int v)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buf, v);
        s.Write(buf);
    }

    public static void WriteInt64(Stream s, long v)
    {
        Span<byte> buf = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(buf, v);
        s.Write(buf);
    }

    public static void WriteString(Stream s, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteInt32(s, bytes.Length);
        s.Write(bytes, 0, bytes.Length);
    }

    public static void WriteBytes(Stream s, ReadOnlySpan<byte> data)
    {
        WriteInt32(s, data.Length);
        s.Write(data);
    }

    public static string DecodeString(ReadOnlySpan<byte> buf, out int consumed)
    {
        if (buf.Length < 4)
            throw new WireFormatException("short buffer for string length");
        var n = BinaryPrimitives.ReadInt32BigEndian(buf[..4]);
        if (n < 0 || buf.Length - 4 < n)
            throw new WireFormatException($"string body short: need {n} bytes, have {buf.Length - 4}");
        var value = Encoding.UTF8.GetString(buf.Slice(4, n));
        consumed = 4 + n;
        return value;
    }

    public static byte[] DecodeBytes(ReadOnlySpan<byte> buf, out int consumed)
    {
        if (buf.Length < 4)
            throw new WireFormatException("short buffer for bytes length");
        var n = BinaryPrimitives.ReadInt32BigEndian(buf[..4]);
        if (n < 0 || buf.Length - 4 < n)
            throw new WireFormatException($"bytes body short: need {n} bytes, have {buf.Length - 4}");
        var value = buf.Slice(4, n).ToArray();
        consumed = 4 + n;
        return value;
    }

    public static int ReadInt32(ReadOnlySpan<byte> buf)
    {
        if (buf.Length < 4) throw new WireFormatException("short buffer for i32");
        return BinaryPrimitives.ReadInt32BigEndian(buf);
    }

    public static long ReadInt64(ReadOnlySpan<byte> buf)
    {
        if (buf.Length < 8) throw new WireFormatException("short buffer for i64");
        return BinaryPrimitives.ReadInt64BigEndian(buf);
    }

    public static uint ReadUInt32(ReadOnlySpan<byte> buf)
    {
        if (buf.Length < 4) throw new WireFormatException("short buffer for u32");
        return BinaryPrimitives.ReadUInt32BigEndian(buf);
    }
}
