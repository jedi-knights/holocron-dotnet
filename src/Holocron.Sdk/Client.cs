namespace Holocron.Sdk;

using System.Net.Security;
using Holocron.Sdk.Wire;

/// <summary>
/// Entry point for interacting with a Holocron broker. Wraps <see cref="TcpTransport"/>
/// with the public shape documented in the README.
/// </summary>
/// <remarks>
/// Minimum broker version: v0.27.0 (first wire v11 release). Broker v0.38.0 is the
/// release pinned for byte-for-byte conformance testing.
/// </remarks>
public sealed class Client : IDisposable
{
    private const string ReservedHeaderPrefix = "holocron.";
    private readonly TcpTransport _transport;

    internal Client(TcpTransport transport)
    {
        _transport = transport;
    }

    /// <summary>
    /// Open a connection to the broker at <paramref name="address"/> and complete the handshake.
    /// </summary>
    /// <param name="address">Broker address in <c>host:port</c> form.</param>
    /// <param name="apiKey">Optional API key. Cannot be combined with <paramref name="jwt"/>.</param>
    /// <param name="jwt">Optional JWT credential bytes. Cannot be combined with <paramref name="apiKey"/>.</param>
    /// <param name="sslOptions">When non-null, wrap the connection in TLS before handshaking.</param>
    /// <param name="timeout">Dial timeout. Defaults to five seconds.</param>
    public static Client Connect(
        string address,
        string? apiKey = null,
        byte[]? jwt = null,
        SslClientAuthenticationOptions? sslOptions = null,
        TimeSpan? timeout = null)
    {
        if (apiKey is not null && jwt is not null)
            throw new ArgumentException("Pass either apiKey or jwt, not both");

        var kind = CredentialKind.None;
        byte[] credential = [];
        if (apiKey is not null)
        {
            kind = CredentialKind.ApiKey;
            credential = System.Text.Encoding.UTF8.GetBytes(apiKey);
        }
        else if (jwt is not null)
        {
            kind = CredentialKind.Jwt;
            credential = jwt;
        }

        var transport = TcpTransport.Connect(address, kind, credential, sslOptions, timeout);
        return new Client(transport);
    }

    /// <summary>Append one record to a partition. Returns the broker-assigned offset.</summary>
    public long Publish(PartitionRef partition, Record record)
    {
        RejectReservedHeaders(record);
        return _transport.Publish(partition.Topic, partition.Index, record);
    }

    /// <summary>Bounded synchronous read — never blocks beyond the broker's default poll.</summary>
    public IReadOnlyList<Record> Fetch(PartitionRef partition, long fromOffset, int maxRecords)
        => _transport.Fetch(partition.Topic, partition.Index, fromOffset, maxRecords);

    /// <summary>
    /// Long-lived tail from <paramref name="fromOffset"/>. Each round-trip sends
    /// <c>maxWaitMs &gt; 0</c> so the broker long-polls on an empty partition; the
    /// cursor advances via <c>records[^1].Offset + 1</c>, immune to compaction gaps.
    /// </summary>
    public IEnumerable<Record> Subscribe(PartitionRef partition, long fromOffset = 0)
    {
        const int maxWaitMs = 1000;
        const int batchSize = 256;
        var cursor = fromOffset;
        while (true)
        {
            var records = _transport.Fetch(
                partition.Topic, partition.Index, cursor, batchSize, maxWaitMs);
            if (records.Count == 0) continue;
            foreach (var r in records) yield return r;
            cursor = records[^1].Offset + 1;
        }
    }

    /// <summary>Return the next-to-append offset of <paramref name="partition"/>.</summary>
    public long HighWater(PartitionRef partition)
        => _transport.HighWater(partition.Topic, partition.Index);

    /// <summary>Register a new topic. Throws <see cref="Errors.TopicExistsException"/> on duplicate.</summary>
    public void CreateTopic(TopicSpec spec)
        => _transport.CreateTopic(spec.Name, spec.PartitionCount, spec.RetentionMs, spec.SegmentBytes, spec.Compacted);

    /// <summary>Join a consumer group; returns the broker-assigned member id and assignments.</summary>
    public JoinResult JoinGroup(string group, IReadOnlyList<string> topics, string memberId = "")
    {
        var (mid, gen, assignments) = _transport.JoinGroup(group, memberId, topics);
        var mapped = assignments
            .Select(a => new Assignment(a.Topic, a.Partition, a.CommittedOffset))
            .ToArray();
        return new JoinResult(mid, gen, mapped);
    }

    /// <summary>Send a heartbeat; returns whether a rebalance is pending.</summary>
    public bool Heartbeat(string group, string memberId, int generation, int maxWaitMs = 0)
        => _transport.Heartbeat(group, memberId, generation, maxWaitMs);

    /// <summary>Deregister a group member.</summary>
    public void LeaveGroup(string group, string memberId)
        => _transport.LeaveGroup(group, memberId);

    /// <summary>Commit <paramref name="offset"/> as the group's consumed position for the partition.</summary>
    public void Commit(string group, PartitionRef partition, long offset)
        => _transport.Commit(group, partition.Topic, partition.Index, offset);

    public void Dispose() => _transport.Dispose();

    private static void RejectReservedHeaders(Record record)
    {
        foreach (var h in record.Headers)
        {
            if (h.Key.StartsWith(ReservedHeaderPrefix, StringComparison.Ordinal))
                throw new ArgumentException(
                    $"header key \"{h.Key}\" starts with reserved prefix \"{ReservedHeaderPrefix}\"",
                    nameof(record));
        }
    }
}
