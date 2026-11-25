using System;
using System.Management.Automation;
using System.Text;

namespace PwrArchive;

/// <summary>
/// The switches Get-Content gains on a PwrArchive path. The engine keeps
/// -TotalCount and -ReadCount static, but -Raw, -Encoding, -Delimiter and
/// -AsByteStream belong to the provider that answers for the path: FileSystem
/// publishes them through its (internal, FileSystem-bound) reader parameters,
/// and this is the same offer for archive members. The engine binds values
/// onto the object the provider returned and exposes it on the provider
/// instance's DynamicParameters property before calling for a reader, which
/// is where ArchiveContentReader picks them up.
/// </summary>
/// <remarks>
/// -Encoding stays a string: the engine's string-to-Encoding transformation
/// and completion attributes are internal, so the name is mapped here instead
/// (the accepted names are the ones about_File_Encodings documents).
/// </remarks>
public sealed class ArchiveContentReaderDynamicParameters : IDynamicParameters
{
    private string? _delimiter;

    /// <summary>The switches are this object's own properties.</summary>
    public object GetDynamicParameters() => this;

    /// <summary>Read the member's whole text as one string.</summary>
    [Parameter]
    public SwitchParameter Raw { get; set; }

    /// <summary>Read the member's bytes without decoding them.</summary>
    [Parameter]
    public SwitchParameter AsByteStream { get; set; }

    /// <summary>Text delimiter between the returned pieces, instead of newlines.</summary>
    [Parameter]
    public string Delimiter
    {
        get => _delimiter ?? string.Empty;
        set
        {
            _delimiter = value;
            DelimiterSpecified = true;
        }
    }

    /// <summary>Whether Delimiter was actually bound (an unset string is empty either way).</summary>
    public bool DelimiterSpecified { get; private set; }

    /// <summary>
    /// Name of the text encoding to decode with (ascii, utf8, unicode, ...).
    /// Unset or empty means UTF-8, sniffing a byte order mark first.
    /// </summary>
    [Parameter]
    [ArgumentCompletions("\"ascii\",\"bigendianunicode\",\"bigendianutf32\",\"unicode\",\"utf7\",\"utf8\",\"utf8BOM\",\"utf8NoBOM\",\"utf32\"")]
    public string Encoding { get; set; } = string.Empty;

    /// <summary>
    /// The encoding to decode with, or null for the default (UTF-8 with BOM
    /// sniffing). An unknown name is refused the way a bad -Encoding is
    /// everywhere else: a parameter error, not the member left unread.
    /// </summary>
    internal Encoding? ResolvedEncoding()
    {
        if (string.IsNullOrEmpty(Encoding))
        {
            return null;
        }

        // The names are the ones Get-Content's own -Encoding accepts; utf8
        // without a qualifier is without BOM, as it has been since 6.0.
        switch (Encoding.ToLowerInvariant())
        {
            case "ascii":
                return new ASCIIEncoding();
            case "unicode": // utf-16 LE
                return new UnicodeEncoding(bigEndian: false, byteOrderMark: true);
            case "bigendianunicode":
                return new UnicodeEncoding(bigEndian: true, byteOrderMark: true);
            case "utf32": // utf-32 LE
                return new UTF32Encoding(bigEndian: false, byteOrderMark: true);
            case "bigendianutf32":
                return new UTF32Encoding(bigEndian: true, byteOrderMark: true);
            // utf7 resolves through the name table (utf-7): the UTF7Encoding
            // constructor carries SYSLIB0001, the lookup does not.
            case "utf7":
                return System.Text.Encoding.GetEncoding("utf-7");
            case "utf8":
            case "utf8nobom":
                return LenientUtf8(emitIdentifier: false);
            case "utf8bom":
                return LenientUtf8(emitIdentifier: true);
        }

        // Code pages and registered names ("utf-8", "windows-1252", "437").
        // Lenient where the name round-trips to utf-8, so a member that is
        // not clean UTF-8 still reads (with replacement characters).
        try
        {
            // System.Text qualified: the -Encoding property's name shadows the type in scope.
            Encoding byName = System.Text.Encoding.GetEncoding(Encoding);
            if (byName is UTF8Encoding)
            {
                return LenientUtf8(emitIdentifier: false);
            }

            return byName;
        }
        catch (ArgumentException)
        {
            throw new ArgumentException(
                $"Cannot bind argument to parameter 'Encoding' because the name '{Encoding}' is not a known encoding (see about_File_Encodings).");
        }
    }

    // Replacement characters for undecodable bytes: an archive member that is
    // not clean text should still list and skim, not throw mid-pipeline.
    private static UTF8Encoding LenientUtf8(bool emitIdentifier) =>
        new(encoderShouldEmitUTF8Identifier: emitIdentifier, throwOnInvalidBytes: false);
}
