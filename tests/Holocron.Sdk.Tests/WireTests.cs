namespace Holocron.Sdk.Tests;

using System.IO;
using Holocron.Sdk.Errors;
using Holocron.Sdk.Wire;

public class PrimitiveTests
{
    [Fact]
    public void EncodeString_WritesLengthThenUtf8()
    {
        using var ms = new MemoryStream();
        Primitives.WriteString(ms, "events");
        Assert.Equal(Convert.FromHexString("00000006").Concat("events"u8.ToArray()).ToArray(), ms.ToArray());
    }

    [Fact]
    public void DecodeString_ReturnsValueAndConsumed()
    {
        var buf = Convert.FromHexString("00000006")
            .Concat("events"u8.ToArray())
            .Concat("trailing"u8.ToArray())
            .ToArray();
        var value = Primitives.DecodeString(buf, out var consumed);
        Assert.Equal("events", value);
        Assert.Equal(10, consumed);
    }

    [Fact]
    public void DecodeString_ThrowsOnShortBuffer()
    {
        Assert.Throws<WireFormatException>(() => Primitives.DecodeString(new byte[] { 0, 0 }, out _));
    }
}

public class FrameTests
{
    [Fact]
    public void Write_EmitsLenOpReqIdPayload()
    {
        using var ms = new MemoryStream();
        Frame.Write(ms, OpCode.Metadata, 0x01020304, new byte[] { 0xAA, 0xBB });
        // length = 1 (op) + 4 (reqID) + 2 (payload) = 7
        Assert.Equal(
            Convert.FromHexString("00000007" + "03" + "01020304")
                .Concat(new byte[] { 0xAA, 0xBB })
                .ToArray(),
            ms.ToArray());
    }

    [Fact]
    public void Read_RoundTrips()
    {
        using var ms = new MemoryStream();
        Frame.Write(ms, OpCode.Produce, 42, "payload"u8);
        ms.Position = 0;
        var (op, reqId, payload) = Frame.Read(ms);
        Assert.Equal(OpCode.Produce, op);
        Assert.Equal(42u, reqId);
        Assert.Equal("payload"u8.ToArray(), payload);
    }

    [Fact]
    public void Read_RejectsOversizedLength()
    {
        var tooBig = BitConverter.GetBytes(WireConstants.MaxFrameBytes + 1);
        Array.Reverse(tooBig);
        using var ms = new MemoryStream(tooBig);
        Assert.Throws<WireFormatException>(() => Frame.Read(ms));
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(4)]
    public void Read_RejectsFrameShorterThanHeader(int shortLen)
    {
        var lenBytes = BitConverter.GetBytes(shortLen);
        Array.Reverse(lenBytes);
        var buf = lenBytes.Concat(new byte[shortLen]).ToArray();
        using var ms = new MemoryStream(buf);
        Assert.Throws<WireFormatException>(() => Frame.Read(ms));
    }
}

public class WireVersionTests
{
    [Fact]
    public void WireVersion_IsEleven() => Assert.Equal(11, WireConstants.WireVersion);
}

public class HandshakeTests
{
    [Fact]
    public void EncodeAnonymous_MatchesCanonicalBytes()
    {
        var encoded = Requests.EncodeHandshakeRequest(WireConstants.WireVersion, CredentialKind.None, []);
        Assert.Equal(Convert.FromHexString("0b" + "00" + "00000000"), encoded);
    }

    [Fact]
    public void DecodeResponse_ReturnsVersionByte()
    {
        Assert.Equal(WireConstants.WireVersion,
            Requests.DecodeHandshakeResponse(new[] { WireConstants.WireVersion }));
    }

    [Fact]
    public void DecodeResponse_ThrowsOnEmpty()
    {
        Assert.Throws<WireFormatException>(() => Requests.DecodeHandshakeResponse([]));
    }
}

