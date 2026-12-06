namespace Holocron.Sdk.Wire;

/// <summary>
/// Wire-protocol constants. Byte-for-byte compatible with
/// <c>github.com/jedi-knights/holocron/proto</c> at WireVersion 11.
/// </summary>
/// <remarks>
/// Frame layout:
/// <code>
///     [u32 BE body_length][u8 opcode][u32 BE reqID][payload]
/// </code>
/// <para>
/// <c>body_length</c> covers op (1) + reqID (4) + payload, so the
/// minimum value is 5. The handshake exchange uses <c>reqID = 0</c>
/// by convention; every other request carries a per-connection
/// monotonic reqID that the broker echoes in the matching response.
/// </para>
/// </remarks>
public static class WireConstants
{
    /// <summary>Wire protocol version this SDK speaks.</summary>
    public const byte WireVersion = 11;

    /// <summary>Maximum frame body length the SDK will accept, matching Go <c>maxFrameBytes</c>.</summary>
    public const int MaxFrameBytes = 64 * 1024 * 1024;

    /// <summary>Length of the frame header body: op (1) + reqID (4).</summary>
    internal const int FrameHeaderBytes = 5;

    /// <summary>reqID reserved for the handshake exchange.</summary>
    public const uint HandshakeReqId = 0;
}

/// <summary>Wire opcodes. Names mirror the Go <c>proto.OpCode</c> constants.</summary>
public enum OpCode : byte
{
    Produce = 0x01,
    Fetch = 0x02,
    Metadata = 0x03,
    CreateTopic = 0x04,
    Commit = 0x05,
    Handshake = 0x06,
    JoinGroup = 0x07,
    Heartbeat = 0x08,
    LeaveGroup = 0x09,
    Sync = 0x0A,
    ProduceBatch = 0x0B,
    HighWater = 0x0C,
}

/// <summary>Response status byte. Names mirror the Go <c>proto.Status</c> constants.</summary>
public enum Status : byte
{
    Ok = 0x00,
    UnknownTopic = 0x10,
    InvalidPartition = 0x11,
    InvalidRequest = 0x12,
    TopicExists = 0x13,
    VersionMismatch = 0x20,
    UnknownMember = 0x30,
    RebalanceNeeded = 0x31,
    NotLeader = 0x40,
    Unauthorized = 0x50,
    Forbidden = 0x51,
    RateLimited = 0x60,
    Internal = 0xFF,
}

/// <summary>Handshake credential tags. Mirrors Go <c>proto.CredentialKind</c>.</summary>
public enum CredentialKind : byte
{
    None = 0,
    ApiKey = 1,
    Jwt = 2,
}

/// <summary>Records payload codec. Mirrors Go <c>proto.Codec</c>.</summary>
public enum Codec : byte
{
    None = 0,
    Lz4 = 1,
}
