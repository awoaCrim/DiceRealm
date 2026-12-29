using System.Net;
using System.Text.RegularExpressions;

namespace DiceRealm.Tests;

internal static class WorkbenchTests
{
    public static async Task Hosting()
    {
        await using var host = await Host.Start();
        var page = await host.Http.GetAsync("/workbench/");
        Check.Equal(HttpStatusCode.OK,page.StatusCode);
        Check.Equal("text/html",page.Content.Headers.ContentType!.MediaType);
        Check.True(page.Headers.GetValues("Content-Security-Policy").Single().Contains("frame-ancestors 'none'"));
        Check.Equal("no-referrer",page.Headers.GetValues("Referrer-Policy").Single());
        Check.Equal("no-cache",page.Headers.CacheControl!.ToString());
        var html = await page.Content.ReadAsStringAsync();
        Check.True(html.Contains("type=\"module\""));
        foreach (Match match in Regex.Matches(html,"(?:src|href)=\"(\\./[^\"]+\\.(?:js|css))\""))
        {
            var asset = await host.Http.GetAsync("/workbench/" + match.Groups[1].Value[2..]);
            Check.Equal(HttpStatusCode.OK,asset.StatusCode);
            Check.True((await asset.Content.ReadAsByteArrayAsync()).Length > 20);
        }
        var plain = await host.Http.GetAsync("/workbench"); Check.Equal(HttpStatusCode.OK,plain.StatusCode);
        // Unchanged files come back as 304 against the content hash.
        var script = await host.Http.GetAsync("/play/src/play/main.js");
        var again = new HttpRequestMessage(HttpMethod.Get, "/play/src/play/main.js");
        again.Headers.IfNoneMatch.Add(script.Headers.ETag!);
        Check.Equal(HttpStatusCode.NotModified, (await host.Http.SendAsync(again)).StatusCode);
        Check.True(plain.RequestMessage!.RequestUri!.AbsolutePath.EndsWith("/workbench/"));
        foreach (var (path, mime) in new[] { ("fonts/Geist-Variable.woff2", "font/woff2"), ("fonts/han-serif-1.woff2", "font/woff2") })
        {
            var asset = await host.Http.GetAsync("/workbench/" + path);
            Check.Equal(HttpStatusCode.OK, asset.StatusCode);
            Check.Equal(mime, asset.Content.Headers.ContentType!.MediaType);
            Check.True((await asset.Content.ReadAsByteArrayAsync()).Length > 20);
        }
        foreach (var path in new[] { "session.json", "appsettings.json", "package.json", "tests/client.test.js", ".local/secrets/provider.json", "missing.js", "data/map.png", "assets/game/missing.jpg" })
            Check.Equal(HttpStatusCode.NotFound,(await host.Http.GetAsync("/workbench/"+path)).StatusCode);
        // The player page is the same embedded frontend under its own default page and the same headers.
        var play = await host.Http.GetAsync("/play/");
        Check.Equal(HttpStatusCode.OK,play.StatusCode);
        Check.True(play.Headers.GetValues("Content-Security-Policy").Single().Contains("frame-ancestors 'none'"));
        var playHtml = await play.Content.ReadAsStringAsync();
        // The page names every module it will import, under an address of this build that browsers may keep for good.
        var modules = Regex.Matches(playHtml, "rel=\"modulepreload\" href=\"(\\./~[0-9a-f]{12}/[^\"]+)\"").Select(m => m.Groups[1].Value).ToArray();
        Check.True(modules.Length > 50 && modules.Distinct().Count() == modules.Length && modules.Any(m => m.EndsWith("/src/story-dialogue.js")));
        Check.True((await host.Http.GetAsync("/play/" + modules[0][2..])).Headers.CacheControl!.ToString().Contains("immutable"));
        var stale = await host.Http.GetAsync("/play/~000000000000/src/play/main.js");
        Check.Equal(HttpStatusCode.OK, stale.StatusCode); Check.Equal("no-cache", stale.Headers.CacheControl!.ToString());
        Check.True(playHtml.Contains("src/play/main.js"));
        foreach (Match match in Regex.Matches(playHtml,"(?:src|href)=\"(\\./[^\"]+\\.(?:js|css))\""))
            Check.Equal(HttpStatusCode.OK,(await host.Http.GetAsync("/play/" + match.Groups[1].Value[2..])).StatusCode);
        Check.True((await host.Http.GetAsync("/play")).RequestMessage!.RequestUri!.AbsolutePath.EndsWith("/play/"));
        Check.Equal(HttpStatusCode.NotFound,(await host.Http.GetAsync("/play/session.json")).StatusCode);
        // Serving a public UI must not grant access to its backing endpoints.
        Check.Equal(HttpStatusCode.Unauthorized,(await host.Http.GetAsync("/api/v1/campaigns/"+Guid.NewGuid()+"/resources")).StatusCode);
    }
}
