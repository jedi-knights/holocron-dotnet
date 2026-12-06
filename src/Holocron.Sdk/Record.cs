namespace Holocron.Sdk;

/// <summary>A record header: a user-visible key/value pair attached to a <see cref="Record"/>.</summary>
/// <remarks>
/// Keys starting with <c>holocron.</c> are reserved for broker-internal metadata per
/// wire-v1 §Reserved header keys. <see cref="Client"/> rejects outbound records that
/// carry a reserved key, but inbound records keep them untouched.
/// </remarks>
public sealed record Header(string Key, byte[] Value)
{
    public bool Equals(Header? other)
    {
        if (other is null) return false;
        return Key == other.Key && Value.AsSpan().SequenceEqual(other.Value);
    }

    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(Key);
        hc.AddBytes(Value);
        return hc.ToHashCode();
    }
}

/// <summary>
/// A single log record: offset, timestamp, key/value, optional headers.
/// </summary>
/// <remarks>
/// For outbound records, <c>Offset</c> and <c>Timestamp</c> are ignored by the
/// broker — it stamps the final values. For inbound records they carry the
/// broker-assigned offset and the producer-supplied or broker-stamped timestamp.
/// </remarks>
public sealed record Record(
    long Offset = 0,
    long Timestamp = 0,
    byte[]? Key = null,
    byte[]? Value = null,
    IReadOnlyList<Header>? Headers = null)
{
    public byte[] Key { get; } = Key ?? [];
    public byte[] Value { get; } = Value ?? [];
    public IReadOnlyList<Header> Headers { get; } = Headers ?? [];

    public bool Equals(Record? other)
    {
        if (other is null) return false;
        return Offset == other.Offset
            && Timestamp == other.Timestamp
            && Key.AsSpan().SequenceEqual(other.Key)
            && Value.AsSpan().SequenceEqual(other.Value)
            && Headers.SequenceEqual(other.Headers);
    }

    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(Offset);
        hc.Add(Timestamp);
        hc.AddBytes(Key);
        hc.AddBytes(Value);
        foreach (var h in Headers) hc.Add(h);
        return hc.ToHashCode();
    }
}
