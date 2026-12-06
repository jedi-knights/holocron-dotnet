namespace Holocron.Sdk.Wire;

using System.Buffers.Binary;
using System.IO;
using Holocron.Sdk.Errors;

/// <summary>
/// Frame-level I/O.
/// </summary>
/// <remarks>
/// Frame layout (wire v11):
/// <code>
///     [u32 BE body_length][u8 opcode][u32 BE reqID][payload]
/// </code>
/// <para>
/// <c>body_length</c> covers op + reqID + payload (minimum 5). Responses
/// prefix the payload with a 1-byte status; non-OK means the remainder
/// is a length-prefixed UTF-8 error message.
/// </para>
/// </remarks>
public static class Frame
{
    /// <summary>Write one wire frame to <paramref name="stream"/>.</summary>
    public static void Write(Stream stream, OpCode op, uint reqId, ReadOnlySpan<byte> payload)
    {
        Span<byte> header = stackalloc byte[9];
        BinaryPrimitives.WriteUInt32BigEndian(header[..4], (uint)(WireConstants.FrameHeaderBytes + payload.Length));
        header[4] = (byte)op;
        BinaryPrimitives.WriteUInt32BigEndian(header[5..9], reqId);
        stream.Write(header);
        if (!payload.IsEmpty) stream.Write(payload);
    }

    /// <summary>Read one wire frame. Returns <c>(op, reqID, payload)</c>.</summary>
    public static (OpCode Op, uint ReqId, byte[] Payload) Read(Stream stream)
    {
        var lengthBuf = ReadExact(stream, 4);
        var n = BinaryPrimitives.ReadUInt32BigEndian(lengthBuf);
        if (n < WireConstants.FrameHeaderBytes)
            throw new WireFormatException($"short frame ({n} bytes)");
        if (n > WireConstants.MaxFrameBytes)
            throw new WireFormatException($"frame too large ({n} bytes)");
        var body = ReadExact(stream, (int)n);
        var op = (OpCode)body[0];
        var reqId = BinaryPrimitives.ReadUInt32BigEndian(body.AsSpan(1, 4));
        var payload = new byte[n - WireConstants.FrameHeaderBytes];
        Array.Copy(body, WireConstants.FrameHeaderBytes, payload, 0, payload.Length);
        return (op, reqId, payload);
    }

    /// <summary>
    /// Read a response frame, validate the opcode, and return <c>(reqID, body)</c>.
    /// Throws a <see cref="ProtocolException"/> subclass if the status byte is not OK.
    /// </summary>
    public static (uint ReqId, byte[] Body) ReadResponse(Stream stream, OpCode expectedOp)
    {
        var (op, reqId, payload) = Read(stream);
        if (op != expectedOp)
            throw new WireFormatException(
                $"expected opcode 0x{(byte)expectedOp:X2}, got 0x{(byte)op:X2}");
        if (payload.Length == 0)
            throw new WireFormatException("response missing status byte");
        var status = (Status)payload[0];
        var body = new byte[payload.Length - 1];
        Array.Copy(payload, 1, body, 0, body.Length);
        if (status == Status.Ok) return (reqId, body);
        var message = string.Empty;
        if (body.Length > 0)
        {
            try { message = Primitives.DecodeString(body, out _); }
            catch (WireFormatException) { message = string.Empty; }
        }
        throw StatusExceptionFactory.Create(status, message);
    }

    private static byte[] ReadExact(Stream stream, int n)
    {
        var buf = new byte[n];
        var got = 0;
        while (got < n)
        {
            var read = stream.Read(buf, got, n - got);
            if (read == 0)
                throw new WireFormatException($"unexpected EOF: need {n} bytes, got {got}");
            got += read;
        }
        return buf;
    }
}
