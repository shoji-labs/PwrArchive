using System;
using System.Collections.Generic;
using System.IO;
using System.Management.Automation.Provider;
using System.Text;

namespace PwrArchive;

/// <summary>
/// The content of one archive member as the engine's content reader: lines
/// (or -Delimiter pieces, or the whole text, or the raw bytes), read forward,
/// seeked by re-opening. Get-Content and the engine's cross-provider copy
/// come through here.
/// </summary>
/// <remarks>
/// <para>
/// The engine's content channel is pieces handed to Read, so this is where
/// the format's own shape shows: a member is read through a decompressing
/// stream, and seeking backwards means starting the member again (the
/// containers seek forward at worst, and a gzip member's start is re-inflated
/// from the archive's beginning).
/// </para>
/// <para>
/// The -Raw/-Encoding/-Delimiter/-AsByteStream switches are the provider's
/// own (see ArchiveContentReaderDynamicParameters); unasked, text decodes as
/// UTF-8 with replacement for undecodable bytes, after a byte order mark if
/// one is there: a member that is not text should still skim, not throw.
/// </para>
/// </remarks>
internal sealed class ArchiveContentReader : IContentReader
{
    private static readonly UTF8Encoding s_defaultText = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    private readonly string _archivePath;
    private readonly ArchiveMember _member;
    private readonly Encoding? _encoding;
    private readonly string? _delimiter;
    private readonly bool _raw;
    private readonly bool _byteStream;
    private IArchiveContainer? _container;
    private Stream? _stream;
    private StreamReader? _reader;
    private bool _wholeReadReturned;

    public ArchiveContentReader(string archivePath, ArchiveMember member, ArchiveContentReaderDynamicParameters? options)
    {
        _archivePath = archivePath;
        _member = member;
        if (options is null)
        {
            return;
        }

        _raw = options.Raw.IsPresent;
        _byteStream = options.AsByteStream.IsPresent;
        _delimiter = options.DelimiterSpecified ? options.Delimiter : null;
        _encoding = options.ResolvedEncoding();

        if (_raw && _byteStream)
        {
            throw new ArgumentException("The Raw and AsByteStream parameters cannot be used together.");
        }

        if (_delimiter is not null && (_raw || _byteStream))
        {
            throw new ArgumentException("The Delimiter parameter cannot be used with Raw or AsByteStream.");
        }
    }

    /// <summary>
    /// Up to readCount pieces from where the reader stands: lines, or
    /// delimiter-terminated pieces, or the whole thing as one piece; an empty
    /// list once the member is read through.
    /// </summary>
    public System.Collections.IList Read(long readCount)
    {
        if (_wholeReadReturned)
        {
            return new List<object>();
        }

        if (_byteStream)
        {
            _wholeReadReturned = true;
            return new List<object> { ReadAllBytes() };
        }

        if (_raw)
        {
            _wholeReadReturned = true;
            string text = OpenReader().ReadToEnd();
            // An empty member yields nothing, the way the FileSystem reader does.
            return text.Length == 0 ? new List<object>() : new List<object> { text };
        }

        StreamReader reader = OpenReader();
        var pieces = new List<object>();
        for (long taken = 0; taken < readCount; taken++)
        {
            string? piece = _delimiter is null ? reader.ReadLine() : ReadUntil(reader, _delimiter);
            if (piece is null)
            {
                break;
            }

            pieces.Add(piece);
        }

        return pieces;
    }

    public void Seek(long offset, SeekOrigin origin)
    {
        // Position is always recomputed from the member's start: forward
        // skipping on a fresh stream when the stream itself cannot seek
        // (a member under gzip), a native seek when it can (a stored or
        // deflated zip entry over a seekable file).
        long target = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => (Position() ?? throw new NotSupportedException(
                "This member's stream cannot seek, so there is no current position to seek from.")) + offset,
            SeekOrigin.End => _member.Length > 0
                ? _member.Length + offset
                : throw new NotSupportedException("This member does not report its size, so there is no end to seek from."),
            _ => throw new ArgumentOutOfRangeException(nameof(origin)),
        };

        if (target < 0)
        {
            throw new IOException("Seeking before the start of the member.");
        }

        CloseStream();
        SkipTo(target);
        _wholeReadReturned = false;
    }

    /// <summary>Seek to an absolute position (the shape Get-Content uses for -Tail's rewind).</summary>
    public void Seek(long offset) => Seek(offset, SeekOrigin.Begin);

    public void Close() => CloseStream();

    public void Dispose() => CloseStream();

    private Stream OpenStream()
    {
        if (_stream is null)
        {
            _container = ArchiveProbe.Open(_archivePath);
            _stream = _container.OpenMember(_member);
        }

        return _stream;
    }

    private StreamReader OpenReader()
    {
        if (_reader is null)
        {
            // An explicit -Encoding answers for the member as asked (no BOM
            // sniffing overriding it); the default sniffs, and decodes UTF-8.
            _reader = new StreamReader(OpenStream(), _encoding ?? s_defaultText, detectEncodingFromByteOrderMarks: _encoding is null);
        }

        return _reader;
    }

    private byte[] ReadAllBytes()
    {
        using var all = new MemoryStream();
        OpenStream().CopyTo(all);
        return all.ToArray();
    }

    // One piece ends after the delimiter, which the piece keeps: the
    // FileSystem reader's -Delimiter semantics. Chars, not bytes, because
    // the delimiter is text the caller typed in the console's language.
    private static string? ReadUntil(StreamReader reader, string delimiter)
    {
        var piece = new StringBuilder();
        int current;
        while ((current = reader.Read()) >= 0)
        {
            piece.Append((char)current);
            if (EndsWith(piece, delimiter))
            {
                return piece.ToString();
            }
        }

        return piece.Length > 0 ? piece.ToString() : null;
    }

    private static bool EndsWith(StringBuilder text, string delimiter)
    {
        if (text.Length < delimiter.Length)
        {
            return false;
        }

        int offset = text.Length - delimiter.Length;
        for (int i = 0; i < delimiter.Length; i++)
        {
            if (text[offset + i] != delimiter[i])
            {
                return false;
            }
        }

        return true;
    }

    private long? Position() => _stream?.CanSeek == true ? _stream.Position : null;

    private void SkipTo(long target)
    {
        Stream stream = OpenStream();
        if (stream.CanSeek)
        {
            stream.Seek(target, SeekOrigin.Begin);
            _reader?.DiscardBufferedData();
            return;
        }

        // Forward-only stream: read and throw away. (A fresh reader met the
        // skip, so nothing the reader buffered is double-counted.)
        Span<byte> throwaway = stackalloc byte[8192];
        while (target > 0)
        {
            int chunk = (int)Math.Min(target, throwaway.Length);
            int read = stream.Read(throwaway[..chunk]);
            if (read <= 0)
            {
                break; // seeking past the end leaves the reader at it
            }

            target -= read;
        }

        _reader?.DiscardBufferedData();
    }

    private void CloseStream()
    {
        _reader?.Dispose();
        _stream?.Dispose();   // the member stream owns the container's chain
        _container?.Dispose();
        _reader = null;
        _stream = null;
        _container = null;
    }
}
