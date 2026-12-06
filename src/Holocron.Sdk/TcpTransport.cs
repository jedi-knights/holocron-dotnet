namespace Holocron.Sdk;

using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using Holocron.Sdk.Errors;
using Holocron.Sdk.Wire;

/// <summary>
/// Synchronous wire-protocol transport over TCP (optionally wrapped in TLS).
/// </summary>
/// <remarks>
/// <para>
/// Holds one TCP connection to a single broker. Every RPC is serialized under
/// an internal lock, which is also how the per-connection monotonic reqID
/// counter is kept consistent — the handshake uses <c>reqID = 0</c> by
/// convention, every other call increments-then-sends so the first real reqID
/// is 1. Response reqIDs are verified against the request's; a mismatch
/// raises <see cref="WireFormatException"/> (wire-corruption check today,
/// demultiplexing key when pipelining lands).
/// </para>
/// <para>
/// Not thread-safe across RPCs — the lock serializes them. If you need
/// concurrent produce/fetch, construct one <see cref="TcpTransport"/> per thread
/// or wait for the async surface.
/// </para>
/// </remarks>
public sealed class TcpTransport : IDisposable
{
    private readonly Stream _stream;
    private readonly Action _closeCallback;
    private readonly object _lock = new();
    private bool _closed;
    private uint _nextReqId;

    private TcpTransport(Stream stream, Action closeCallback)
    {
        _stream = stream;
        _closeCallback = closeCallback;
    }

    /// <summary>
    /// Open a TCP (or TLS-wrapped TCP) connection to <paramref name="address"/>
    /// and complete the wire v11 handshake.
    /// </summary>
    /// <param name="address">Broker address in <c>host:port</c> form.</param>
    /// <param name="credentialKind">Credential tag sent in the handshake.</param>
    /// <param name="credential">Credential bytes — ignored when <paramref name="credentialKind"/> is <see cref="CredentialKind.None"/>.</param>
    /// <param name="sslOptions">When non-null, wrap the raw socket in <see cref="SslStream"/> before handshaking.</param>
    /// <param name="timeout">Dial timeout. Defaults to five seconds.</param>
    public static TcpTransport Connect(
        string address,
        CredentialKind credentialKind = CredentialKind.None,
        ReadOnlySpan<byte> credential = default,
        SslClientAuthenticationOptions? sslOptions = null,
        TimeSpan? timeout = null)
    {
        var (host, port) = SplitAddress(address);
        var socket = new TcpClient { ReceiveTimeout = (int)(timeout ?? TimeSpan.FromSeconds(5)).TotalMilliseconds };
        socket.Connect(host, port);
        Stream stream = socket.GetStream();
        if (sslOptions is not null)
        {
            var ssl = new SslStream(stream, leaveInnerStreamOpen: false);
            sslOptions.TargetHost ??= host;
            ssl.AuthenticateAsClient(sslOptions);
            stream = ssl;
        }
        void close()
        {
            try { stream.Dispose(); } finally { socket.Dispose(); }
        }
        return FromStream(stream, credentialKind, credential, close);
    }

    /// <summary>Wrap an already-open stream and perform the handshake. Primarily for tests.</summary>
    public static TcpTransport FromStream(
        Stream stream,
        CredentialKind credentialKind = CredentialKind.None,
        ReadOnlySpan<byte> credential = default,
        Action? closeCallback = null)
    {
        var transport = new TcpTransport(stream, closeCallback ?? stream.Dispose);
        transport.Handshake(credentialKind, credential);
        return transport;
    }

    public long Publish(string topic, int partition, Record record)
    {
        var body = Call(OpCode.Produce, Requests.EncodeProduceRequest(topic, partition, record));
        return Requests.DecodeProduceResponse(body);
    }

    public int PartitionsFor(string topic)
    {
        var body = Call(OpCode.Metadata, Requests.EncodeMetadataRequest(topic));
        return Requests.DecodeMetadataResponse(body);
    }

    public IReadOnlyList<Record> Fetch(
        string topic, int partition, long fromOffset, int maxRecords,
        int maxWaitMs = 0, Codec acceptCodec = Codec.None)
    {
        var body = Call(OpCode.Fetch, Requests.EncodeFetchRequest(
            topic, partition, fromOffset, maxRecords, maxWaitMs, (byte)acceptCodec));
        return Requests.DecodeFetchResponse(body);
    }

    public long HighWater(string topic, int partition)
    {
        var body = Call(OpCode.HighWater, Requests.EncodeHighWaterRequest(topic, partition));
        return Requests.DecodeHighWaterResponse(body);
    }

    public void CreateTopic(string name, int partitionCount, long retentionMs, long segmentBytes, bool compacted)
    {
        _ = Call(OpCode.CreateTopic,
            Requests.EncodeCreateTopicRequest(name, partitionCount, retentionMs, segmentBytes, compacted));
    }

    public (string MemberId, int Generation, IReadOnlyList<(string Topic, int Partition, long CommittedOffset)> Assignments)
        JoinGroup(string group, string memberId, IReadOnlyList<string> topics)
    {
        var body = Call(OpCode.JoinGroup, Requests.EncodeJoinGroupRequest(group, memberId, topics));
        return Requests.DecodeJoinGroupResponse(body);
    }

    public bool Heartbeat(string group, string memberId, int generation, int maxWaitMs)
    {
        var body = Call(OpCode.Heartbeat, Requests.EncodeHeartbeatRequest(group, memberId, generation, maxWaitMs));
        return Requests.DecodeHeartbeatResponse(body);
    }

    public void LeaveGroup(string group, string memberId)
    {
        _ = Call(OpCode.LeaveGroup, Requests.EncodeLeaveGroupRequest(group, memberId));
    }

    public void Commit(string group, string topic, int partition, long offset)
    {
        _ = Call(OpCode.Commit, Requests.EncodeCommitRequest(group, topic, partition, offset));
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_closed) return;
            _closed = true;
        }
        _closeCallback();
    }

    private void Handshake(CredentialKind kind, ReadOnlySpan<byte> credential)
    {
        var payload = Requests.EncodeHandshakeRequest(WireConstants.WireVersion, kind, credential);
        var body = Call(OpCode.Handshake, payload, skipClosedCheck: true);
        var version = Requests.DecodeHandshakeResponse(body);
        if (version != WireConstants.WireVersion)
            throw new VersionMismatchException(
                $"broker speaks wire version {version}, SDK speaks {WireConstants.WireVersion}");
    }

    private byte[] Call(OpCode op, byte[] payload, bool skipClosedCheck = false)
    {
        lock (_lock)
        {
            if (_closed && !skipClosedCheck)
                throw new HolocronException("transport is closed");
            uint reqId;
            if (op == OpCode.Handshake)
            {
                reqId = WireConstants.HandshakeReqId;
            }
            else
            {
                _nextReqId++;
                reqId = _nextReqId;
            }
            Frame.Write(_stream, op, reqId, payload);
            _stream.Flush();
            var (respReqId, body) = Frame.ReadResponse(_stream, op);
            if (respReqId != reqId)
                throw new WireFormatException(
                    $"response reqID {respReqId} does not match request reqID {reqId}");
            return body;
        }
    }

    private static (string Host, int Port) SplitAddress(string address)
    {
        var idx = address.LastIndexOf(':');
        if (idx <= 0 || idx == address.Length - 1)
            throw new ArgumentException($"expected host:port, got {address}");
        var host = address[..idx];
        if (!int.TryParse(address[(idx + 1)..], out var port))
            throw new ArgumentException($"expected host:port, got {address}");
        return (host, port);
    }
}
