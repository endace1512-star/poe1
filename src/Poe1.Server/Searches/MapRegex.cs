using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Poe1.Infrastructure;
using Poe1.Leveling;

namespace Poe1.Searches;

public sealed record MapMod(string Key, string Text, string Sample, string Category);

public sealed record MapRegexRequest(
    List<string>? Avoid, List<string>? Want, bool WantAll,
    int? MinQuantity, int? MinRarity, int? MinPackSize);

public sealed record MapRegexResult(string Regex, int Length, int Limit, List<string> Warnings);

/// <summary>The map mod list (from PoeRedux's catalog, bundled or updated) and the map search string builder.</summary>
public sealed partial class MapModData
{
    /// <summary>Other text on a map item that a token must not hit, or every map would match.</summary>
    public static readonly string[] MapItemText =
    {
        "Item Quantity: +#%", "Item Rarity: +#%", "Monster Pack Size: +#%", "Map Tier: #", "Area Level: #", "Quality: +#%",
        "Rarity: Normal", "Rarity: Magic", "Rarity: Rare", "Rarity: Unique", "Corrupted", "Unidentified", "Map",
        "Travel to this Map by using it in a personal Map Device. Maps can only be used once.",
    };

    private readonly WebFiles _files;
    private (DateTimeOffset Stamp, List<MapMod> Mods)? _cache;

    public MapModData(WebFiles files) => _files = files;

    public List<MapMod> Mods()
    {
        var file = _files.Served.GetFileInfo("regex-data/map-mods.json");
        if (!file.Exists) return new();
        if (_cache is { } c && c.Stamp == file.LastModified) return c.Mods;
        using var s = file.CreateReadStream();
        var mods = JsonSerializer.Deserialize<List<MapMod>>(s, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? new();
        _cache = (file.LastModified, mods);
        return mods;
    }

    public MapRegexResult Build(MapRegexRequest req) => Build(Mods(), req);

    public static MapRegexResult Build(IReadOnlyList<MapMod> mods, MapRegexRequest req)
    {
        var byKey = mods.ToDictionary(m => m.Key);
        var avoid = (req.Avoid ?? new()).Where(byKey.ContainsKey).Distinct().ToList();
        var want = (req.Want ?? new()).Where(byKey.ContainsKey).Except(avoid).Distinct().ToList();
        var parts = new List<string>();
        var warnings = new List<string>();

        // Match the wording the game shows ("Sample"), not the description template: a template says "#% more"
        // where the map shows "25% less".
        List<string> TokensFor(List<string> keys, string what)
        {
            var texts = keys.Select(k => byKey[k].Sample).ToList();
            var others = mods.Where(m => !keys.Contains(m.Key)).Select(m => m.Sample).Concat(MapItemText).ToList();
            var r = SearchRegex.Tokens(texts, others);
            foreach (var i in r.Ambiguous)
                warnings.Add($"\"{texts[i]}\" ({what}) không tách được khỏi mod khác: regex có thể khớp nhầm.");
            return r.Tokens;
        }

        if (avoid.Count > 0) parts.Add(SearchRegex.Quote(TokensFor(avoid, "tránh"), negate: true));
        if (want.Count > 0)
        {
            if (req.WantAll)
                foreach (var k in want) parts.Add(SearchRegex.Quote(TokensFor(new() { k }, "cần có")));
            else
                parts.Add(SearchRegex.Quote(TokensFor(want, "cần có")));
        }
        // Map properties: "Item Quantity: +85%". "tity"/"rity"/"size" + ": +" pick each line out.
        if (req.MinQuantity is > 0) parts.Add($"\"tity: \\+({SearchRegex.AtLeast(req.MinQuantity.Value)})%\"");
        if (req.MinRarity is > 0) parts.Add($"\"rity: \\+({SearchRegex.AtLeast(req.MinRarity.Value)})%\"");
        if (req.MinPackSize is > 0) parts.Add($"\"size: \\+({SearchRegex.AtLeast(req.MinPackSize.Value)})%\"");

        var regex = string.Join(' ', parts);
        if (regex.Length > SearchRegex.MaxLength)
            warnings.Insert(0, $"Dài {regex.Length} ký tự, game chỉ nhận {SearchRegex.MaxLength}: bỏ bớt mod.");
        return new MapRegexResult(regex, regex.Length, SearchRegex.MaxLength, warnings);
    }

    [GeneratedRegex("""new\("((?:[^"\\]|\\.)*)", "((?:[^"\\]|\\.)*)", "((?:[^"\\]|\\.)*)", "([^"]*)"\)""")]
    private static partial Regex CatalogLine();

    public static readonly string[] MapCategories = { "Players", "Monsters", "Map boss", "Area", "Rewards" };

    /// <summary>Reads PoeRedux's generated ModLineCatalog.Poe1.g.cs: new("key", "text", "sample", "category") lines.</summary>
    public static List<MapMod> ParseCatalog(string source) =>
        CatalogLine().Matches(source)
            .Select(m => new MapMod(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value))
            .Where(m => MapCategories.Contains(m.Category))
            .OrderBy(m => Array.IndexOf(MapCategories, m.Category))
            .ThenBy(m => m.Text, StringComparer.OrdinalIgnoreCase)
            .ToList();
}

public sealed record RegexDataVersion(SourceVersion PoeRedux, string? GeneratedFrom, string? UpdatedAt);

public sealed record RegexDataStatus(RegexDataVersion Current, int ModCount, bool IsUpdated, string? LastError);

/// <summary>
/// Keeps the map mod list current: PoeRedux regenerates its catalog from the game files after game updates
/// (github.com/Gineticus/PoeRedux, MIT). One API call to see the latest commit, one download for the file.
/// </summary>
public sealed partial class MapModsUpdater
{
    public const string Repo = "Gineticus/PoeRedux";
    public const string CatalogPath = "PoeRedux.Core/Patches/ModColors/ModLineCatalog.Poe1.g.cs";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly GitHubSource _github;
    private readonly WebFiles _files;
    private readonly MapModData _data;
    private readonly SemaphoreSlim _running = new(1, 1);
    private string? _lastError;

