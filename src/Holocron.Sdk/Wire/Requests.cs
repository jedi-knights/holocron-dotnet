namespace Holocron.Sdk.Wire;

using System.IO;
using Holocron.Sdk.Errors;

/// <summary>Encoders and decoders for every request/response body.</summary>
/// <remarks>
/// Each pair is a no-op symmetric round-trip against the Go reference encoders
/// in <c>jedi-knights/holocron/proto</c> at WireVersion 11. The conformance
/// test suite drives every pair against the vendored <c>wire-v1-fixtures.json</c>.
/// </remarks>
public static class Requests
{
    // ----- Handshake -----

    public static byte[] EncodeHandshakeRequest(byte version, CredentialKind kind, ReadOnlySpan<byte> credential)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(version);
        ms.WriteByte((byte)kind);
        Primitives.WriteBytes(ms, credential);
        return ms.ToArray();
    }

    public static (byte Version, CredentialKind Kind, byte[] Credential) DecodeHandshakeRequest(ReadOnlySpan<byte> body)
    {
        if (body.Length < 2) throw new WireFormatException("short HandshakeRequest");
        var version = body[0];
        var kind = (CredentialKind)body[1];
        var credential = Primitives.DecodeBytes(body[2..], out _);
        return (version, kind, credential);
    }

    public static byte DecodeHandshakeResponse(ReadOnlySpan<byte> body)
    {
        if (body.Length < 1) throw new WireFormatException("empty handshake response");
        return body[0];
    }

    // ----- Metadata -----

    public static byte[] EncodeMetadataRequest(string topic)
    {
        using var ms = new MemoryStream();
        Primitives.WriteString(ms, topic);
        return ms.ToArray();
    }

    public static string DecodeMetadataRequest(ReadOnlySpan<byte> body) => Primitives.DecodeString(body, out _);

    public static byte[] EncodeMetadataResponse(int partitionCount)
    {
        if (partitionCount < 0) throw new ArgumentOutOfRangeException(nameof(partitionCount));
        using var ms = new MemoryStream();
        Primitives.WriteInt32(ms, partitionCount);
        return ms.ToArray();
    }

    public static int DecodeMetadataResponse(ReadOnlySpan<byte> body)
    {
        if (body.Length < 4) throw new WireFormatException("short MetadataResponse");
        return Primitives.ReadInt32(body);
    }

    // ----- Produce -----

    public static byte[] EncodeProduceRequest(string topic, int partition, Record record)
    {
        using var ms = new MemoryStream();
        Primitives.WriteString(ms, topic);
        Primitives.WriteInt32(ms, partition);
        RecordCodec.EncodeTo(ms, record);
        return ms.ToArray();
    }

    public static (string Topic, int Partition, Record Record) DecodeProduceRequest(ReadOnlySpan<byte> body)
    {
        var topic = Primitives.DecodeString(body, out var pos);
        if (body.Length - pos < 4) throw new WireFormatException("short ProduceRequest: missing partition");
        var partition = Primitives.ReadInt32(body.Slice(pos, 4));
        pos += 4;
        var record = RecordCodec.Decode(body[pos..], out _);
        return (topic, partition, record);
    }

    public static byte[] EncodeProduceResponse(long offset)
    {
        using var ms = new MemoryStream();
        Primitives.WriteInt64(ms, offset);
        return ms.ToArray();
    }

    public static long DecodeProduceResponse(ReadOnlySpan<byte> body)
    {
        if (body.Length < 8) throw new WireFormatException("short ProduceResponse");
        return Primitives.ReadInt64(body);
    }

    // ----- Fetch -----

    public static byte[] EncodeFetchRequest(
        string topic, int partition, long fromOffset, int maxRecords, int maxWaitMs, byte acceptCodec)
    {
        if (maxRecords < 0) throw new ArgumentOutOfRangeException(nameof(maxRecords));
        if (maxWaitMs < 0) throw new ArgumentOutOfRangeException(nameof(maxWaitMs));
        using var ms = new MemoryStream();
        Primitives.WriteString(ms, topic);
        Primitives.WriteInt32(ms, partition);
        Primitives.WriteInt64(ms, fromOffset);
        Primitives.WriteInt32(ms, maxRecords);
        Primitives.WriteInt32(ms, maxWaitMs);
        ms.WriteByte(acceptCodec);
        return ms.ToArray();
    }

    public static (string Topic, int Partition, long FromOffset, int MaxRecords, int MaxWaitMs, byte AcceptCodec)
        DecodeFetchRequest(ReadOnlySpan<byte> body)
    {
        var topic = Primitives.DecodeString(body, out var pos);
        if (body.Length - pos < 4 + 8 + 4 + 4 + 1)
            throw new WireFormatException("short FetchRequest");
        var partition = Primitives.ReadInt32(body.Slice(pos, 4)); pos += 4;
        var fromOffset = Primitives.ReadInt64(body.Slice(pos, 8)); pos += 8;
        var maxRecords = Primitives.ReadInt32(body.Slice(pos, 4)); pos += 4;
        var maxWaitMs = Primitives.ReadInt32(body.Slice(pos, 4)); pos += 4;
        var acceptCodec = body[pos];
        return (topic, partition, fromOffset, maxRecords, maxWaitMs, acceptCodec);
    }

    /// <summary>
    /// Encode a FetchResponse. Only <see cref="Codec.None"/> is supported for v0.1 —
    /// <see cref="Codec.Lz4"/> throws <see cref="NotImplementedException"/>.
    /// </summary>
    public static byte[] EncodeFetchResponse(IReadOnlyList<Record> records, Codec codec = Codec.None)
    {
        if (codec != Codec.None)
            throw new NotImplementedException("LZ4 FetchResponse codec is not supported in v0.1");
        using var ms = new MemoryStream();
        ms.WriteByte((byte)codec);
        Primitives.WriteInt32(ms, records.Count);
        foreach (var r in records)
        {
            var framed = RecordCodec.EncodeFramed(r);
            ms.Write(framed, 0, framed.Length);
        }
        return ms.ToArray();
    }

    public static IReadOnlyList<Record> DecodeFetchResponse(ReadOnlySpan<byte> body)
    {
        if (body.Length < 1) throw new WireFormatException("empty FetchResponse");
        var codec = (Codec)body[0];
        if (codec == Codec.Lz4)
            throw new NotImplementedException("LZ4 FetchResponse codec is not supported in v0.1");
        if (body.Length < 5) throw new WireFormatException("short FetchResponse: missing count");
        var count = Primitives.ReadInt32(body.Slice(1, 4));
        if (count < 0 || count > WireConstants.MaxFrameBytes)
            throw new WireFormatException($"absurd fetch record count: {count}");
        var pos = 5;
        var records = new List<Record>(count);
        for (var i = 0; i < count; i++)
        {
            var record = RecordCodec.DecodeFramed(body[pos..], out var c);
            records.Add(record);
            pos += c;
        }
        return records;
    }

    // ----- CreateTopic -----

    public static byte[] EncodeCreateTopicRequest(
        string name, int partitionCount, long retentionMs, long segmentBytes, bool compacted)
    {
        if (partitionCount < 0) throw new ArgumentOutOfRangeException(nameof(partitionCount));
        using var ms = new MemoryStream();
        Primitives.WriteString(ms, name);
        Primitives.WriteInt32(ms, partitionCount);
        Primitives.WriteInt64(ms, retentionMs);
        Primitives.WriteInt64(ms, segmentBytes);
        ms.WriteByte(compacted ? (byte)1 : (byte)0);
        return ms.ToArray();
    }

    public static (string Name, int PartitionCount, long RetentionMs, long SegmentBytes, bool Compacted)
        DecodeCreateTopicRequest(ReadOnlySpan<byte> body)
    {
        var name = Primitives.DecodeString(body, out var pos);
        if (body.Length - pos < 4 + 8 + 8 + 1)
            throw new WireFormatException("short CreateTopicRequest");
        var partitionCount = Primitives.ReadInt32(body.Slice(pos, 4)); pos += 4;
        var retentionMs = Primitives.ReadInt64(body.Slice(pos, 8)); pos += 8;
        var segmentBytes = Primitives.ReadInt64(body.Slice(pos, 8)); pos += 8;
        var compacted = body[pos] != 0;
        return (name, partitionCount, retentionMs, segmentBytes, compacted);
    }

    // ----- HighWater -----

    public static byte[] EncodeHighWaterRequest(string topic, int partition)
    {
        using var ms = new MemoryStream();
        Primitives.WriteString(ms, topic);
        Primitives.WriteInt32(ms, partition);
        return ms.ToArray();
    }

    public static (string Topic, int Partition) DecodeHighWaterRequest(ReadOnlySpan<byte> body)
    {
        var topic = Primitives.DecodeString(body, out var pos);
        if (body.Length - pos < 4)
            throw new WireFormatException("short HighWaterRequest: missing partition");
        var partition = Primitives.ReadInt32(body.Slice(pos, 4));
        return (topic, partition);
    }

    public static byte[] EncodeHighWaterResponse(long highWater)
    {
        using var ms = new MemoryStream();
        Primitives.WriteInt64(ms, highWater);
        return ms.ToArray();
    }

    public static long DecodeHighWaterResponse(ReadOnlySpan<byte> body)
    {
        if (body.Length < 8) throw new WireFormatException("short HighWaterResponse");
        return Primitives.ReadInt64(body);
    }

    // ----- Consumer groups -----

    public static byte[] EncodeJoinGroupRequest(string group, string memberId, IReadOnlyList<string> topics)
    {
        using var ms = new MemoryStream();
        Primitives.WriteString(ms, group);
        Primitives.WriteString(ms, memberId);
        Primitives.WriteInt32(ms, topics.Count);
        foreach (var t in topics) Primitives.WriteString(ms, t);
        return ms.ToArray();
    }

    public static (string Group, string MemberId, IReadOnlyList<string> Topics) DecodeJoinGroupRequest(ReadOnlySpan<byte> body)
    {
        var group = Primitives.DecodeString(body, out var pos);
        var memberId = Primitives.DecodeString(body[pos..], out var c); pos += c;
        if (body.Length - pos < 4) throw new WireFormatException("short JoinGroupRequest: missing topic count");
        var count = Primitives.ReadInt32(body.Slice(pos, 4)); pos += 4;
        if (count < 0) throw new WireFormatException($"negative JoinGroupRequest topic count: {count}");
        var topics = new List<string>(count);
        for (var i = 0; i < count; i++)
        {
            var t = Primitives.DecodeString(body[pos..], out c); pos += c;
            topics.Add(t);
        }
        return (group, memberId, topics);
    }

    public static byte[] EncodeJoinGroupResponse(
        string memberId, int generation, IReadOnlyList<(string Topic, int Partition, long CommittedOffset)> assignments)
    {
        using var ms = new MemoryStream();
        Primitives.WriteString(ms, memberId);
        Primitives.WriteInt32(ms, generation);
        Primitives.WriteInt32(ms, assignments.Count);
        foreach (var a in assignments)
        {
            Primitives.WriteString(ms, a.Topic);
            Primitives.WriteInt32(ms, a.Partition);
            Primitives.WriteInt64(ms, a.CommittedOffset);
        }
        return ms.ToArray();
    }

    public static (string MemberId, int Generation, IReadOnlyList<(string Topic, int Partition, long CommittedOffset)> Assignments)
        DecodeJoinGroupResponse(ReadOnlySpan<byte> body)
    {
        var memberId = Primitives.DecodeString(body, out var pos);
        if (body.Length - pos < 8) throw new WireFormatException("short JoinGroupResponse");
        var generation = Primitives.ReadInt32(body.Slice(pos, 4)); pos += 4;
        var count = Primitives.ReadInt32(body.Slice(pos, 4)); pos += 4;
        if (count < 0) throw new WireFormatException($"negative JoinGroupResponse assignment count: {count}");
        var assignments = new List<(string, int, long)>(count);
        for (var i = 0; i < count; i++)
        {
            var topic = Primitives.DecodeString(body[pos..], out var c); pos += c;
            if (body.Length - pos < 12) throw new WireFormatException("short JoinGroupResponse assignment");
            var partition = Primitives.ReadInt32(body.Slice(pos, 4)); pos += 4;
            var committed = Primitives.ReadInt64(body.Slice(pos, 8)); pos += 8;
            assignments.Add((topic, partition, committed));
        }
        return (memberId, generation, assignments);
    }

    public static byte[] EncodeHeartbeatRequest(string group, string memberId, int generation, int maxWaitMs)
    {
        using var ms = new MemoryStream();
        Primitives.WriteString(ms, group);
        Primitives.WriteString(ms, memberId);
        Primitives.WriteInt32(ms, generation);
        Primitives.WriteInt32(ms, maxWaitMs);
        return ms.ToArray();
    }

    public static (string Group, string MemberId, int Generation, int MaxWaitMs) DecodeHeartbeatRequest(ReadOnlySpan<byte> body)
    {
        var group = Primitives.DecodeString(body, out var pos);
        var memberId = Primitives.DecodeString(body[pos..], out var c); pos += c;
        if (body.Length - pos < 8) throw new WireFormatException("short HeartbeatRequest");
        var generation = Primitives.ReadInt32(body.Slice(pos, 4)); pos += 4;
        var maxWaitMs = Primitives.ReadInt32(body.Slice(pos, 4));
        return (group, memberId, generation, maxWaitMs);
    }

    public static byte[] EncodeHeartbeatResponse(bool rebalanceNeeded)
    {
        return [rebalanceNeeded ? (byte)1 : (byte)0];
    }

    public static bool DecodeHeartbeatResponse(ReadOnlySpan<byte> body)
    {
        if (body.Length < 1) throw new WireFormatException("short HeartbeatResponse");
        return body[0] != 0;
    }

    public static byte[] EncodeLeaveGroupRequest(string group, string memberId)
    {
        using var ms = new MemoryStream();
        Primitives.WriteString(ms, group);
        Primitives.WriteString(ms, memberId);
        return ms.ToArray();
    }

    public static (string Group, string MemberId) DecodeLeaveGroupRequest(ReadOnlySpan<byte> body)
    {
        var group = Primitives.DecodeString(body, out var pos);
        var memberId = Primitives.DecodeString(body[pos..], out _);
        return (group, memberId);
    }

    public static byte[] EncodeCommitRequest(string group, string topic, int partition, long offset)
    {
        using var ms = new MemoryStream();
        Primitives.WriteString(ms, group);
        Primitives.WriteString(ms, topic);
        Primitives.WriteInt32(ms, partition);
        Primitives.WriteInt64(ms, offset);
        return ms.ToArray();
    }

    public static (string Group, string Topic, int Partition, long Offset) DecodeCommitRequest(ReadOnlySpan<byte> body)
    {
        var group = Primitives.DecodeString(body, out var pos);
        var topic = Primitives.DecodeString(body[pos..], out var c); pos += c;
        if (body.Length - pos < 12) throw new WireFormatException("short CommitRequest");
        var partition = Primitives.ReadInt32(body.Slice(pos, 4)); pos += 4;
        var offset = Primitives.ReadInt64(body.Slice(pos, 8));
        return (group, topic, partition, offset);
    }
}
