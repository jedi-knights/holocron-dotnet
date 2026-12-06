# Changelog

All notable changes to this project are documented here. The format
follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and
versions follow [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- Initial SDK scaffold. Low-level synchronous client against the frozen
  [Holocron wire v1](https://github.com/jedi-knights/holocron/blob/v0.38.0/docs/wire-v1.md)
  contract at WireVersion 11. Pairs with holocron broker v0.27.0 or later
  and is tested byte-for-byte against the vendored `wire-v1-fixtures.json`
  from v0.38.0.
- `Client.Connect(address, apiKey, jwt, sslOptions, timeout)` — ergonomic
  entry point; opens a TCP (or TLS) session and completes the wire v11
  handshake.
- `Client.Publish(PartitionRef, Record) -> long` — append one record,
  return the broker-assigned offset.
- `Client.Fetch(PartitionRef, fromOffset, maxRecords) -> IReadOnlyList<Record>` —
  bounded synchronous read, non-blocking.
- `Client.Subscribe(PartitionRef, fromOffset=0) -> IEnumerable<Record>` —
  long-lived tail with long-poll fetches; cursor advances via
  `records[^1].Offset + 1`, immune to compaction gaps.
- `Client.HighWater(PartitionRef) -> long` — next-to-append offset.
- `Client.CreateTopic(TopicSpec)` — register a topic.
- `Client.JoinGroup(group, topics, memberId)` / `Heartbeat` / `LeaveGroup` /
  `Commit` — consumer-group coordination.
- Typed exception hierarchy mapped from broker status codes
  (`UnknownTopicException`, `InvalidPartitionException`, `TopicExistsException`,
  `VersionMismatchException`, `UnauthorizedException`, `ForbiddenException`,
  `RateLimitedException`, `InternalException`, `NotLeaderException`,
  `UnknownMemberException`, `RebalanceNeededException`, `InvalidRequestException`).
- TLS via `SslClientAuthenticationOptions` passthrough — mTLS works by
  supplying a client cert chain before the socket is wrapped.
- Lower-level primitives for SDK authors who need them: `TcpTransport`,
  `Wire.Frame`, `Wire.Requests`, `Wire.Crc32C`, framed-record CRC32C envelope.

### Tested

- 52 unit + conformance tests, all green on .NET 8 / .NET 9.
- Full wire-v1 conformance: nine fixture types (`HandshakeRequest`,
  `ProduceRequest`, `ProduceResponse`, `FetchRequest`, `CreateTopicRequest`,
  `HighWaterRequest`, `HighWaterResponse`, `MetadataRequest`,
  `MetadataResponse`) × encode-equals / decode-equals / round-trip.
- Trailing-byte tolerance locked across every decoder.

### Rejected (outbound)

- Header keys starting with `holocron.` — reserved for broker-internal
  metadata per wire-v1 §Reserved header keys. Inbound records keep these
  headers untouched.

### Known gaps

- LZ4 compression on fetch is not shipped; `Codec.Lz4` throws
  `NotImplementedException`.
- Idempotent producer stamping (`holocron.producer.id` /
  `holocron.producer.seq`) is not shipped; `Publish` is at-least-once.
- `PublishBatch` (opcode 0x0B) is not surfaced on the client.
- Admin-plane opcodes (0x0D – 0x19) are not implemented.
- No async surface yet — the entire SDK is synchronous for the first
  cut, matching `holocron-python` 0.1.0 scope.