    public MapModsUpdater(HttpClient http, WebFiles files, MapModData data)
    {
        _github = new GitHubSource(http);
        _files = files;
        _data = data;
    }

    private string Dir => Path.Combine(_files.OverrideDir, "regex-data");

    public RegexDataVersion CurrentVersion()
    {
        var file = _files.Served.GetFileInfo("regex-data/version.json");
        if (!file.Exists) throw new InvalidOperationException("Thiếu regex-data/version.json (web UI chưa được build?).");
        using var s = file.CreateReadStream();
        return JsonSerializer.Deserialize<RegexDataVersion>(s, Json)!;
    }

    public RegexDataStatus Status() => new(CurrentVersion(), _data.Mods().Count, File.Exists(Path.Combine(Dir, "version.json")), _lastError);

    public void Reset()
    {
        if (Directory.Exists(Dir)) Directory.Delete(Dir, true);
        _lastError = null;
    }

    [GeneratedRegex(@"game files on (\d{4}-\d{2}-\d{2})")]
    private static partial Regex GeneratedOn();

    public async Task<LevelingUpdateResult> UpdateAsync(CancellationToken ct)
    {
        if (!await _running.WaitAsync(0, ct)) throw new InvalidOperationException("Đang cập nhật rồi.");
        try
        {
            var current = CurrentVersion();
            var latest = await _github.LatestCommitAsync(Repo, ct);
            if (latest.Commit == current.PoeRedux.Commit)
            {
                _lastError = null;
                return new LevelingUpdateResult(false, "Danh sách mod map đã là bản mới nhất.");
            }

            var source = System.Text.Encoding.UTF8.GetString(await _github.GetBytesAsync(Repo, latest.Commit, CatalogPath, ct));
            var mods = MapModData.ParseCatalog(source);
            if (mods.Count < 50) throw new InvalidDataException("Không đọc được danh sách mod map của PoeRedux (cấu trúc file đã đổi?).");
            var generated = GeneratedOn().Match(source) is { Success: true } g ? g.Groups[1].Value : null;
            var changed = JsonSerializer.Serialize(mods, Json) != JsonSerializer.Serialize(_data.Mods(), Json);

            Directory.CreateDirectory(Dir);
            await File.WriteAllTextAsync(Path.Combine(Dir, "map-mods.json"), JsonSerializer.Serialize(mods, Json), ct);
            var version = new RegexDataVersion(latest, generated, DateTimeOffset.UtcNow.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"));
            await File.WriteAllTextAsync(Path.Combine(Dir, "version.json"), JsonSerializer.Serialize(version, Json), ct);
            _lastError = null;
            return new LevelingUpdateResult(changed,
                changed ? $"Đã cập nhật danh sách mod map ({mods.Count} mod, trích từ game ngày {generated ?? "?"})." : "Danh sách mod map không có gì mới.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidDataException or IOException && !ct.IsCancellationRequested)
        {
            _lastError = e.Message;
            throw new InvalidOperationException($"Cập nhật thất bại: {e.Message}");
        }
        finally
        {
            _running.Release();
        }
    }
}

public sealed class RegexPreset
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>"map" (built from <see cref="Config"/>) or "custom" (typed in).</summary>
    public string Kind { get; set; } = "map";
    public string? Config { get; set; }
    public string Regex { get; set; } = "";
    public string CreatedTs { get; set; } = "";
}

public sealed record RegexPresetInput(string Name, string Kind, string? Config, string Regex);

public sealed class RegexPresetStore
{
    private readonly Database _db;
    public RegexPresetStore(Database db) => _db = db;

    public List<RegexPreset> List()
    {
        using var c = _db.Open();
        return c.Query<RegexPreset>("SELECT id, name, kind, config, regex, created_ts AS CreatedTs FROM regex_presets ORDER BY name COLLATE NOCASE").ToList();
    }

    public long Add(RegexPresetInput p)
    {
        Validate(p);
        using var c = _db.Open();
        return c.ExecuteScalar<long>(
            "INSERT INTO regex_presets(name, kind, config, regex, created_ts) VALUES (@Name, @Kind, @Config, @Regex, @ts); SELECT last_insert_rowid();",
            new { p.Name, p.Kind, p.Config, p.Regex, ts = DateTimeOffset.UtcNow.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ") });
    }

    public void Update(long id, RegexPresetInput p)
    {
        Validate(p);
        using var c = _db.Open();
        c.Execute("UPDATE regex_presets SET name = @Name, kind = @Kind, config = @Config, regex = @Regex WHERE id = @id", new { id, p.Name, p.Kind, p.Config, p.Regex });
    }

    public void Delete(long id)
    {
        using var c = _db.Open();
        c.Execute("DELETE FROM regex_presets WHERE id = @id", new { id });
    }

    private static void Validate(RegexPresetInput p)
    {
        if (string.IsNullOrWhiteSpace(p.Name)) throw new FormatException("Preset cần có tên.");
        if (string.IsNullOrWhiteSpace(p.Regex)) throw new FormatException("Preset chưa có regex.");
        if (p.Kind is not ("map" or "custom")) throw new FormatException("Loại preset không hợp lệ.");
    }
}
