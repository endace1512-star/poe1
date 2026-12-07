using System.Text.Json;
using Poe1.Infrastructure;
using Poe1.Pricing;

namespace Poe1.LootFilters;

/// <summary>An item group the "hide below X chaos" rule can cover (poe.ninja types).</summary>
public sealed record HideCategory(string Id, string Label, string[] NinjaTypes);

public sealed class LootFilterConfig
{
    /// <summary>Path of the source filter (a .filter in the filter folder, an OnlineFilters file, or an uploaded copy).</summary>
    public string? Source { get; set; }
    public string OutputName { get; set; } = "poe1";
    public bool HideCheap { get; set; } = true;
    public double MinChaos { get; set; } = 5;
    public List<string> Categories { get; set; } = LootFilterService.Categories.Select(c => c.Id).ToList();
    public bool HideCheapUniques { get; set; }
    /// <summary>Keep stacks of at least this many even when the unit price is low (0 = off).</summary>
    public int KeepStacksOf { get; set; }
    /// <summary>Names never hidden.</summary>
    public List<string> AlwaysShow { get; set; } = new();
    public List<SoundReplacement> Sounds { get; set; } = new();
    public bool AutoRegenerate { get; set; }
}

public sealed record FilterSource(string Path, string Name, string Kind, long Size, string Modified);

public sealed record HiddenGroup(string Category, string Label, int Count, List<string> Examples);

public sealed record LootFilterState(
    string? Folder, bool FolderExists, List<FilterSource> Sources, LootFilterConfig Config,
    FilterSource? Source, int Blocks, List<SoundUse> Sounds, List<string> SoundFiles,
    List<HiddenGroup> Hidden, string? PricesAt, string League, string OutputPath, string? LastGenerated, string? Error);

public sealed record GenerateResult(string Path, bool Written, int HiddenItems, int SoundLines, string Text);

/// <summary>
/// Builds a personal copy of a loot filter: same layout and colours, chosen sounds swapped, and items worth
/// less than X chaos (by poe.ninja) hidden by extra blocks placed in front of the filter's own.
/// Uses only the game's own filter feature: no game files are touched.
/// </summary>
public sealed class LootFilterService
{
    public static readonly HideCategory[] Categories =
    {
        new("currency", "Currency", new[] { "Currency" }),
        new("fragment", "Fragment, Emblem, Splinter", new[] { "Fragment", "Astrolabe", "AllflameEmber" }),
        new("scarab", "Thread / Scarab", new[] { "Thread", "Scarab" }),
        new("card", "Divination Card", new[] { "DivinationCard" }),
        new("essence", "Essence", new[] { "Essence" }),
        new("delve", "Fossil, Resonator", new[] { "Fossil", "Resonator" }),
        new("oil", "Oil", new[] { "Oil" }),
        new("delirium", "Delirium Orb", new[] { "DeliriumOrb" }),
        new("ancestor", "Tattoo, Omen", new[] { "Tattoo", "Omen" }),
        new("runegraft", "Runegraft", new[] { "Runegraft" }),
        new("expedition", "Expedition (Artifact)", new[] { "Artifact" }),
    };

