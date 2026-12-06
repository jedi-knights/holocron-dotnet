# holocron-dotnet

.NET SDK for the [Holocron](https://github.com/jedi-knights/holocron) message broker.

![CI](https://github.com/jedi-knights/holocron-dotnet/actions/workflows/ci.yml/badge.svg)
![Publish](https://github.com/jedi-knights/holocron-dotnet/actions/workflows/publish.yml/badge.svg)
![Maturity](https://img.shields.io/badge/maturity-pre--alpha-orange)
![.NET](https://img.shields.io/badge/.NET-8.0%20%7C%209.0-512BD4?logo=.net)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

> **Status:** Alpha. First cut of the .NET SDK — synchronous `Client`
> (`Connect` / `Publish` / `Fetch` / `Subscribe` / `HighWater` /
> `CreateTopic` / consumer-group coordination) tested byte-for-byte against
> the [Holocron broker](https://github.com/jedi-knights/holocron) v0.38.0
> wire v11 contract (per-frame reqID). Mirrors `holocron-python` 0.1.0 scope.

## Table of contents

<p align="center">
<a href="#requirements">Requirements</a> ·
<a href="#installation">Installation</a> ·
<a href="#usage">Usage</a> ·
<a href="#development">Development</a> ·
<a href="#contributing">Contributing</a>
</p>

## Overview

Holocron is a Go-native distributed log broker — append-only topics,
per-partition strict ordering, replayable consumers, Raft replication.
The reference SDK ships in the broker repository.

This repository is the **.NET client**. It lets .NET applications produce
records to topics, consume from them (individually or as part of a
consumer group), and manage offsets — the same shape as the Go SDK in
[`jedi-knights/holocron`](https://github.com/jedi-knights/holocron) and
the Python SDK in [`jedi-knights/holocron-python`](https://github.com/jedi-knights/holocron-python).

## Features

- Synchronous `Client` over TCP or TLS
- Wire v11 encoder/decoder (per-frame reqID) — byte-identical to the Go reference
- Typed exception hierarchy mapped from broker status codes
- Byte-for-byte conformance tests against the vendored `wire-v1-fixtures.json`
- Multi-target `net8.0` + `net9.0` with nullable reference types + warnings-as-errors
- Zero third-party runtime dependencies (SourceLink is build-only)

## Requirements

- .NET **8.0 or 9.0**
- A running [Holocron broker](https://github.com/jedi-knights/holocron) at **v0.27.0 or later** (first release of wire v11)

## Installation

From NuGet:

```bash
dotnet add package Holocron.Sdk
```

From source:

```bash
git clone https://github.com/jedi-knights/holocron-dotnet.git
cd holocron-dotnet
dotnet restore
```

## Usage

Publish one record to a running broker at `localhost:9092`, then read it back:

```csharp
using Holocron.Sdk;

using var client = Client.Connect("localhost:9092", apiKey: "my-key");

client.CreateTopic(new TopicSpec("events", PartitionCount: 1));

var offset = client.Publish(
    new PartitionRef("events"),
    new Record(Key: "user-42"u8.ToArray(), Value: """{"action":"login"}"""u8.ToArray()));
Console.WriteLine($"appended at offset {offset}");

foreach (var r in client.Fetch(new PartitionRef("events"), fromOffset: 0, maxRecords: 10))
{
    Console.WriteLine($"{r.Offset} {System.Text.Encoding.UTF8.GetString(r.Value)}");
}
```

For a long-lived tail that blocks for new records, use `client.Subscribe(...)` — an
`IEnumerable<Record>` that advances its cursor via `records[^1].Offset + 1`, so
compaction gaps never stall or double-deliver.

TLS works by passing an `SslClientAuthenticationOptions`:

```csharp
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

var tls = new SslClientAuthenticationOptions
{
    TargetHost = "broker.example.com",
    ClientCertificates =
    [
        X509CertificateLoader.LoadPkcs12FromFile("client.pfx", password: null),
    ],
};

using var client = Client.Connect("broker.example.com:9092", apiKey: "k", sslOptions: tls);
```

## Development

```bash
dotnet restore
dotnet build
dotnet test
```

### Wire fixtures

`tests/Holocron.Sdk.Tests/fixtures/wire-v1-fixtures.json` is vendored from a
pinned [Holocron](https://github.com/jedi-knights/holocron) release and driven
by `ConformanceTests` to prove the SDK's encoders and decoders agree with the
frozen wire v1 contract byte-for-byte.

To upgrade the broker contract the SDK is tested against:

1. Edit `HOLOCRON_RELEASE` at the top of `scripts/refresh-fixtures.sh` to the new tag.
2. Run `./scripts/refresh-fixtures.sh` — it rewrites the vendored fixture file in place.
3. Commit the diff. CI's `wire-fixtures` job re-runs the script and fails on any drift between the pin and the committed file.

## Contributing

Issues and pull requests are welcome. The short version:

- One PR, one `type(scope)` pair (Conventional Commits for the title).
- Add tests with the change.
- Wire-protocol-breaking changes must land in lockstep with the corresponding broker PR.

## License

[MIT](LICENSE).
