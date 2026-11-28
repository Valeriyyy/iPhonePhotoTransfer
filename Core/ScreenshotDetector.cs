namespace iPhonePhotoTransfer.Core;

/// <summary>
/// Recognises iPhone screenshots from their metadata. iOS writes the text "Screenshot" into the
/// photo's UserComment field, both as XMP (&lt;exif:UserComment&gt;Screenshot&lt;/…&gt;) and, in some
/// formats, as a binary EXIF UserComment ("ASCII\0\0\0Screenshot"). Camera photos never have it.
/// The metadata sits near the start of the file, so only the first few KB need to be read.
/// </summary>
public static class ScreenshotDetector
{
    /// <summary>How much of the file to read. The marker is about 1 KB in; this leaves plenty of room.</summary>
    public const int HeaderBytes = 64 * 1024;

    private static readonly byte[] Marker = "Screenshot"u8.ToArray();
    private static readonly byte[] XmpField = "UserComment"u8.ToArray();
    private static readonly byte[] ExifAsciiPrefix = "ASCII\0\0\0"u8.ToArray();

    private static readonly HashSet<string> ImageExt = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".heic", ".jpg", ".jpeg" };

    /// <summary>Only still images can be screenshots; skip the metadata read for everything else.</summary>
    public static bool CanBeScreenshot(string fileName) => ImageExt.Contains(Path.GetExtension(fileName));

    public static bool IsScreenshot(ReadOnlySpan<byte> header)
    {
        int offset = 0;
        while (true)
        {
            int i = header[offset..].IndexOf(Marker);
            if (i < 0) return false;
            int at = offset + i;

            // Binary EXIF: the UserComment value starts with the 8-byte "ASCII\0\0\0" character-code prefix.
            if (at >= ExifAsciiPrefix.Length && header[(at - ExifAsciiPrefix.Length)..at].SequenceEqual(ExifAsciiPrefix))
                return true;

            // XMP: "…UserComment>" (possibly with rdf:Alt/rdf:li wrappers) shortly before the marker.
            int windowStart = Math.Max(0, at - 160);
            if (header[windowStart..at].IndexOf(XmpField) >= 0)
                return true;

            offset = at + Marker.Length;
        }
    }
}
