using System.Collections.Concurrent;
using Dapper;
using System.Text.Json;
using Poe1.Infrastructure;
using Poe1.Poe;
using Poe1.Searches;

namespace Poe1.Builds;

public sealed class SavedBuild
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? Source { get; set; }
    public string? Character { get; set; }
    public string CreatedTs { get; set; } = "";
}

/// <summary>Imports PoB builds, stores them with their ignore flags, and produces comparison reports.</summary>
public sealed class BuildService
{
    private readonly Database _db;
    private readonly HttpClient _http;
    private readonly CharacterGearService _gear;
    private readonly PassiveTreeData _tree;
    private readonly bool _demo;
    private readonly WebFiles _files;
    private readonly ConcurrentDictionary<long, PobBuild> _parsed = new();

    public BuildService(Database db, HttpClient http, CharacterGearService gear, PassiveTreeData tree, DemoMode demo, WebFiles files)
    {
        _files = files;
        _db = db;
        _http = http;
        _gear = gear;
        _tree = tree;
        _demo = demo.Enabled;
    }

    public List<SavedBuild> List()
    {
        using var c = _db.Open();
        return c.Query<SavedBuild>("SELECT id, name, source, character, created_ts AS CreatedTs FROM builds ORDER BY id DESC").ToList();
    }

