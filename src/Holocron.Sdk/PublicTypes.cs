namespace Holocron.Sdk;

/// <summary>Reference to one partition of a topic. Omitting <c>Index</c> targets the whole topic.</summary>
public sealed record PartitionRef(string Topic, int Index = 0);

/// <summary>Specification for creating a new topic.</summary>
public sealed record TopicSpec(
    string Name,
    int PartitionCount = 1,
    long RetentionMs = 0,
    long SegmentBytes = 0,
    bool Compacted = false);

/// <summary>One partition assignment handed back to a consumer-group member.</summary>
public sealed record Assignment(string Topic, int Partition, long CommittedOffset);

/// <summary>Result of a successful <see cref="Client.JoinGroupAsync"/> call.</summary>
public sealed record JoinResult(
    string MemberId,
    int Generation,
    IReadOnlyList<Assignment> Assignments);
