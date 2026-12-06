namespace Holocron.Sdk.Tests;

using System.Text.Json;
using System.Text.Json.Serialization;
using Holocron.Sdk.Wire;

/// <summary>
/// Wire-v1 conformance driven by <c>fixtures/wire-v1-fixtures.json</c>.
/// </summary>
/// <remarks>
/// For every fixture entry, asserts all three checks from the conformance
/// guide: encode-equals, decode-equals, and round-trip. The fixture file is
/// vendored from the Holocron broker release pinned in
/// <c>scripts/refresh-fixtures.sh</c>.
/// </remarks>
public class ConformanceTests
{
    private static readonly Fixtures _fixtures = Load();

    private const int PinnedWireVersion = 11;

    public static IEnumerable<object[]> FixtureNames =>
        _fixtures.Entries.Select(e => new object[] { e.Name });

    [Fact]
    public void FixtureFile_MatchesPinnedWireVersion()
    {
        Assert.Equal(1, _fixtures.StableApiVersion);
        Assert.Equal(PinnedWireVersion, _fixtures.WireVersion);
        Assert.NotEmpty(_fixtures.Entries);
    }

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void EncodeEquals_DecodeEquals_RoundTrip(string fixtureName)
    {
        var entry = _fixtures.Entries.First(e => e.Name == fixtureName);
        var codec = Codecs.ForName(entry.Name);
        var canonical = Convert.FromHexString(entry.Hex);
        var decoded = codec.Decode(canonical);
        AssertDictsEqual(entry.Struct.ToDictionary(), decoded);
        var encoded = codec.Encode(entry.Struct);
        Assert.Equal(canonical, encoded);
        var redecoded = codec.Decode(encoded);
        AssertDictsEqual(decoded, redecoded);
    }

    private static void AssertDictsEqual(IDictionary<string, object?> want, IDictionary<string, object?> got)
    {
        Assert.Equal(want.Keys.OrderBy(k => k), got.Keys.OrderBy(k => k));
        foreach (var key in want.Keys)
        {
            AssertValueEqual(key, want[key], got[key]);
        }
    }

    private static void AssertValueEqual(string key, object? want, object? got)
    {
        switch (want)
        {
            case IDictionary<string, object?> wd:
                Assert.True(got is IDictionary<string, object?>, $"{key}: expected dict");
                AssertDictsEqual(wd, (IDictionary<string, object?>)got!);
                break;
            case IEnumerable<object?> wl when want is not string:
                var gl = Assert.IsAssignableFrom<IEnumerable<object?>>(got);
                var wa = wl.ToArray();
                var ga = gl.ToArray();
                Assert.Equal(wa.Length, ga.Length);
                for (var i = 0; i < wa.Length; i++)
                    AssertValueEqual($"{key}[{i}]", wa[i], ga[i]);
                break;
            default:
                Assert.True(
                    Equals(want, got),
                    $"{key}: want {want?.GetType().Name} {want}, got {got?.GetType().Name} {got}");
                break;
        }
    }

