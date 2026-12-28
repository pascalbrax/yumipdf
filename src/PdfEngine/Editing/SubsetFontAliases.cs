using System.IO.Compression;
using System.Text;

namespace PdfEngine.Editing;

/// <summary>
/// Works around a PDFium limitation that ruins text when a page's content is regenerated (<c>FPDFPage_GenerateContent</c>,
/// i.e. any edit of the page's text). PDFium looks up the font of each line it writes by <em>name and type</em>, with the
/// subset tag removed: "HJPBBY+Calibri" and "JMJSMK+Calibri" are both "Calibri" to it, so every line in the second font is
/// written with the first one. Two subsets give different codes to the same letters, and the lines come out unreadable -
/// also those nobody touched. macOS (Quartz) writes many such files: one subset per style run, codes handed out in order of use.
/// </summary>
/// <remarks>
/// The tag is only recognised with its "+". In the in-memory copy PDFium reads, that one byte becomes <see cref="Marker"/> for
/// the fonts that would be confused, so their names stay different; the length does not change, so no offset in the file does.
/// <see cref="Restore"/> puts the "+" back in whatever is saved: the marker never reaches a file.
/// </remarks>
internal static class SubsetFontAliases
{
    /// <summary>Stands in for the "+" of a subset tag. A regular character of PDF names, that no producer uses after six capitals.</summary>
    internal const byte Marker = (byte)'~';

    private const int TagLength = 6;
    private const int MaxObjectStreamBytes = 64 * 1024 * 1024;

    private static ReadOnlySpan<byte> BaseFontKey => "/BaseFont"u8;
    private static ReadOnlySpan<byte> ObjectStreamType => "/ObjStm"u8;
    private static ReadOnlySpan<byte> StreamKeyword => "stream"u8;

    /// <summary>
    /// <paramref name="data"/> with the confusable subset fonts renamed - a copy, or <paramref name="data"/> itself when there are
    /// none (<paramref name="changed"/> false). Sees only fonts described in plain objects, not in compressed object streams.
    /// </summary>
    public static byte[] Apply(byte[] data, out bool changed)
    {
        var fonts = new List<(int TagEnd, string FullName)>();
        CollectSubsetFonts(data, (byte)'+', fonts);
        var confusable = Confusable(fonts.Select(f => f.FullName));
        changed = confusable.Count > 0;
        if (!changed)
        {
            return data;
        }

        var copy = (byte[])data.Clone();
        foreach (var (tagEnd, fullName) in fonts)
        {
            if (confusable.Contains(fullName))
            {
                copy[tagEnd] = Marker;
            }
        }

        return copy;
    }

    /// <summary>Undoes <see cref="Apply"/>, in place, in a file PDFium has written.</summary>
    public static void Restore(Span<byte> data)
    {
        var fonts = new List<(int TagEnd, string FullName)>();
        CollectSubsetFonts(data, Marker, fonts);
        foreach (var (tagEnd, _) in fonts)
        {
            data[tagEnd] = (byte)'+';
        }
    }

    /// <summary>
    /// Whether fonts that would be confused are described inside compressed object streams, where <see cref="Apply"/> cannot reach
    /// them. (A file PDFium has re-saved has no object streams.) Always false for an encrypted file, whose streams cannot be read here.
    /// </summary>
    public static bool HasConfusableFontsInObjectStreams(byte[] data)
    {
        ReadOnlySpan<byte> file = data;
        if (file.IndexOf(ObjectStreamType) < 0)
        {
            return false;
        }

        var fonts = new List<(int TagEnd, string FullName)>();
        CollectSubsetFonts(file, (byte)'+', fonts);
        var inPlainObjects = fonts.Count;

        var position = 0;
        while (file[position..].IndexOf(ObjectStreamType) is var found and >= 0)
        {
            position += found + ObjectStreamType.Length;
            // The keyword follows the rest of the stream's dictionary, which is short.
            var window = file.Slice(position, Math.Min(2048, file.Length - position));
            var keyword = window.IndexOf(StreamKeyword);
            if (keyword < 0)
            {
                continue;
            }

            var start = position + keyword + StreamKeyword.Length;
            if (start < file.Length && file[start] == '\r')
            {
                start++;
            }

            if (start < file.Length && file[start] == '\n')
            {
                start++;
            }

            if (Inflate(data, start) is { } content)
            {
                CollectSubsetFonts(content, (byte)'+', fonts);
            }

            position = start;
        }

        return fonts.Count > inPlainObjects && Confusable(fonts.Select(f => f.FullName)).Count > 0;
    }

    /// <summary>A font name as a person knows it: without the subset tag ("ABCDEF+Calibri", or its renamed form).</summary>
    public static string WithoutTag(string fontName)
        => fontName.Length > TagLength + 1
            && fontName[TagLength] is '+' or (char)Marker
            && fontName.AsSpan(0, TagLength).IndexOfAnyExceptInRange('A', 'Z') < 0
                ? fontName[(TagLength + 1)..]
                : fontName;

    /// <summary>The full names that are the same once the tag is removed, but are not the same font.</summary>
    private static HashSet<string> Confusable(IEnumerable<string> fullNames)
        => fullNames.Distinct()
            .GroupBy(name => name[(TagLength + 1)..])
            .Where(group => group.Count() > 1)
            .SelectMany(group => group)
            .ToHashSet();

    /// <summary>Every "/BaseFont /ABCDEF<paramref name="separator"/>Name": where the separator is, and the whole name.</summary>
    private static void CollectSubsetFonts(ReadOnlySpan<byte> data, byte separator, List<(int TagEnd, string FullName)> result)
    {
        var position = 0;
        while (data[position..].IndexOf(BaseFontKey) is var found and >= 0)
        {
            position += found + BaseFontKey.Length;
            var name = position;
            while (name < data.Length && IsWhiteSpace(data[name]))
            {
                name++;
            }

            if (name >= data.Length || data[name] != '/')
            {
                continue;
            }

            name++;
            var tagEnd = name + TagLength;
            if (tagEnd + 1 >= data.Length || data[tagEnd] != separator
                || data.Slice(name, TagLength).IndexOfAnyExceptInRange((byte)'A', (byte)'Z') >= 0)
            {
                continue;
            }

            var end = tagEnd + 1;
            while (end < data.Length && !IsWhiteSpace(data[end]) && !IsDelimiter(data[end]))
            {
                end++;
            }

            if (end > tagEnd + 1)
            {
                result.Add((tagEnd, Encoding.Latin1.GetString(data[name..end])));
            }
        }
    }

    private static bool IsWhiteSpace(byte value) => value is 0 or 9 or 10 or 12 or 13 or 32;

    private static bool IsDelimiter(byte value)
        => value is (byte)'/' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'(' or (byte)')' or (byte)'{' or (byte)'}' or (byte)'%';

    private static byte[]? Inflate(byte[] data, int start)
    {
        try
        {
            using var source = new MemoryStream(data, start, data.Length - start, writable: false);
            using var inflater = new ZLibStream(source, CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while (output.Length < MaxObjectStreamBytes && (read = inflater.Read(buffer, 0, buffer.Length)) > 0)
            {
                output.Write(buffer, 0, read);
            }

            return output.ToArray();
        }
        catch (InvalidDataException)
        {
            return null; // Encrypted, damaged, or not Flate: nothing to be learnt from it.
        }
    }
}