    private static readonly string[] UniqueTypes = { "UniqueWeapon", "UniqueArmour", "UniqueAccessory", "UniqueFlask", "UniqueJewel", "UniqueTincture" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly AppPaths _paths;
    private readonly SettingsStore _settings;
    private readonly PriceService _prices;
    private readonly ILogger<LootFilterService> _log;
    private readonly object _lock = new();
    private string? _lastGenerated;
    private string? _lastError;

    public LootFilterService(AppPaths paths, SettingsStore settings, PriceService prices, ILogger<LootFilterService> log)
    {
        _paths = paths;
        _settings = settings;
        _prices = prices;
        _log = log;
        prices.Refreshed += OnPricesRefreshed;
    }

    private string ConfigFile => Path.Combine(_paths.DataDir, "loot-filter.json");
    private string UploadDir => Path.Combine(_paths.DataDir, "filters");

    /// <summary>Where the game reads filters: Documents\My Games\Path of Exile (or the folder set in Settings).</summary>
    public string Folder
    {
        get
        {
            var custom = _settings.Current.FilterFolder;
            if (!string.IsNullOrWhiteSpace(custom)) return custom.Trim().Trim('"');
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Path of Exile");
        }
    }

    public LootFilterConfig Config()
    {
        lock (_lock)
        {
            if (!File.Exists(ConfigFile)) return new LootFilterConfig();
            try { return JsonSerializer.Deserialize<LootFilterConfig>(File.ReadAllText(ConfigFile), Json) ?? new(); }
            catch (JsonException) { return new LootFilterConfig(); }
        }
    }

    public void SaveConfig(LootFilterConfig config)
    {
        config.OutputName = SafeName(config.OutputName);
        config.MinChaos = Math.Clamp(config.MinChaos, 0, 100000);
        config.KeepStacksOf = Math.Clamp(config.KeepStacksOf, 0, 100000);
        lock (_lock) File.WriteAllText(ConfigFile, JsonSerializer.Serialize(config, Json));
    }

    private static string SafeName(string name)
    {
        var s = new string((name ?? "").Where(c => !Path.GetInvalidFileNameChars().Contains(c)).ToArray()).Trim();
        if (s.EndsWith(".filter", StringComparison.OrdinalIgnoreCase)) s = s[..^7].Trim();
        return s.Length == 0 ? "poe1" : s;
    }

    public string OutputPath(LootFilterConfig c) => Path.Combine(Folder, SafeName(c.OutputName) + ".filter");

    /// <summary>Filters in the game's folder, followed online filters the game downloaded, and uploaded copies.</summary>
    public List<FilterSource> Sources()
    {
        var list = new List<FilterSource>();
        var output = OutputPath(Config());
        void Add(string path, string kind, string name)
        {
            var info = new FileInfo(path);
            list.Add(new FilterSource(path, name, kind, info.Length, info.LastWriteTimeUtc.ToString("yyyy-MM-ddTHH:mm:ssZ")));
        }
        if (Directory.Exists(Folder))
        {
            foreach (var f in Directory.GetFiles(Folder, "*.filter"))
                if (!string.Equals(f, output, StringComparison.OrdinalIgnoreCase)) Add(f, "local", Path.GetFileNameWithoutExtension(f));
            var online = Path.Combine(Folder, "OnlineFilters");
            if (Directory.Exists(online))
                foreach (var f in Directory.GetFiles(online))
                    if (LooksLikeFilter(f)) Add(f, "online", OnlineName(f));
        }
        if (Directory.Exists(UploadDir))
            foreach (var f in Directory.GetFiles(UploadDir, "*.filter")) Add(f, "upload", Path.GetFileNameWithoutExtension(f));
        return list.OrderBy(s => s.Kind == "online" ? 0 : s.Kind == "local" ? 1 : 2).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool LooksLikeFilter(string path)
    {
        try
        {
            using var r = new StreamReader(path);
            for (var i = 0; i < 400 && r.ReadLine() is { } line; i++)
                if (line.TrimStart().StartsWith("Show", StringComparison.Ordinal) || line.TrimStart().StartsWith("Hide", StringComparison.Ordinal)) return true;
        }
        catch (IOException) { }
        return false;
    }

    /// <summary>Online filter files are named by id; their first comment lines usually carry the filter's name.</summary>
    private static string OnlineName(string path)
    {
        try
        {
            using var r = new StreamReader(path);
            for (var i = 0; i < 30 && r.ReadLine() is { } line; i++)
            {
                var t = line.Trim().TrimStart('#').Trim();
                if (t.StartsWith("name:", StringComparison.OrdinalIgnoreCase)) return t[5..].Trim() + " (online)";
                if (t.Contains("filter", StringComparison.OrdinalIgnoreCase) && t.Length is > 5 and < 80 && !t.Contains("====")) return t + " (online)";
            }
        }
        catch (IOException) { }
        return $"Online filter {Path.GetFileName(path)}";
    }

    /// <summary>Keeps a copy of a filter the user picked or pasted in the browser.</summary>
    public FilterSource Upload(string name, string text)
    {
        if (!text.Split('\n').Any(l => l.TrimStart().StartsWith("Show") || l.TrimStart().StartsWith("Hide")))
            throw new FormatException("Nội dung không giống một loot filter (không có block Show/Hide nào).");
        Directory.CreateDirectory(UploadDir);
        var path = Path.Combine(UploadDir, SafeName(Path.GetFileNameWithoutExtension(name)) + ".filter");
        File.WriteAllText(path, text);
        var config = Config();
        config.Source = path;
        SaveConfig(config);
        return Sources().First(s => s.Path == path);
    }

    private FilterDocument? LoadSource(LootFilterConfig c, out FilterSource? source)
    {
        source = c.Source is null ? null : Sources().FirstOrDefault(s => string.Equals(s.Path, c.Source, StringComparison.OrdinalIgnoreCase));
        return source is null ? null : FilterDocument.Parse(File.ReadAllBytes(source.Path));
    }

    public async Task<LootFilterState> StateAsync(CancellationToken ct)
    {
        var c = Config();
        var doc = LoadSource(c, out var source);
        PriceBook? book = null;
        string? error = _lastError;
        try { book = await _prices.GetAsync(ct); }
        catch (Exception e) when (e is not OperationCanceledException) { error ??= $"Chưa có giá poe.ninja: {e.Message}"; }

        var hidden = book is null ? new List<HiddenGroup>() : HiddenItems(book, c).Select(g =>
            new HiddenGroup(g.Category, g.Label, g.Names.Count, g.Names.Take(6).ToList())).ToList();
        var soundFiles = Directory.Exists(Folder)
            ? Directory.GetFiles(Folder).Where(f => f.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFileName).OfType<string>().OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList()
            : new List<string>();

        return new LootFilterState(Folder, Directory.Exists(Folder), Sources(), c, source, doc?.BlockCount ?? 0, doc?.Sounds() ?? new(),
            soundFiles, hidden, book is null || book.FetchedAt == DateTimeOffset.MinValue ? null : book.FetchedAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            book?.League ?? _settings.Current.League, OutputPath(c), _lastGenerated, error);
    }

    internal sealed record HiddenNames(string Category, string Label, List<string> Names, bool Unique);

    /// <summary>Names to hide per category: priced below the threshold, not on the keep list. Unpriced items are never hidden.</summary>
    internal static List<HiddenNames> HiddenItems(PriceBook book, LootFilterConfig c)
    {
        var result = new List<HiddenNames>();
        if (!c.HideCheap) return result;
        var keep = new HashSet<string>(c.AlwaysShow.Select(s => s.Trim()).Where(s => s.Length > 0), StringComparer.OrdinalIgnoreCase);
        foreach (var cat in Categories.Where(cat => c.Categories.Contains(cat.Id)))
        {
            var names = book.Lines
                .Where(l => l.Exchange && cat.NinjaTypes.Contains(l.Type) && l.ChaosValue < c.MinChaos && !keep.Contains(l.Name))
                .Select(l => l.Name).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            if (names.Count > 0) result.Add(new HiddenNames(cat.Id, cat.Label, names, false));
        }
        if (c.HideCheapUniques)
        {
            // A filter can't tell uniques apart before identification, only by base: hide a base only when every
            // unique poe.ninja lists on it is cheap.
            var bases = book.Lines
                .Where(l => !l.Exchange && UniqueTypes.Contains(l.Type) && !string.IsNullOrEmpty(l.BaseType))
                .GroupBy(l => l.BaseType!, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Max(l => l.ChaosValue) < c.MinChaos && !g.Any(l => keep.Contains(l.Name)) && !keep.Contains(g.Key))
                .Select(g => g.Key).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            if (bases.Count > 0) result.Add(new HiddenNames("unique", "Unique (theo base)", bases, true));
        }
        return result;
    }

    /// <summary>The extra Hide blocks, one per category.</summary>
    internal static List<string> HideBlocks(IReadOnlyList<HiddenNames> groups, LootFilterConfig c, string league, DateTimeOffset pricesAt)
    {
        var lines = new List<string>
        {
            "#===============================================================================================================",
            $"# poe1: ẩn món dưới {c.MinChaos:0.##} chaos theo giá poe.ninja ({league}, {pricesAt.UtcDateTime:yyyy-MM-dd HH:mm} UTC).",
            "# Các block bên dưới do poe1 thêm vào; phần còn lại của filter giữ nguyên.",
            "#===============================================================================================================",
        };
        foreach (var g in groups)
        {
            lines.Add($"Hide # poe1: {g.Label} < {c.MinChaos:0.##}c");
            if (g.Unique) lines.Add("\tRarity Unique");
            lines.Add("\tBaseType == " + string.Join(' ', g.Names.Select(n => $"\"{n.Replace("\"", "")}\"")));
            if (c.KeepStacksOf > 1 && !g.Unique) lines.Add($"\tStackSize < {c.KeepStacksOf}");
            lines.Add("");
        }
        return lines;
    }