public class ResponseReadingTests
{
    [Fact]
    public void ReadResponse_ReturnsReqIdAndBodyForOkStatus()
    {
        var body = BitConverter.GetBytes((long)99);
        Array.Reverse(body);
        var payload = new byte[] { (byte)Status.Ok }.Concat(body).ToArray();
        using var ms = new MemoryStream();
        Frame.Write(ms, OpCode.Produce, 7, payload);
        ms.Position = 0;
        var (reqId, got) = Frame.ReadResponse(ms, OpCode.Produce);
        Assert.Equal(7u, reqId);
        Assert.Equal(body, got);
    }

    [Fact]
    public void ReadResponse_ThrowsTypedErrorForKnownStatus()
    {
        var msgBytes = EncodeStringToBytes("unknown topic");
        var payload = new byte[] { (byte)Status.UnknownTopic }.Concat(msgBytes).ToArray();
        using var ms = new MemoryStream();
        Frame.Write(ms, OpCode.Metadata, 1, payload);
        ms.Position = 0;
        var ex = Assert.Throws<UnknownTopicException>(() => Frame.ReadResponse(ms, OpCode.Metadata));
        Assert.Equal(Status.UnknownTopic, ex.Status);
        Assert.Equal("unknown topic", ex.BrokerMessage);
    }

    [Fact]
    public void ReadResponse_ThrowsGenericForUnknownStatus()
    {
        const byte unknownStatus = 0x7F;
        var payload = new byte[] { unknownStatus }.Concat(EncodeStringToBytes("boom")).ToArray();
        using var ms = new MemoryStream();
        Frame.Write(ms, OpCode.Produce, 1, payload);
        ms.Position = 0;
        var ex = Assert.Throws<ProtocolException>(() => Frame.ReadResponse(ms, OpCode.Produce));
        Assert.Equal((Status)unknownStatus, ex.Status);
        Assert.Equal("boom", ex.BrokerMessage);
    }

    [Fact]
    public void ReadResponse_ThrowsOnOpcodeMismatch()
    {
        using var ms = new MemoryStream();
        Frame.Write(ms, OpCode.Metadata, 1, new byte[] { (byte)Status.Ok });
        ms.Position = 0;
        Assert.Throws<WireFormatException>(() => Frame.ReadResponse(ms, OpCode.Produce));
    }

    private static byte[] EncodeStringToBytes(string s)
    {
        using var ms = new MemoryStream();
        Primitives.WriteString(ms, s);
        return ms.ToArray();
    }
}

public class RecordTests
{
    [Fact]
    public void EncodeNoHeaders_MatchesGoLayout()
    {
        var record = new Record(Key: "k"u8.ToArray(), Value: "v"u8.ToArray());
        var expected = Convert.FromHexString("0000000000000000") // offset
            .Concat(Convert.FromHexString("0000000000000000")) // timestamp
            .Concat(Convert.FromHexString("00000001")).Concat("k"u8.ToArray()) // key
            .Concat(Convert.FromHexString("00000001")).Concat("v"u8.ToArray()) // value
            .Concat(Convert.FromHexString("00000000")) // header count
            .ToArray();
        Assert.Equal(expected, Wire.RecordCodec.Encode(record));
        Assert.Equal(30, expected.Length);
    }

    [Fact]
    public void RoundTripWithHeaders()
    {
        var record = new Record(
            Offset: 7,
            Timestamp: 123_456,
            Key: "user-42"u8.ToArray(),
            Value: "{\"a\":1}"u8.ToArray(),
            Headers: new[] { new Header("trace", "abc"u8.ToArray()) });
        var decoded = Wire.RecordCodec.Decode(Wire.RecordCodec.Encode(record), out var consumed);
        Assert.Equal(record, decoded);
        Assert.Equal(Wire.RecordCodec.Encode(record).Length, consumed);
    }
}

public class Crc32CTests
{
    [Theory]
    [InlineData("", 0x00000000u)]
    [InlineData("a", 0xC1D04330u)]
    [InlineData("123456789", 0xE3069283u)]
    [InlineData("The quick brown fox jumps over the lazy dog", 0x22620404u)]
    public void MatchesKnownVectors(string s, uint expected)
    {
        Assert.Equal(expected, Crc32C.Compute(System.Text.Encoding.UTF8.GetBytes(s)));
    }
}
