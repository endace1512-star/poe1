using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.FileProviders;
using Poe1.Infrastructure;

namespace Poe1.Leveling;

public sealed record SourceVersion(string Repo, string Commit, string Date);

public sealed record LevelingDataVersion(SourceVersion ExileLeveling, SourceVersion ExileUi, string? UpdatedAt, List<string> Routes);

public sealed record LevelingDataStatus(LevelingDataVersion Current, bool IsUpdated, bool Running, string? LastError);

public sealed record LevelingUpdateResult(bool Changed, string Message);

/// <summary>The web UI's files: bundled in the exe, with downloaded leveling data layered on top.</summary>
public sealed class WebFiles
{
    public IFileProvider Bundled { get; }
    /// <summary>Downloaded files, mirroring the web root (leveling-data/…, layouts/…). Served before the bundled copy.</summary>
    public string OverrideDir { get; }
    public IFileProvider Served { get; }

    public WebFiles(IFileProvider bundled, AppPaths paths)
    {
        Bundled = bundled;
        OverrideDir = Path.Combine(paths.DataDir, "web-override");
        Directory.CreateDirectory(OverrideDir);
        Served = new CompositeFileProvider(new PhysicalFileProvider(OverrideDir), bundled);
    }
}

/// <summary>
/// Downloads the newest leveling route/quest/gem data (github.com/HeartofPhos/exile-leveling) and zone layout
/// images (github.com/Lailloken/Exile-UI) into the data folder, so a new league's changes arrive without a new exe.
/// Uses 4 GitHub API calls per update (the unauthenticated limit is 60 per hour); only changed images are downloaded.
/// Nothing is replaced unless both downloads succeed.
/// </summary>
public sealed class LevelingDataUpdater
{
    public const string ExileLevelingRepo = "HeartofPhos/exile-leveling";
    public const string ExileUiRepo = "Lailloken/Exile-UI";
    private const string JsonDir = "common/data/json/";
    private const string RoutesDir = "common/data/routes/";
    private const string ZonesDir = "img/GUI/act-decoder/zones/";

    public static readonly string[] JsonFiles =
    {
        "areas", "awakened-gem-lookup", "characters", "gem-colours", "gems", "kill-waypoints", "quests", "vaal-gem-lookup",
    };

    private readonly HttpClient _http;
    private readonly WebFiles _files;
    private readonly EventHub _events;
    private readonly ILogger<LevelingDataUpdater> _log;
    private readonly SemaphoreSlim _running = new(1, 1);
    private readonly string _api;
    private readonly string _raw;
    private string? _lastError;

    public LevelingDataUpdater(HttpClient http, WebFiles files, EventHub events, ILogger<LevelingDataUpdater> log)
    {
        _http = http;
        _files = files;
        _events = events;
        _log = log;
        // Overridable for tests (a local stand-in for GitHub).
        _api = (Environment.GetEnvironmentVariable("POE1_GITHUB_API") ?? "https://api.github.com").TrimEnd('/');
        _raw = (Environment.GetEnvironmentVariable("POE1_GITHUB_RAW") ?? "https://raw.githubusercontent.com").TrimEnd('/');
    }

    private string LevelingDir => Path.Combine(_files.OverrideDir, "leveling-data");
    private string LayoutsDir => Path.Combine(_files.OverrideDir, "layouts");

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public LevelingDataVersion CurrentVersion()
    {
        var file = _files.Served.GetFileInfo("leveling-data/version.json");
        if (!file.Exists) throw new InvalidOperationException("Thiếu leveling-data/version.json (web UI chưa được build?).");
        using var s = file.CreateReadStream();
        return JsonSerializer.Deserialize<LevelingDataVersion>(s, Json)!;
    }

    public LevelingDataStatus Status() =>
        new(CurrentVersion(), File.Exists(Path.Combine(LevelingDir, "version.json")), _running.CurrentCount == 0, _lastError);

    public void Reset()
    {
        if (Directory.Exists(LevelingDir)) Directory.Delete(LevelingDir, recursive: true);
        if (Directory.Exists(LayoutsDir)) Directory.Delete(LayoutsDir, recursive: true);
        _lastError = null;
    }

