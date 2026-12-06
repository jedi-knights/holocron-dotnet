namespace Holocron.Sdk.Tests;

using System.IO;
using Holocron.Sdk.Errors;
using Holocron.Sdk.Wire;

public class ClientTests
{
    private static byte[] OkHandshake()
    {
        using var ms = new MemoryStream();
        Frame.Write(ms, OpCode.Handshake, 0,
            new byte[] { (byte)Status.Ok, WireConstants.WireVersion });
        return ms.ToArray();
    }

    private static byte[] Ok(OpCode op, byte[] body, uint reqId = 1)
    {
        using var ms = new MemoryStream();
        Frame.Write(ms, op, reqId, new byte[] { (byte)Status.Ok }.Concat(body).ToArray());
        return ms.ToArray();
    }

    private static (Client Client, Pipe Pipe) MakeClient(byte[]? canned = null)
    {
        var pipe = new Pipe(OkHandshake().Concat(canned ?? []).ToArray());
        var transport = TcpTransport.FromStream(pipe);
        return (new Client(transport), pipe);
    }

    [Fact]
    public void Connect_RejectsBothApiKeyAndJwt()
    {
        Assert.Throws<ArgumentException>(() => Client.Connect("unused:0", apiKey: "k", jwt: new byte[] { 1 }));
    }

    [Fact]
    public void Publish_EncodesProduceRequestAndReturnsOffset()
    {
        var offsetBody = BitConverter.GetBytes((long)42);
        Array.Reverse(offsetBody);
        var (client, pipe) = MakeClient(Ok(OpCode.Produce, offsetBody));
        using (client)
        {
            var record = new Record(Key: "k"u8.ToArray(), Value: "v"u8.ToArray());
            var offset = client.Publish(new PartitionRef("events", 3), record);
            Assert.Equal(42L, offset);
            pipe.Outbound.Position = 0;
            Frame.Read(pipe.Outbound); // skip handshake
            var (op, _, payload) = Frame.Read(pipe.Outbound);
            Assert.Equal(OpCode.Produce, op);
            Assert.Equal(Requests.EncodeProduceRequest("events", 3, record), payload);
        }
    }

    [Theory]
    [InlineData("holocron.producer.id")]
    [InlineData("holocron.producer.seq")]
    [InlineData("holocron.")]
    [InlineData("holocron.anything")]
    public void Publish_RejectsReservedHeaderKeys(string reservedKey)
    {
        var offsetBody = BitConverter.GetBytes((long)0);
        Array.Reverse(offsetBody);
        var (client, _) = MakeClient(Ok(OpCode.Produce, offsetBody));
        using (client)
        {
            var record = new Record(
                Value: "v"u8.ToArray(),
                Headers: new[] { new Header(reservedKey, "x"u8.ToArray()) });
            Assert.Throws<ArgumentException>(() =>
                client.Publish(new PartitionRef("events"), record));
        }
    }

    [Fact]
    public void Publish_AcceptsUserDefinedHeaders()
    {
        var offsetBody = BitConverter.GetBytes((long)0);
        Array.Reverse(offsetBody);
        var (client, pipe) = MakeClient(Ok(OpCode.Produce, offsetBody));
        using (client)
        {
            var record = new Record(
                Value: "v"u8.ToArray(),
                Headers: new[]
                {
                    new Header("content-type", "application/json"u8.ToArray()),
                    new Header("trace-id", "abcd"u8.ToArray()),
                });
            client.Publish(new PartitionRef("events"), record);
            pipe.Outbound.Position = 0;
            Frame.Read(pipe.Outbound); // skip handshake
            var (_, _, payload) = Frame.Read(pipe.Outbound);
            Assert.Equal(Requests.EncodeProduceRequest("events", 0, record), payload);
        }
    }

    [Fact]
    public void HighWater_ReturnsBrokerValue()
    {
        var hw = BitConverter.GetBytes((long)17);
        Array.Reverse(hw);
        var (client, _) = MakeClient(Ok(OpCode.HighWater, hw));
        using (client)
        {
            Assert.Equal(17L, client.HighWater(new PartitionRef("events", 1)));
        }
    }

    [Fact]
    public void JoinGroup_DecodesAssignments()
    {
        var responseBody = Requests.EncodeJoinGroupResponse("m-1", 3, new[] { ("events", 0, 7L) });
        var (client, _) = MakeClient(Ok(OpCode.JoinGroup, responseBody));
        using (client)
        {
            var result = client.JoinGroup("workers", new[] { "events" });
            Assert.Equal("m-1", result.MemberId);
            Assert.Equal(3, result.Generation);
            Assert.Equal(new[] { new Assignment("events", 0, 7) }, result.Assignments);
        }
    }

    [Fact]
    public void Heartbeat_PropagatesRebalanceFlag()
    {
        var (client, _) = MakeClient(Ok(OpCode.Heartbeat, Requests.EncodeHeartbeatResponse(true)));
        using (client)
        {
            Assert.True(client.Heartbeat("workers", "m-1", generation: 2, maxWaitMs: 250));
        }
    }
}
