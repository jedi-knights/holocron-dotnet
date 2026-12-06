namespace Holocron.Sdk.Tests;

using System.IO;
using Holocron.Sdk.Errors;
using Holocron.Sdk.Wire;

public class TransportTests
{
    private static byte[] OkResponse(OpCode op, byte[] body, uint reqId = 1)
    {
        using var ms = new MemoryStream();
        Frame.Write(ms, op, reqId, new byte[] { (byte)Status.Ok }.Concat(body).ToArray());
        return ms.ToArray();
    }

    private static byte[] ErrResponse(OpCode op, Status status, string message, uint reqId = 1)
    {
        using var ms = new MemoryStream();
        using var payload = new MemoryStream();
        payload.WriteByte((byte)status);
        Primitives.WriteString(payload, message);
        Frame.Write(ms, op, reqId, payload.ToArray());
        return ms.ToArray();
    }

    private static (TcpTransport Transport, Pipe Pipe) Connect(byte[]? canned = null)
    {
        var handshake = OkResponse(OpCode.Handshake, new[] { WireConstants.WireVersion }, reqId: 0);
        var pipe = new Pipe(handshake.Concat(canned ?? []).ToArray());
        var transport = TcpTransport.FromStream(pipe);
        return (transport, pipe);
    }

    [Fact]
    public void Handshake_SendsCanonicalAnonymousRequestWithReqIdZero()
    {
        var (_, pipe) = Connect();
        pipe.Outbound.Position = 0;
        var (op, reqId, payload) = Frame.Read(pipe.Outbound);
        Assert.Equal(OpCode.Handshake, op);
        Assert.Equal(0u, reqId);
        Assert.Equal(
            Requests.EncodeHandshakeRequest(WireConstants.WireVersion, CredentialKind.None, []),
            payload);
    }

    [Fact]
    public void Handshake_ThrowsOnVersionMismatch()
    {
        var response = OkResponse(OpCode.Handshake, new byte[] { WireConstants.WireVersion + 1 }, reqId: 0);
        var pipe = new Pipe(response);
        Assert.Throws<VersionMismatchException>(() => TcpTransport.FromStream(pipe));
    }

    [Fact]
    public void Handshake_PropagatesBrokerErrorStatus()
    {
        var response = ErrResponse(OpCode.Handshake, Status.Unauthorized, "no creds", reqId: 0);
        var pipe = new Pipe(response);
        Assert.Throws<UnauthorizedException>(() => TcpTransport.FromStream(pipe));
    }

    [Fact]
    public void Publish_WritesProduceRequestAndReturnsOffset()
    {
        var offsetBody = BitConverter.GetBytes((long)123);
        Array.Reverse(offsetBody);
        var (transport, pipe) = Connect(OkResponse(OpCode.Produce, offsetBody));
        using (transport)
        {
            var offset = transport.Publish("events", 2, new Record(Key: "k"u8.ToArray(), Value: "v"u8.ToArray()));
            Assert.Equal(123L, offset);
        }
        pipe.Outbound.Position = 0;
        Frame.Read(pipe.Outbound); // skip handshake
        var (op, _, payload) = Frame.Read(pipe.Outbound);
        Assert.Equal(OpCode.Produce, op);
        Assert.Equal(
            Requests.EncodeProduceRequest("events", 2, new Record(Key: "k"u8.ToArray(), Value: "v"u8.ToArray())),
            payload);
    }

    [Fact]
    public void Publish_ThrowsTypedErrorOnUnknownTopic()
    {
        var (transport, _) = Connect(ErrResponse(OpCode.Produce, Status.UnknownTopic, "no topic"));
        using (transport)
        {
            Assert.Throws<UnknownTopicException>(() =>
                transport.Publish("missing", 0, new Record(Value: "v"u8.ToArray())));
        }
    }

    [Fact]
    public void NonHandshakeCalls_UseMonotonicReqIdStartingAtOne()
    {
        var count = BitConverter.GetBytes(0);
        Array.Reverse(count);
        var canned = Enumerable.Range(1, 3)
            .SelectMany(i => OkResponse(OpCode.Metadata, count, (uint)i))
            .ToArray();
        var (transport, pipe) = Connect(canned);
        using (transport)
        {
            for (var i = 0; i < 3; i++) transport.PartitionsFor("events");
        }
        pipe.Outbound.Position = 0;
        var (_, handshakeReqId, _) = Frame.Read(pipe.Outbound);
        Assert.Equal(0u, handshakeReqId);
        for (var expected = 1u; expected <= 3; expected++)
        {
            var (op, reqId, _) = Frame.Read(pipe.Outbound);
            Assert.Equal(OpCode.Metadata, op);
            Assert.Equal(expected, reqId);
        }
    }

    [Fact]
    public void Call_ThrowsOnReqIdMismatch()
    {
        var count = BitConverter.GetBytes(4);
        Array.Reverse(count);
        var wrongReqIdResponse = OkResponse(OpCode.Metadata, count, reqId: 99);
        var (transport, _) = Connect(wrongReqIdResponse);
        using (transport)
        {
            var ex = Assert.Throws<WireFormatException>(() => transport.PartitionsFor("events"));
            Assert.Contains("reqID", ex.Message);
        }
    }

    [Fact]
    public void Dispose_IsIdempotent()
    {
        var (transport, pipe) = Connect();
        transport.Dispose();
        transport.Dispose();
        Assert.True(pipe.Closed);
    }

    [Fact]
    public void Publish_AfterDispose_Throws()
    {
        var (transport, _) = Connect();
        transport.Dispose();
        Assert.Throws<HolocronException>(() =>
            transport.Publish("events", 0, new Record(Value: "v"u8.ToArray())));
    }
}