    public async Task<LevelingUpdateResult> UpdateAsync(CancellationToken ct)
    {
        if (!await _running.WaitAsync(0, ct)) throw new InvalidOperationException("Đang cập nhật rồi.");
        var staging = Path.Combine(_files.OverrideDir, $".staging-{Guid.NewGuid():N}");
        try
        {
            var current = CurrentVersion();
            Report("Đang kiểm tra bản mới trên GitHub…");
            var leveling = await LatestCommitAsync(ExileLevelingRepo, ct);
            var exileUi = await LatestCommitAsync(ExileUiRepo, ct);
            if (leveling.Commit == current.ExileLeveling.Commit && exileUi.Commit == current.ExileUi.Commit)
            {
                _lastError = null;
                return new LevelingUpdateResult(false, "Dữ liệu leveling đã là bản mới nhất.");
            }

            Directory.CreateDirectory(staging);
            var routes = current.Routes;
            if (leveling.Commit != current.ExileLeveling.Commit)
                routes = await DownloadLevelingAsync(leveling, Path.Combine(staging, "leveling-data"), ct);
            var changedImages = exileUi.Commit != current.ExileUi.Commit
                ? await DownloadLayoutsAsync(exileUi, Path.Combine(staging, "layouts"), ct)
                : 0;

            // Both downloads succeeded: apply.
            Report("Đang áp dụng…");
            var stagedLeveling = Path.Combine(staging, "leveling-data");
            if (Directory.Exists(stagedLeveling))
            {
                if (Directory.Exists(LevelingDir)) Directory.Delete(LevelingDir, true);
                Directory.Move(stagedLeveling, LevelingDir);
            }
            // Only layouts changed: the route files keep coming from the earlier download or the bundled copy
            // (the file provider falls back per file); only version.json is written below.
            Directory.CreateDirectory(LevelingDir);
            var stagedLayouts = Path.Combine(staging, "layouts");
            if (Directory.Exists(stagedLayouts))
            {
                Directory.CreateDirectory(LayoutsDir);
                foreach (var f in Directory.GetFiles(stagedLayouts))
                    File.Move(f, Path.Combine(LayoutsDir, Path.GetFileName(f)), overwrite: true);
            }

            var version = new LevelingDataVersion(leveling, exileUi, DateTimeOffset.UtcNow.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"), routes);
            await File.WriteAllTextAsync(Path.Combine(LevelingDir, "version.json"), JsonSerializer.Serialize(version, Json), ct);
            _lastError = null;

            var parts = new List<string>();
            if (leveling.Commit != current.ExileLeveling.Commit) parts.Add($"lộ trình bản {leveling.Date[..10]}");
            if (exileUi.Commit != current.ExileUi.Commit) parts.Add($"layout bản {exileUi.Date[..10]} ({changedImages} ảnh thay đổi)");
            _events.Publish("leveling-data", version);
            return new LevelingUpdateResult(true, "Đã cập nhật: " + string.Join(", ", parts) + ".");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidDataException or IOException && !ct.IsCancellationRequested)
        {
            _lastError = e.Message;
            _log.LogWarning("Leveling data update failed: {Message}", e.Message);
            throw new InvalidOperationException($"Cập nhật thất bại: {e.Message}");
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            _events.Publish("leveling-update", new { text = (string?)null });
            _running.Release();
        }
    }

    private void Report(string text) => _events.Publish("leveling-update", new { text });

    private async Task<JsonNode> GetJsonAsync(string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var res = await _http.SendAsync(req, ct);
        if (res.StatusCode == System.Net.HttpStatusCode.Forbidden || (int)res.StatusCode == 429)
            throw new HttpRequestException("GitHub tạm giới hạn số lần gọi (60 lần/giờ cho mỗi máy). Thử lại sau ít phút.");
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"{url} trả về HTTP {(int)res.StatusCode}.");
        return JsonNode.Parse(await res.Content.ReadAsStringAsync(ct)) ?? throw new JsonException("Phản hồi rỗng");
    }

