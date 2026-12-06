namespace Holocron.Sdk.Wire;

using System.IO;
using Holocron.Sdk.Errors;

/// <summary>Encode/decode <see cref="Record"/> values at the wire level.</summary>
internal static class RecordCodec
{
    public static byte[] Encode(Record record)
    {
        using var ms = new MemoryStream();
        EncodeTo(ms, record);
        return ms.ToArray();
    }

    public static void EncodeTo(Stream s, Record record)
    {
        Primitives.WriteInt64(s, record.Offset);
        Primitives.WriteInt64(s, record.Timestamp);
        Primitives.WriteBytes(s, record.Key);
        Primitives.WriteBytes(s, record.Value);
        Primitives.WriteInt32(s, record.Headers.Count);
        foreach (var h in record.Headers)
        {
            Primitives.WriteString(s, h.Key);
            Primitives.WriteBytes(s, h.Value);
        }
    }

    public static Record Decode(ReadOnlySpan<byte> buf, out int consumed)
    {
        if (buf.Length < 16)
            throw new WireFormatException("short buffer for record header");
        var pos = 0;
        var offset = Primitives.ReadInt64(buf.Slice(pos, 8)); pos += 8;
        var timestamp = Primitives.ReadInt64(buf.Slice(pos, 8)); pos += 8;
        var key = Primitives.DecodeBytes(buf[pos..], out var c); pos += c;
        var value = Primitives.DecodeBytes(buf[pos..], out c); pos += c;
        if (buf.Length - pos < 4)
            throw new WireFormatException("short buffer for header count");
        var headerCount = Primitives.ReadInt32(buf.Slice(pos, 4)); pos += 4;
        if (headerCount < 0)
            throw new WireFormatException($"negative header count: {headerCount}");
        var headers = new List<Header>(headerCount);
        for (var i = 0; i < headerCount; i++)
        {
            var hk = Primitives.DecodeString(buf[pos..], out c); pos += c;
            var hv = Primitives.DecodeBytes(buf[pos..], out c); pos += c;
            headers.Add(new Header(hk, hv));
        }
        consumed = pos;
        return new Record(offset, timestamp, key, value, headers);
    }

    /// <summary>Encode a record in the disk-format envelope: <c>[u32 len][body][u32 crc32c]</c>.</summary>
    public static byte[] EncodeFramed(Record record)
    {
        var body = Encode(record);
        using var ms = new MemoryStream(body.Length + 8);
        Primitives.WriteInt32(ms, body.Length);
        ms.Write(body, 0, body.Length);
        Primitives.WriteUInt32(ms, Crc32C.Compute(body));
        return ms.ToArray();
    }

    /// <summary>Decode one framed record. Validates the CRC32C trailer.</summary>
    public static Record DecodeFramed(ReadOnlySpan<byte> buf, out int consumed)
    {
        if (buf.Length < 4)
            throw new WireFormatException("short framed record: missing body length");
        var bodyLen = Primitives.ReadInt32(buf[..4]);
        if (bodyLen < 0)
            throw new WireFormatException($"negative framed-record body length: {bodyLen}");
        var total = 4 + bodyLen + 4;
        if (buf.Length < total)
            throw new WireFormatException($"short framed record: need {total} bytes, have {buf.Length}");
        var body = buf.Slice(4, bodyLen);
        var gotCrc = Primitives.ReadUInt32(buf.Slice(4 + bodyLen, 4));
        var wantCrc = Crc32C.Compute(body);
        if (gotCrc != wantCrc)
            throw new WireFormatException(
                $"framed-record CRC mismatch: got {gotCrc:x8} want {wantCrc:x8}");
        var record = Decode(body, out _);
        consumed = total;
        return record;
    }
}
