using System.Text.Json;
using System.Text.Json.Nodes;

namespace Poe1.Infrastructure;

public sealed record SourceVersion(string Repo, string Commit, string Date);

/// <summary>
/// Reads public GitHub repositories without an account: the latest commit and file list through
/// api.github.com (60 calls per hour per computer), file contents through raw.githubusercontent.com.
/// POE1_GITHUB_API / POE1_GITHUB_RAW point both at a local stand-in for tests.
/// </summary>
public sealed class GitHubSource
{
    private readonly HttpClient _http;
    private readonly string _api;
    private readonly string _raw;

    public GitHubSource(HttpClient http)
    {
        _http = http;
        _api = (Environment.GetEnvironmentVariable("POE1_GITHUB_API") ?? "https://api.github.com").TrimEnd('/');
        _raw = (Environment.GetEnvironmentVariable("POE1_GITHUB_RAW") ?? "https://raw.githubusercontent.com").TrimEnd('/');
    }

    public async Task<SourceVersion> LatestCommitAsync(string repo, CancellationToken ct)
    {
        var c = await GetJsonAsync($"{_api}/repos/{repo}/commits/HEAD", ct);
        var sha = c["sha"]?.GetValue<string>() ?? throw new JsonException("Thiếu sha");
        var date = c["commit"]?["committer"]?["date"]?.GetValue<string>() ?? "";
        return new SourceVersion(repo, sha, date);
    }

    /// <summary>Every file in the repository at that commit, with git's blob id.</summary>
    public async Task<List<(string Path, string Sha)>> TreeAsync(SourceVersion v, CancellationToken ct)
    {
        var tree = await GetJsonAsync($"{_api}/repos/{v.Repo}/git/trees/{v.Commit}?recursive=1", ct);
        return (tree["tree"]?.AsArray() ?? new JsonArray())
            .Where(e => e?["type"]?.GetValue<string>() == "blob")
            .Select(e => (e!["path"]!.GetValue<string>(), e["sha"]!.GetValue<string>()))
            .ToList();
    }

    public async Task<byte[]> GetBytesAsync(string repo, string commit, string path, CancellationToken ct)
    {
        var url = $"{_raw}/{repo}/{commit}/{string.Join('/', path.Split('/').Select(Uri.EscapeDataString))}";
        using var res = await _http.GetAsync(url, ct);
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"Không tải được {path} (HTTP {(int)res.StatusCode}).");
        return await res.Content.ReadAsByteArrayAsync(ct);
    }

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
}