    private static Fixtures Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "wire-v1-fixtures.json");
        using var fs = File.OpenRead(path);
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new StructDictConverter() },
        };
        return JsonSerializer.Deserialize<Fixtures>(fs, options)
            ?? throw new InvalidOperationException("failed to load fixtures");
    }

    private sealed record Fixtures(
        [property: JsonPropertyName("stable_api_version")] int StableApiVersion,
        [property: JsonPropertyName("wire_version")] int WireVersion,
        [property: JsonPropertyName("entries")] List<Entry> Entries);

    private sealed record Entry(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("hex")] string Hex,
        [property: JsonPropertyName("struct")] Dictionary<string, object?> Struct);

    private sealed class StructDictConverter : JsonConverter<Dictionary<string, object?>>
    {
        public override Dictionary<string, object?> Read(
            ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            return ReadValue(ref reader) as Dictionary<string, object?>
                ?? new Dictionary<string, object?>();
        }

        public override void Write(
            Utf8JsonWriter writer, Dictionary<string, object?> value, JsonSerializerOptions options)
            => throw new NotImplementedException();

        private static object? ReadValue(ref Utf8JsonReader reader)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject: return ReadObject(ref reader);
                case JsonTokenType.StartArray: return ReadArray(ref reader);
                case JsonTokenType.String: return reader.GetString();
                case JsonTokenType.Number:
                    // Explicit branching — the ternary form promotes long → double.
                    if (reader.TryGetInt64(out var i)) return i;
                    return reader.GetDouble();
                case JsonTokenType.True: return true;
                case JsonTokenType.False: return false;
                case JsonTokenType.Null: return null;
                default: throw new JsonException($"unexpected token {reader.TokenType}");
            }
        }

        private static Dictionary<string, object?> ReadObject(ref Utf8JsonReader reader)
        {
            var dict = new Dictionary<string, object?>();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                var key = reader.GetString()!;
                reader.Read();
                dict[key] = ReadValue(ref reader);
            }
            return dict;
        }

        private static List<object?> ReadArray(ref Utf8JsonReader reader)
        {
            var list = new List<object?>();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                list.Add(ReadValue(ref reader));
            }
            return list;
        }
    }

    /// <summary>
    /// Dispatch for each fixture name. Encoder takes the Go-side struct dict and
    /// returns the canonical bytes; decoder takes bytes and returns a struct-dict
    /// projection suitable for equality against the fixture's <c>Struct</c>.
    /// </summary>
    private static class Codecs
    {
        public interface ICodec
        {
            byte[] Encode(IDictionary<string, object?> s);
            IDictionary<string, object?> Decode(ReadOnlySpan<byte> body);
        }

        public static ICodec ForName(string name) => name switch
        {
            "HandshakeRequest" => HandshakeRequest.Instance,
            "MetadataRequest" => MetadataRequest.Instance,
            "MetadataResponse" => MetadataResponse.Instance,
            "ProduceRequest" => ProduceRequest.Instance,
            "ProduceResponse" => ProduceResponse.Instance,
            "FetchRequest" => FetchRequest.Instance,
            "CreateTopicRequest" => CreateTopicRequest.Instance,
            "HighWaterRequest" => HighWaterRequest.Instance,
            "HighWaterResponse" => HighWaterResponse.Instance,
            _ => throw new ArgumentException($"no codec for fixture {name}"),
        };

        private static Record RecordFromStruct(IDictionary<string, object?> s)
        {
            var headerKeys = (s["HeaderKeys"] as List<object?> ?? []).Cast<string>().ToList();
            var headers = headerKeys.Select(k => new Header(k, [])).ToList();
            return new Record(
                Offset: Convert.ToInt64(s["Offset"]),
                Timestamp: Convert.ToInt64(s["Timestamp"]),
                Key: Convert.FromBase64String((string)s["Key_b64"]!),
                Value: Convert.FromBase64String((string)s["Value_b64"]!),
                Headers: headers);
        }

        private static Dictionary<string, object?> RecordToStruct(Record r) => new()
        {
            ["HeaderKeys"] = (object)r.Headers.Select(h => (object?)h.Key).ToList(),
            ["Key_b64"] = Convert.ToBase64String(r.Key),
            ["Offset"] = r.Offset,
            ["Timestamp"] = r.Timestamp,
            ["Value_b64"] = Convert.ToBase64String(r.Value),
        };

        public sealed class HandshakeRequest : ICodec
        {
            public static readonly HandshakeRequest Instance = new();
            public byte[] Encode(IDictionary<string, object?> s) => Requests.EncodeHandshakeRequest(
                (byte)Convert.ToInt32(s["Version"]),
                (CredentialKind)Convert.ToInt32(s["CredentialKind"]),
                Convert.FromBase64String((string)s["Credential_b64"]!));
            public IDictionary<string, object?> Decode(ReadOnlySpan<byte> body)
            {
                var (version, kind, credential) = Requests.DecodeHandshakeRequest(body);
                return new Dictionary<string, object?>
                {
                    ["Version"] = (long)version,
                    ["CredentialKind"] = (long)kind,
                    ["Credential_b64"] = Convert.ToBase64String(credential),
                };
            }
        }

        public sealed class HighWaterRequest : ICodec
        {
            public static readonly HighWaterRequest Instance = new();
            public byte[] Encode(IDictionary<string, object?> s) => Requests.EncodeHighWaterRequest(
                (string)s["Topic"]!, Convert.ToInt32(s["Partition"]));
            public IDictionary<string, object?> Decode(ReadOnlySpan<byte> body)
            {
                var (topic, partition) = Requests.DecodeHighWaterRequest(body);
                return new Dictionary<string, object?>
                {
                    ["Topic"] = topic,
                    ["Partition"] = (long)partition,
                };
            }
        }

        public sealed class HighWaterResponse : ICodec
        {
            public static readonly HighWaterResponse Instance = new();
            public byte[] Encode(IDictionary<string, object?> s) =>
                Requests.EncodeHighWaterResponse(Convert.ToInt64(s["HighWater"]));
            public IDictionary<string, object?> Decode(ReadOnlySpan<byte> body) => new Dictionary<string, object?>
            {
                ["HighWater"] = Requests.DecodeHighWaterResponse(body),
            };
        }

        public sealed class MetadataRequest : ICodec
        {
            public static readonly MetadataRequest Instance = new();
            public byte[] Encode(IDictionary<string, object?> s) => Requests.EncodeMetadataRequest((string)s["Topic"]!);
            public IDictionary<string, object?> Decode(ReadOnlySpan<byte> body) => new Dictionary<string, object?>
            {
                ["Topic"] = Requests.DecodeMetadataRequest(body),
            };
        }

        public sealed class MetadataResponse : ICodec
        {
            public static readonly MetadataResponse Instance = new();
            public byte[] Encode(IDictionary<string, object?> s) =>
                Requests.EncodeMetadataResponse(Convert.ToInt32(s["PartitionCount"]));
            public IDictionary<string, object?> Decode(ReadOnlySpan<byte> body) => new Dictionary<string, object?>
            {
                ["PartitionCount"] = (long)Requests.DecodeMetadataResponse(body),
            };
        }

        public sealed class ProduceRequest : ICodec
        {
            public static readonly ProduceRequest Instance = new();
            public byte[] Encode(IDictionary<string, object?> s) => Requests.EncodeProduceRequest(
                (string)s["Topic"]!,
                Convert.ToInt32(s["Partition"]),
                RecordFromStruct((IDictionary<string, object?>)s["Record"]!));
            public IDictionary<string, object?> Decode(ReadOnlySpan<byte> body)
            {
                var (topic, partition, record) = Requests.DecodeProduceRequest(body);
                return new Dictionary<string, object?>
                {
                    ["Topic"] = topic,
                    ["Partition"] = (long)partition,
                    ["Record"] = RecordToStruct(record),
                };
            }
        }

        public sealed class ProduceResponse : ICodec
        {
            public static readonly ProduceResponse Instance = new();
            public byte[] Encode(IDictionary<string, object?> s) =>
                Requests.EncodeProduceResponse(Convert.ToInt64(s["Offset"]));
            public IDictionary<string, object?> Decode(ReadOnlySpan<byte> body) => new Dictionary<string, object?>
            {
                ["Offset"] = Requests.DecodeProduceResponse(body),
            };
        }

        public sealed class FetchRequest : ICodec
        {
            public static readonly FetchRequest Instance = new();
            public byte[] Encode(IDictionary<string, object?> s) => Requests.EncodeFetchRequest(
                (string)s["Topic"]!,
                Convert.ToInt32(s["Partition"]),
                Convert.ToInt64(s["FromOffset"]),
                Convert.ToInt32(s["MaxRecords"]),
                Convert.ToInt32(s["MaxWaitMs"]),
                (byte)Convert.ToInt32(s["AcceptCodec"]));
            public IDictionary<string, object?> Decode(ReadOnlySpan<byte> body)
            {
                var (topic, partition, fromOffset, maxRecords, maxWaitMs, acceptCodec) = Requests.DecodeFetchRequest(body);
                return new Dictionary<string, object?>
                {
                    ["Topic"] = topic,
                    ["Partition"] = (long)partition,
                    ["FromOffset"] = fromOffset,
                    ["MaxRecords"] = (long)maxRecords,
                    ["MaxWaitMs"] = (long)maxWaitMs,
                    ["AcceptCodec"] = (long)acceptCodec,
                };
            }
        }

        public sealed class FetchResponse : ICodec
        {
            public static readonly FetchResponse Instance = new();
            public byte[] Encode(IDictionary<string, object?> s)
            {
                var recordsList = (List<object?>)s["Records"]!;
                var records = recordsList.Cast<IDictionary<string, object?>>().Select(RecordFromStruct).ToList();
                return Requests.EncodeFetchResponse(records, (Codec)Convert.ToInt32(s["Codec"]));
            }
            public IDictionary<string, object?> Decode(ReadOnlySpan<byte> body)
            {
                var codec = body.Length == 0 ? Codec.None : (Codec)body[0];
                var records = Requests.DecodeFetchResponse(body);
                return new Dictionary<string, object?>
                {
                    ["Codec"] = (long)codec,
                    ["Records"] = records.Select(r => (object?)RecordToStruct(r)).ToList(),
                };
            }
        }

        public sealed class CreateTopicRequest : ICodec
        {
            public static readonly CreateTopicRequest Instance = new();
            public byte[] Encode(IDictionary<string, object?> s) => Requests.EncodeCreateTopicRequest(
                (string)s["Name"]!,
                Convert.ToInt32(s["PartitionCount"]),
                Convert.ToInt64(s["RetentionMs"]),
                Convert.ToInt64(s["SegmentBytes"]),
                Convert.ToBoolean(s["Compacted"]));
            public IDictionary<string, object?> Decode(ReadOnlySpan<byte> body)
            {
                var (name, partitionCount, retentionMs, segmentBytes, compacted) = Requests.DecodeCreateTopicRequest(body);
                return new Dictionary<string, object?>
                {
                    ["Name"] = name,
                    ["PartitionCount"] = (long)partitionCount,
                    ["RetentionMs"] = retentionMs,
                    ["SegmentBytes"] = segmentBytes,
                    ["Compacted"] = compacted,
                };
            }
        }
    }
}

/// <summary>Deep-equals helpers for the fixture struct-dict shape.</summary>
internal static class StructDictExt
{
    public static IDictionary<string, object?> ToDictionary(this Dictionary<string, object?> dict)
        => NormalizeDict(dict);

    public static IDictionary<string, object?> NormalizeDict(Dictionary<string, object?> dict)
        => dict.ToDictionary(kv => kv.Key, kv => NormalizeValue(kv.Value));

    private static object? NormalizeValue(object? v) => v switch
    {
        Dictionary<string, object?> d => NormalizeDict(d),
        List<object?> l => (object?)l.Select(NormalizeValue).ToList(),
        _ => v,
    };
}