    /// <summary>Accepts a PoB code, or a pobb.in / pastebin / poe.ninja link to one.</summary>
    public async Task<SavedBuild> ImportAsync(string input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input)) throw new FormatException("Chưa nhập mã hoặc link build.");
        var code = input.Trim();
        string? source = null;
        if (PobParser.RawUrlFor(code) is { } url)
        {
            source = code;
            try
            {
                using var res = await _http.GetAsync(url, ct);
                if (!res.IsSuccessStatusCode) throw new FormatException($"Không tải được build từ {url.Host} (HTTP {(int)res.StatusCode}).");
                code = (await res.Content.ReadAsStringAsync(ct)).Trim();
            }
            catch (HttpRequestException e)
            {
                throw new FormatException($"Không tải được build từ {url.Host}: {e.Message}");
            }
        }

        var xml = code.TrimStart().StartsWith('<') ? code : PobParser.DecodeCode(code);
        var build = PobParser.Parse(xml);
        if (build.Specs.Count == 0 && build.ItemSets.All(s => s.Slots.Count == 0) && build.SkillSets.All(s => s.Groups.Count == 0))
            throw new FormatException("Build không có cây passive, đồ hay gem nào.");

        var name = DefaultName(build);
        using var c = _db.Open();
        var id = c.ExecuteScalar<long>(
            "INSERT INTO builds(name, source, xml, created_ts) VALUES (@name, @source, @xml, @ts); SELECT last_insert_rowid();",
            new { name, source, xml, ts = DateTimeOffset.UtcNow.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ") });
        _parsed[id] = build;
        return List().First(b => b.Id == id);
    }

    private static string DefaultName(PobBuild build)
    {
        var skills = build.SkillSets.ElementAtOrDefault(build.ActiveSkillSetIndex) ?? build.SkillSets.FirstOrDefault();
        var main = skills?.Groups.OrderByDescending(g => g.Gems.Count).FirstOrDefault()?.Gems.FirstOrDefault(g => !g.IsSupport)?.Name;
        var who = build.Ascendancy ?? build.ClassName;
        return main is null ? who : $"{main} {who}";
    }

    public void Update(long id, string? name, string? character)
    {
        using var c = _db.Open();
        if (name is not null) c.Execute("UPDATE builds SET name = @name WHERE id = @id", new { id, name = name.Trim() });
        if (character is not null) c.Execute("UPDATE builds SET character = @character WHERE id = @id", new { id, character = character.Trim() });
    }

    public void Delete(long id)
    {
        using var c = _db.Open();
        c.Execute("DELETE FROM builds WHERE id = @id", new { id });
        _parsed.TryRemove(id, out _);
    }

    public void SetIgnore(long id, string key, string? reason)
    {
        using var c = _db.Open();
        if (string.IsNullOrEmpty(reason))
            c.Execute("DELETE FROM build_ignores WHERE build_id = @id AND key = @key", new { id, key });
        else
            c.Execute("INSERT INTO build_ignores(build_id, key, reason) VALUES (@id, @key, @reason) ON CONFLICT(build_id, key) DO UPDATE SET reason = excluded.reason",
                new { id, key, reason });
    }

    private Dictionary<string, string> Ignores(long id)
    {
        using var c = _db.Open();
        return c.Query<(string Key, string Reason)>("SELECT key, reason FROM build_ignores WHERE build_id = @id", new { id })
            .ToDictionary(x => x.Key, x => x.Reason);
    }

    private PobBuild Load(long id)
    {
        if (_parsed.TryGetValue(id, out var b)) return b;
        using var c = _db.Open();
        var xml = c.ExecuteScalar<string?>("SELECT xml FROM builds WHERE id = @id", new { id })
                  ?? throw new KeyNotFoundException("Không tìm thấy build.");
        return _parsed[id] = PobParser.Parse(xml);
    }

    public async Task<List<CharacterInfo>> CharactersAsync(CancellationToken ct) =>
        _demo ? new List<CharacterInfo> { new() { Name = "DemoWitch", League = "Standard", Class = "Witch", Level = 80 } } : await _gear.CharactersAsync(ct);

    public async Task<BuildReport> ReportAsync(long id, string? character, int? spec, int? itemSet, int? skillSet, bool refresh, CancellationToken ct)
    {
        var build = Load(id);
        var saved = List().FirstOrDefault(b => b.Id == id) ?? throw new KeyNotFoundException("Không tìm thấy build.");
        character = string.IsNullOrWhiteSpace(character) ? saved.Character : character.Trim();
        if (string.IsNullOrWhiteSpace(character))
        {
            if (!_demo) throw new PoeApiException("Chọn nhân vật để so sánh.");
            character = "DemoWitch";
        }
        if (character != saved.Character) Update(id, null, character);

        var gear = _demo ? DemoGear.From(build) : await _gear.GetAsync(character, refresh, ct);
        var tree = await _tree.GetAsync(ct);
        var report = BuildComparer.Compare(build, gear, tree, spec, itemSet, skillSet, Ignores(id));
        var missing = report.Gems.Where(g => g.Ignored is null).SelectMany(g => g.Gems)
            .Where(g => g.State == "missing").Select(g => g.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return report with { MissingGems = missing, MissingGemsRegex = GemSearch(missing, GemNames()) };
    }

    private static string GemKey(string name) => name.EndsWith(" Support", StringComparison.OrdinalIgnoreCase) ? name[..^8] : name;

    /// <summary>Names of the gems NPCs sell (from the leveling data): the vendor search must not match any other one.</summary>
    private List<string> GemNames()
    {
        var gems = _files.Served.GetFileInfo("leveling-data/json/gems.json");
        var quests = _files.Served.GetFileInfo("leveling-data/json/quests.json");
        if (!gems.Exists || !quests.Exists) return new();
        using var g = gems.CreateReadStream();
        using var q = quests.CreateReadStream();
        using var gemsDoc = JsonDocument.Parse(g);
        using var questsDoc = JsonDocument.Parse(q);
        return VendorGemNames(gemsDoc.RootElement, questsDoc.RootElement);
    }

    /// <summary>
    /// Gems offered by any quest vendor, named as the vendor shows them ("Spell Echo Support").
    /// Awakened, Vaal and transfigured gems are never sold, so they don't count.
    /// </summary>
    internal static List<string> VendorGemNames(JsonElement gems, JsonElement quests)
    {
        var ids = new HashSet<string>();
        foreach (var quest in quests.EnumerateObject())
        {
            if (!quest.Value.TryGetProperty("reward_offers", out var offers)) continue;
            foreach (var offer in offers.EnumerateObject())
                if (offer.Value.TryGetProperty("vendor", out var vendor))
                    foreach (var gem in vendor.EnumerateObject()) ids.Add(gem.Name);
        }
        return ids.Select(id => gems.TryGetProperty(id, out var gem) && gem.TryGetProperty("name", out var n) ? n.GetString() : null)
            .Where(n => !string.IsNullOrEmpty(n)).Select(n => n!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Search strings for the gem vendor that highlight the missing gems: short pieces of each name that no other
    /// gem name contains, split into several strings when one would pass the game's 250-character limit.
    /// </summary>
    internal static List<string> GemSearch(IReadOnlyList<string> missing, IReadOnlyList<string> allGems)
    {
        if (missing.Count == 0) return new();
        // PoB names supports without " Support"; the vendor shows it, so other gems are checked with it.
        var wanted = missing.Select(GemKey).ToList();
        var others = allGems.Where(g => !wanted.Contains(GemKey(g), StringComparer.OrdinalIgnoreCase)).ToList();
        var tokens = SearchRegex.Tokens(wanted, others, minLength: 4).Tokens;
        var result = new List<string>();
        var current = new List<string>();
        foreach (var t in tokens)
        {
            if (current.Count > 0 && SearchRegex.Quote(current.Append(t)).Length > SearchRegex.MaxLength)
            {
                result.Add(SearchRegex.Quote(current));
                current = new();
            }
            current.Add(t);
        }
        if (current.Count > 0) result.Add(SearchRegex.Quote(current));
        return result;
    }
}

/// <summary>Whether the app runs with --demo (made-up data, no account).</summary>
public sealed record DemoMode(bool Enabled);
