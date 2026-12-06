namespace Holocron.Sdk.Errors;

using Holocron.Sdk.Wire;

/// <summary>Base exception for every failure the SDK surfaces.</summary>
public class HolocronException : Exception
{
    public HolocronException(string message) : base(message) { }
    public HolocronException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>The broker sent a frame the SDK could not parse.</summary>
public class WireFormatException : HolocronException
{
    public WireFormatException(string message) : base(message) { }
}

/// <summary>A response status byte other than <see cref="Status.Ok"/>.</summary>
public class ProtocolException : HolocronException
{
    public Status Status { get; }
    public string BrokerMessage { get; }

    public ProtocolException(Status status, string brokerMessage)
        : base($"holocron: broker returned status 0x{(byte)status:X2}: {brokerMessage}")
    {
        Status = status;
        BrokerMessage = brokerMessage;
    }
}

public sealed class UnknownTopicException : ProtocolException
{
    public UnknownTopicException(string brokerMessage) : base(Status.UnknownTopic, brokerMessage) { }
}

public sealed class InvalidPartitionException : ProtocolException
{
    public InvalidPartitionException(string brokerMessage) : base(Status.InvalidPartition, brokerMessage) { }
}

public sealed class InvalidRequestException : ProtocolException
{
    public InvalidRequestException(string brokerMessage) : base(Status.InvalidRequest, brokerMessage) { }
}

public sealed class TopicExistsException : ProtocolException
{
    public TopicExistsException(string brokerMessage) : base(Status.TopicExists, brokerMessage) { }
}

public sealed class VersionMismatchException : ProtocolException
{
    public VersionMismatchException(string brokerMessage) : base(Status.VersionMismatch, brokerMessage) { }
}

public sealed class UnknownMemberException : ProtocolException
{
    public UnknownMemberException(string brokerMessage) : base(Status.UnknownMember, brokerMessage) { }
}

public sealed class RebalanceNeededException : ProtocolException
{
    public RebalanceNeededException(string brokerMessage) : base(Status.RebalanceNeeded, brokerMessage) { }
}

public sealed class NotLeaderException : ProtocolException
{
    public NotLeaderException(string brokerMessage) : base(Status.NotLeader, brokerMessage) { }
}

public sealed class UnauthorizedException : ProtocolException
{
    public UnauthorizedException(string brokerMessage) : base(Status.Unauthorized, brokerMessage) { }
}

public sealed class ForbiddenException : ProtocolException
{
    public ForbiddenException(string brokerMessage) : base(Status.Forbidden, brokerMessage) { }
}

public sealed class RateLimitedException : ProtocolException
{
    public RateLimitedException(string brokerMessage) : base(Status.RateLimited, brokerMessage) { }
}

public sealed class InternalException : ProtocolException
{
    public InternalException(string brokerMessage) : base(Status.Internal, brokerMessage) { }
}

internal static class StatusExceptionFactory
{
    public static ProtocolException Create(Status status, string message) => status switch
    {
        Status.UnknownTopic => new UnknownTopicException(message),
        Status.InvalidPartition => new InvalidPartitionException(message),
        Status.InvalidRequest => new InvalidRequestException(message),
        Status.TopicExists => new TopicExistsException(message),
        Status.VersionMismatch => new VersionMismatchException(message),
        Status.UnknownMember => new UnknownMemberException(message),
        Status.RebalanceNeeded => new RebalanceNeededException(message),
        Status.NotLeader => new NotLeaderException(message),
        Status.Unauthorized => new UnauthorizedException(message),
        Status.Forbidden => new ForbiddenException(message),
        Status.RateLimited => new RateLimitedException(message),
        Status.Internal => new InternalException(message),
        _ => new ProtocolException(status, message),
    };
}
