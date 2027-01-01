using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DiceRealm.Server.Api;

// The host web UI (/workbench/) and the player page (/play/) are one frontend, packaged with the API for
// same-origin auth; both paths serve the same embedded files and differ only in their default page.
// Only embedded public assets can be served; never expose data directories or arbitrary files.
internal static partial class WorkbenchHost
{
    private const string Prefix = "DiceRealm.Workbench.";
    private static readonly Dictionary<string, string> ArtKinds = new()
    {
        ["class"] = "Classes", ["species"] = "Species", ["background"] = "Backgrounds", ["ability"] = "Abilities",
        ["spell"] = "Spells", ["equipment"] = "Equipment", ["slot"] = "Slots", ["interface"] = "Interface", ["action"] = "Actions"
    };
    // Of the pages' content: the same for every server built from the same files.
    public static string Version { get; private set; } = "";
    public static void MapWorkbench(this WebApplication app)
    {
        var assembly = typeof(WorkbenchHost).Assembly;
        var names = assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        // Embedded files never change while the server runs. The pages name them under ~{content version}/, so a browser (or a
        // proxy in front) keeps them for good, and a new build is a new address: old and new modules never mix. Asked for by
        // their plain path they are revalidated by content hash.
        var tags = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        string Tag(string name)
        {
            return tags.GetOrAdd(name, n =>
            {
                using var stream = assembly.GetManifestResourceStream(n)!;
                return "\"" + Convert.ToHexStringLower(SHA256.HashData(stream))[..32] + "\"";
            });
        }
        string version = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(names.Order(StringComparer.Ordinal).Select(n => n + Tag(n))))))[..12];
        Version = version;
        var pages = new ConcurrentDictionary<string, (byte[] Html, string Tag)>(StringComparer.Ordinal);
        (byte[] Html, string Tag) Page(string page) => pages.GetOrAdd(page, p =>
        {
            string html = Text(p);
            // Every module the page will import is named up front: found one import at a time, each level costs a round trip.
            var modules = new List<string>();
            foreach (Match script in ModuleScript().Matches(html)) Walk(script.Groups[1].Value);
            void Walk(string path)
            {
                if (modules.Contains(path) || !names.Contains(Prefix + path.Replace('/', '.'))) return;
                modules.Add(path);
                foreach (Match import in Import().Matches(Text(path))) Walk(new Uri(new Uri("http://page/" + path), import.Groups[1].Value).AbsolutePath[1..]);
            }
            html = html.Replace("</head>", string.Concat(modules.Select(m => $"<link rel=\"modulepreload\" href=\"./{m}\">\n")) + "</head>", StringComparison.Ordinal);
            byte[] bytes = Encoding.UTF8.GetBytes(html.Replace("=\"./", $"=\"./~{version}/", StringComparison.Ordinal));
            return (bytes, "\"" + Convert.ToHexStringLower(SHA256.HashData(bytes))[..32] + "\"");
        });
        string Text(string path) { using var reader = new StreamReader(assembly.GetManifestResourceStream(Prefix + path.Replace('/', '.'))!); return reader.ReadToEnd(); }
        // Development only: serve the pages from the source folder so edits show without a rebuild.
        string? live = app.Configuration["Workbench:Directory"];
        app.MapGet("/", () => Results.Redirect("/play/"));
        // Icons for classes, species, spells and equipment come from a local art folder that is not part of the repository.
        string? art = app.Configuration["Art:Directory"];
        // What exists, so a page only asks for icons that are there.
        app.MapGet("/art/index.json", () => Results.Json(ArtKinds.ToDictionary(kind => kind.Key, kind =>
            art is not null && Directory.Exists(Path.Combine(art, kind.Value))
                ? Directory.EnumerateFiles(Path.Combine(art, kind.Value), "*.png").Select(Path.GetFileNameWithoutExtension).Order().ToArray() : [])));
        app.MapGet("/art/{kind}/{name}.png", (string kind, string name) =>
        {
            if (art is null || !ArtKinds.TryGetValue(kind, out var folder) || name.Length > 80 || name.Any(c => c is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-'))) return Results.NotFound();
            string path = Path.Combine(art, folder, name + ".png");
            return File.Exists(path) ? Results.File(path, "image/png", lastModified: File.GetLastWriteTimeUtc(path)) : Results.NotFound();
        }).AddEndpointFilter(async (context, next) =>
        {
            // Local art can be replaced at any time: browsers keep it but ask again (304 while unchanged).
            context.HttpContext.Response.Headers.CacheControl = "no-cache";
            return await next(context);
        });
        foreach (var (root, page) in new[] { ("/workbench/", "index.html"), ("/play/", "play.html") })
        app.MapGet(root + "{**file}", (string? file, HttpContext context) =>
        {
            if (string.IsNullOrEmpty(file) && !context.Request.Path.Value!.EndsWith('/')) return Results.Redirect(root);
            var path = string.IsNullOrEmpty(file) ? page : file;
            // A page left open over an update still asks under its old version: it gets today's file, not to be kept.
            bool current = path.StartsWith("~" + version + "/", StringComparison.Ordinal);
            if (path.StartsWith('~') && path.IndexOf('/') is > 0 and var at) path = path[(at + 1)..];
            if (path.Contains("..", StringComparison.Ordinal) || path.Contains('\\') || path.StartsWith('/')) return Results.NotFound();
            var mime = Path.GetExtension(path) switch
            {
                ".html" => "text/html; charset=utf-8", ".js" => "text/javascript; charset=utf-8", ".css" => "text/css; charset=utf-8",
                ".woff2" => "font/woff2", ".txt" => "text/plain; charset=utf-8", ".json" => "application/json; charset=utf-8",
                ".png" => "image/png", ".jpg" => "image/jpeg", ".ogg" => "audio/ogg", ".m4a" => "audio/mp4", _ => null
            };
            var name = Prefix + path.Replace('/', '.');
            string? disk = live is null ? null : Path.Combine(live, path);
            if (mime is null || (disk is null ? !names.Contains(name) : !File.Exists(disk))) return Results.NotFound();
            var opened = disk is null && path == page ? Page(page) : default;
            if (disk is null)
            {
                string tag = opened.Tag ?? Tag(name);
                context.Response.Headers.ETag = tag;
                context.Response.Headers.CacheControl = current ? "public, max-age=31536000, immutable" : mime.StartsWith("font/", StringComparison.Ordinal) ? "public, max-age=86400" : "no-cache";
                if (context.Request.Headers.IfNoneMatch.ToString() == tag) return Results.StatusCode(StatusCodes.Status304NotModified);
            }
            else context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data: blob:; connect-src 'self'; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["X-Frame-Options"] = "DENY";
            if (opened.Html is { } html) return Results.Bytes(html, mime);
            return Results.Stream(disk is null ? assembly.GetManifestResourceStream(name)! : File.OpenRead(disk), mime);
        });
    }
    [GeneratedRegex("<script type=\"module\" src=\"\\./([^\"]+)\"")] private static partial Regex ModuleScript();
    [GeneratedRegex(@"(?:\bfrom|^\s*import)\s*['""](\.[^'""]+)['""]", RegexOptions.Multiline)] private static partial Regex Import();
}
