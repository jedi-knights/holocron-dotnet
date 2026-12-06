namespace Holocron.Sdk.Tests;

using System.IO;

/// <summary>
/// Duplex byte buffer simulating the broker side of a TCP connection.
/// Tests preload responses into <see cref="_inbound"/>; bytes the client writes land in <see cref="Outbound"/>.
/// </summary>
internal sealed class Pipe : Stream
{
    private readonly MemoryStream _inbound;
    public readonly MemoryStream Outbound = new();
    public bool Closed { get; private set; }

    public Pipe() : this([]) { }
    public Pipe(byte[] inbound) { _inbound = new MemoryStream(inbound); }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => _inbound.Read(buffer, offset, count);
    public override void Write(byte[] buffer, int offset, int count) => Outbound.Write(buffer, offset, count);
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        Closed = true;
        base.Dispose(disposing);
    }
}