    private async Task<byte[]> GetBytesAsync(string repo, string commit, string path, CancellationToken ct)
    {
        var url = $"{_raw}/{repo}/{commit}/{string.Join('/', path.Split('/').Select(Uri.EscapeDataString))}";
        using var res = await _http.GetAsync(url, ct);
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"Không tải được {path} (HTTP {(int)res.StatusCode}).");
        return await res.Content.ReadAsByteArrayAsync(ct);
    }

    private async Task<SourceVersion> LatestCommitAsync(string repo, CancellationToken ct)
    {
        var c = await GetJsonAsync($"{_api}/repos/{repo}/commits/HEAD", ct);
        var sha = c["sha"]?.GetValue<string>() ?? throw new JsonException("Thiếu sha");
        var date = c["commit"]?["committer"]?["date"]?.GetValue<string>() ?? "";
        return new SourceVersion(repo, sha, date);
    }

    private async Task<List<(string Path, string Sha)>> TreeAsync(SourceVersion v, CancellationToken ct)
    {
        var tree = await GetJsonAsync($"{_api}/repos/{v.Repo}/git/trees/{v.Commit}?recursive=1", ct);
        return (tree["tree"]?.AsArray() ?? new JsonArray())
            .Where(e => e?["type"]?.GetValue<string>() == "blob")
            .Select(e => (e!["path"]!.GetValue<string>(), e["sha"]!.GetValue<string>()))
            .ToList();
    }

    private async Task<List<string>> DownloadLevelingAsync(SourceVersion v, string target, CancellationToken ct)
    {
        Report("Đang tải lộ trình, quest, gem (exile-leveling)…");
        var tree = await TreeAsync(v, ct);
        var routes = tree.Select(t => t.Path).Where(p => p.StartsWith(RoutesDir) && p.EndsWith(".txt")).Select(p => p[RoutesDir.Length..])
            .Where(p => !p.Contains('/')).OrderBy(ActNumber).ToList();
        if (routes.Count == 0) throw new InvalidDataException("Không thấy file lộ trình trong exile-leveling (cấu trúc repo đã đổi?).");
        var missing = JsonFiles.Where(f => tree.All(t => t.Path != JsonDir + f + ".json")).ToList();
        if (missing.Count > 0) throw new InvalidDataException($"exile-leveling thiếu {string.Join(", ", missing)} (cấu trúc repo đã đổi?).");

        Directory.CreateDirectory(Path.Combine(target, "json"));
        Directory.CreateDirectory(Path.Combine(target, "routes"));
        foreach (var f in JsonFiles)
        {
            var bytes = await GetBytesAsync(v.Repo, v.Commit, JsonDir + f + ".json", ct);
            using (JsonDocument.Parse(bytes)) { } // must be valid JSON
            await File.WriteAllBytesAsync(Path.Combine(target, "json", f + ".json"), bytes, ct);
        }
        foreach (var r in routes)
            await File.WriteAllBytesAsync(Path.Combine(target, "routes", r), await GetBytesAsync(v.Repo, v.Commit, RoutesDir + r, ct), ct);
        return routes;
    }

    private async Task<int> DownloadLayoutsAsync(SourceVersion v, string target, CancellationToken ct)
    {
        Report("Đang so ảnh layout (Exile-UI)…");
        var images = (await TreeAsync(v, ct))
            .Where(t => t.Path.StartsWith(ZonesDir) && t.Path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
            .Select(t => (Name: t.Path[ZonesDir.Length..], t.Sha))
            .Where(t => !t.Name.Contains('/'))
            .ToList();
        if (images.Count < 50) throw new InvalidDataException("Không thấy ảnh layout trong Exile-UI (cấu trúc repo đã đổi?).");

        Directory.CreateDirectory(target);
        var changed = images.Where(i => BlobSha(_files.Served.GetFileInfo("layouts/" + i.Name)) != i.Sha).ToList();
        for (var n = 0; n < changed.Count; n++)
        {
            if (n % 10 == 0) Report($"Đang tải ảnh layout {n + 1}/{changed.Count}…");
            await File.WriteAllBytesAsync(Path.Combine(target, changed[n].Name), await GetBytesAsync(v.Repo, v.Commit, ZonesDir + changed[n].Name, ct), ct);
        }
        var index = images.Select(i => i.Name[..^4]).Where(n => n != "explanation").OrderBy(n => n, StringComparer.Ordinal).ToList();
        await File.WriteAllTextAsync(Path.Combine(target, "index.json"), JsonSerializer.Serialize(index), ct);
        return changed.Count;
    }

    private static int ActNumber(string file) =>
        int.TryParse(new string(file.Where(char.IsDigit).ToArray()), out var n) ? n : int.MaxValue;

    /// <summary>Git's blob id (sha1 of "blob {size}\0" + content), to tell which images changed without downloading them.</summary>
    internal static string? BlobSha(IFileInfo file)
    {
        if (!file.Exists) return null;
        using var s = file.CreateReadStream();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return BlobSha(ms.ToArray());
    }

    internal static string BlobSha(byte[] content)
    {
        var header = Encoding.ASCII.GetBytes($"blob {content.Length}\0");
        return Convert.ToHexStringLower(SHA1.HashData(header.Concat(content).ToArray()));
    }
}