    public async Task<GenerateResult> GenerateAsync(LootFilterConfig? update, bool write, CancellationToken ct)
    {
        if (update is not null) SaveConfig(update);
        var c = Config();
        var doc = LoadSource(c, out var source) ?? throw new InvalidOperationException("Chưa chọn filter gốc.");

        var soundLines = doc.ReplaceSounds(c.Sounds);
        var hiddenCount = 0;
        if (c.HideCheap)
        {
            var book = await _prices.GetAsync(ct);
            var groups = HiddenItems(book, c);
            hiddenCount = groups.Sum(g => g.Names.Count);
            if (groups.Count > 0) doc.InsertBeforeFirstBlock(HideBlocks(groups, c, book.League, book.FetchedAt));
        }
        doc.InsertHeader(new[]
        {
            $"Tạo bởi poe1 từ \"{source!.Name}\" lúc {DateTime.Now:yyyy-MM-dd HH:mm}. Sửa trong tab Loot filter của poe1, đừng sửa file này.",
        });

        var path = OutputPath(c);
        var written = false;
        if (write)
        {
            if (!Directory.Exists(Folder))
                throw new InvalidOperationException($"Không thấy thư mục filter của game: {Folder}. Đặt đúng thư mục trong Cài đặt, hoặc tải file về.");
            await File.WriteAllBytesAsync(path, doc.ToBytes(), ct);
            written = true;
            _lastGenerated = DateTimeOffset.UtcNow.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ");
            _lastError = null;
        }
        return new GenerateResult(path, written, hiddenCount, soundLines, doc.ToString());
    }

    private void OnPricesRefreshed(PriceBook book)
    {
        var c = Config();
        if (!c.AutoRegenerate || c.Source is null || !Directory.Exists(Folder)) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await GenerateAsync(null, write: true, CancellationToken.None);
                _log.LogInformation("Loot filter regenerated after price refresh");
            }
            catch (Exception e)
            {
                _lastError = $"Tự tạo lại filter lỗi: {e.Message}";
                _log.LogWarning("Loot filter auto-regenerate failed: {Message}", e.Message);
            }
        });
    }
}
