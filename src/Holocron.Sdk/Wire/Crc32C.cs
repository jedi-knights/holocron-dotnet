namespace Holocron.Sdk.Wire;

/// <summary>
/// CRC32C (Castagnoli, reflected) implementation. Matches
/// <c>hash/crc32.Checksum(data, hash/crc32.MakeTable(crc32.Castagnoli))</c>
/// on the Go side — the broker uses this for framed-record integrity on
/// the fetch path.
/// </summary>
/// <remarks>
/// A hand-rolled table-driven implementation keeps the SDK free of
/// netstandard-breaking PackageReferences. <c>System.IO.Hashing.Crc32C</c>
/// is only stable in .NET 10+, which this SDK does not require.
/// </remarks>
public static class Crc32C
{
    private const uint Poly = 0x82F63B78; // Castagnoli, reflected
    private static readonly uint[] Table = BuildTable();

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (var i = 0u; i < 256; i++)
        {
            var c = i;
            for (var j = 0; j < 8; j++)
            {
                c = (c & 1) != 0 ? (c >> 1) ^ Poly : c >> 1;
            }
            table[i] = c;
        }
        return table;
    }

    /// <summary>Compute the CRC32C checksum of <paramref name="data"/>.</summary>
    public static uint Compute(ReadOnlySpan<byte> data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            c = Table[(c ^ b) & 0xFF] ^ (c >> 8);
        }
        return c ^ 0xFFFFFFFFu;
    }
}
