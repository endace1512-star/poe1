using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Poe1.Infrastructure;
using Poe1.Leveling;

namespace Poe1.Tests;

public class LevelingDataUpdaterTests
{
    private const string OldLeveling = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string NewLeveling = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string OldUi = "cccccccccccccccccccccccccccccccccccccccc";
    private const string NewUi = "dddddddddddddddddddddddddddddddddddddddd";

    /// <summary>Answers like api.github.com / raw.githubusercontent.com for two tiny fake repos.</summary>
    private sealed class FakeGitHub : HttpMessageHandler
    {
        public string LevelingHead = NewLeveling;
        public string UiHead = NewUi;
        public bool FailImages;
        public readonly Dictionary<string, byte[]> Images = new();
        public readonly List<string> Requests = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = Uri.UnescapeDataString(request.RequestUri!.AbsoluteUri);
            Requests.Add(url);
            HttpResponseMessage Json(object o) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(o)) };
            HttpResponseMessage Bytes(byte[] b) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(b) };

            if (url.EndsWith("/exile-leveling/commits/HEAD")) return Task.FromResult(Json(new { sha = LevelingHead, commit = new { committer = new { date = "2026-12-01T00:00:00Z" } } }));
            if (url.EndsWith("/Exile-UI/commits/HEAD")) return Task.FromResult(Json(new { sha = UiHead, commit = new { committer = new { date = "2026-12-02T00:00:00Z" } } }));
            if (url.Contains("/exile-leveling/git/trees/"))
            {
                var files = LevelingDataUpdater.JsonFiles.Select(f => $"common/data/json/{f}.json")
                    .Concat(new[] { "common/data/routes/act-10.txt", "common/data/routes/act-2.txt", "common/data/routes/act-1.txt", "web/src/x.ts" });
                return Task.FromResult(Json(new { tree = files.Select(p => new { path = p, type = "blob", sha = "0" }) }));
            }
            if (url.Contains("/Exile-UI/git/trees/"))
                return Task.FromResult(Json(new { tree = Images.Select(kv => new { path = "img/GUI/act-decoder/zones/" + kv.Key, type = "blob", sha = LevelingDataUpdater.BlobSha(kv.Value) }) }));
            if (url.Contains("raw.githubusercontent.com/HeartofPhos/exile-leveling/" + NewLeveling))
                return Task.FromResult(Bytes(url.EndsWith(".json") ? "{\"new\":true}"u8.ToArray() : Encoding.UTF8.GetBytes("route " + url[^10..])));
            if (url.Contains("raw.githubusercontent.com/Lailloken/Exile-UI/" + NewUi + "/img/GUI/act-decoder/zones/"))
            {
                if (FailImages) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
                return Task.FromResult(Bytes(Images[url[(url.LastIndexOf('/') + 1)..]]));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static (LevelingDataUpdater Updater, WebFiles Files, FakeGitHub GitHub) Setup()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        var bundled = Path.Combine(root, "bundled");
        Directory.CreateDirectory(Path.Combine(bundled, "leveling-data", "json"));
        Directory.CreateDirectory(Path.Combine(bundled, "layouts"));
        File.WriteAllText(Path.Combine(bundled, "leveling-data", "version.json"), JsonSerializer.Serialize(new LevelingDataVersion(
            new SourceVersion("HeartofPhos/exile-leveling", OldLeveling, "2026-11-01T00:00:00Z"),
            new SourceVersion("Lailloken/Exile-UI", OldUi, "2026-11-01T00:00:00Z"), null, new() { "act-1.txt" }), new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        File.WriteAllText(Path.Combine(bundled, "leveling-data", "json", "areas.json"), "{\"old\":true}");

        var gh = new FakeGitHub();
        for (var i = 0; i < 60; i++)
        {
            var bytes = Encoding.UTF8.GetBytes($"image {i}");
            gh.Images[$"1_1_{i} 1.jpg"] = bytes;
            File.WriteAllBytes(Path.Combine(bundled, "layouts", $"1_1_{i} 1.jpg"), bytes);
        }
        gh.Images["1_1_5 1.jpg"] = "changed upstream"u8.ToArray();
        gh.Images["9_9_9 1.jpg"] = "new zone"u8.ToArray();
        gh.Images["explanation.jpg"] = "legend"u8.ToArray();

        var files = new WebFiles(new PhysicalFileProvider(bundled), new AppPaths(Path.Combine(root, "data")));
        var updater = new LevelingDataUpdater(new HttpClient(gh), files, new EventHub(), NullLogger<LevelingDataUpdater>.Instance);
        return (updater, files, gh);
    }

    private static string Read(WebFiles files, string path)
    {
        using var s = files.Served.GetFileInfo(path).CreateReadStream();
        return new StreamReader(s).ReadToEnd();
    }

    [Fact]
    public void Blob_sha_matches_git()
    {
        // `echo hello | git hash-object --stdin`
        Assert.Equal("ce013625030ba8dba906f756967f9e9ca394464a", LevelingDataUpdater.BlobSha("hello\n"u8.ToArray()));
    }

    [Fact]
    public async Task Downloads_new_data_and_only_changed_images()
    {
        var (updater, files, gh) = Setup();
        var result = await updater.UpdateAsync(CancellationToken.None);

        Assert.True(result.Changed);
        var status = updater.Status();
        Assert.True(status.IsUpdated);
        Assert.Equal(NewLeveling, status.Current.ExileLeveling.Commit);
        Assert.Equal(NewUi, status.Current.ExileUi.Commit);
        Assert.Equal(new[] { "act-1.txt", "act-2.txt", "act-10.txt" }, status.Current.Routes);
        Assert.Equal("{\"new\":true}", Read(files, "leveling-data/json/areas.json"));
        Assert.Equal("changed upstream", Read(files, "layouts/1_1_5 1.jpg"));
        Assert.Equal("image 7", Read(files, "layouts/1_1_7 1.jpg")); // unchanged: still the bundled copy
        // Two changed images + legend; the 59 unchanged ones are not downloaded.
        Assert.Equal(3, gh.Requests.Count(r => r.Contains("/act-decoder/zones/")));
        var index = JsonSerializer.Deserialize<List<string>>(Read(files, "layouts/index.json"))!;
        Assert.Contains("9_9_9 1", index);
        Assert.DoesNotContain("explanation", index);

        var again = await updater.UpdateAsync(CancellationToken.None);
        Assert.False(again.Changed);

        updater.Reset();
        Assert.False(updater.Status().IsUpdated);
        Assert.Equal("{\"old\":true}", Read(files, "leveling-data/json/areas.json"));
    }

    [Fact]
    public async Task A_failed_download_changes_nothing()
    {
        var (updater, files, gh) = Setup();
        gh.FailImages = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => updater.UpdateAsync(CancellationToken.None));

        var status = updater.Status();
        Assert.False(status.IsUpdated);
        Assert.Equal(OldLeveling, status.Current.ExileLeveling.Commit);
        Assert.NotNull(status.LastError);
        Assert.Equal("{\"old\":true}", Read(files, "leveling-data/json/areas.json"));
        Assert.Equal("image 5", Read(files, "layouts/1_1_5 1.jpg"));
        Assert.Empty(Directory.GetDirectories(files.OverrideDir, ".staging-*"));
    }
}
