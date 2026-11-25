using System;
using System.IO;

namespace PwrArchive;

/// <summary>
/// Wraps a member's stream with the chain that produced it: whoever reads the
/// member owns the file handle and the decompressing stream with it, and one
/// Dispose closes the lot. Reading the member of a container is always a
/// fresh open (the provider keeps nothing between pipelines), so the chain is
/// per stream, never per drive.
/// </summary>
internal sealed class OwnershipStream : Stream
{
    private readonly Stream _inner;
    private readonly IDisposable[] _owned;

    public OwnershipStream(Stream inner, params IDisposable[] owned)
    {
        _inner = inner;
        _owned = owned;
    }

    public override bool CanRead => _inner.CanRead;
    public override bool CanSeek => _inner.CanSeek;
    public override bool CanWrite => false;
    public override long Length => _inner.Length;
    public override long Position { get => _inner.Position; set => _inner.Position = value; }

    public override void Flush() => _inner.Flush();

    public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

    public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);

    public override void SetLength(long value) => throw new NotSupportedException("PwrArchive reads archives; it does not write them.");

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException("PwrArchive reads archives; it does not write them.");

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (IDisposable owned in _owned)
            {
                try { owned.Dispose(); }
                catch (IOException) { /* closing must not throw over a closed archive */ }
            }
        }

        base.Dispose(disposing);
    }
}
