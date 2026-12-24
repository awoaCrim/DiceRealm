using SkiaSharp;

namespace DiceRealm.Server.Infrastructure;

// What players download for maps and scene pictures: a WebP of the stored PNG, made once beside
// it on first request. The PNG stays the record; the copy is a cache that can be deleted.
public static class WebpCopies
{
    public static string For(string png)
    {
        string path = Path.ChangeExtension(png, ".webp");
        if (File.Exists(path)) return path;
        using var bitmap = SKBitmap.Decode(png) ?? throw new InvalidDataException("Stored PNG decode failed.");
        using var data = bitmap.Encode(SKEncodedImageFormat.Webp, 82) ?? throw new InvalidDataException("WebP encode failed.");
        JsonFiles.WriteBytes(path, data.ToArray());
        return path;
    }
}
