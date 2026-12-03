using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.FileProviders;
using Poe1.Builds;
using Poe1.Infrastructure;
using Poe1.Searches;

namespace Poe1.Tests;

public class SearchRegexTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static List<MapMod> RealMods() =>
        JsonSerializer.Deserialize<List<MapMod>>(Fixture("map-mods.json"), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    /// <summary>How the game would match one search part (case-insensitive regex).</summary>
    private static bool Hits(string token, string itemText) => Regex.IsMatch(itemText, token, RegexOptions.IgnoreCase);

    [Fact]
    public void At_least_matches_exactly_the_numbers_from_n_up()
    {
        for (var n = 1; n <= 999; n++)
        {
            var re = new Regex($"^({SearchRegex.AtLeast(n)})$");
            for (var x = 0; x <= 999; x++)
                Assert.True(re.IsMatch(x.ToString()) == (x >= n), $"n={n} x={x} pattern={SearchRegex.AtLeast(n)}");
        }
        Assert.Equal(@"\d\d\d|9\d|8[5-9]", SearchRegex.AtLeast(85));
    }

    [Fact]
    public void Tokens_pick_out_exactly_the_chosen_real_map_mods()
    {
        var mods = RealMods();
        Assert.True(mods.Count > 150);
        var rng = new Random(7);
        // Item text as the game shows it: the sample roll of every mod plus the other lines on a map.
        string Render(string text) => Regex.Replace(Regex.Replace(text, @"\{\d+(:[^}]*)?\}", "37"), "#", "37");
        var mapLines = MapModData.MapItemText.Select(Render).ToList();

        for (var round = 0; round < 60; round++)
        {
            var chosen = mods.OrderBy(_ => rng.Next()).Take(rng.Next(1, 30)).ToList();
            var rest = mods.Except(chosen).ToList();
            var result = SearchRegex.Tokens(chosen.Select(m => m.Sample).ToList(), rest.Select(m => m.Sample).Concat(MapModData.MapItemText).ToList());

            for (var i = 0; i < chosen.Count; i++)
                Assert.True(result.Tokens.Any(t => Hits(t, chosen[i].Sample)), $"chosen mod not found: {chosen[i].Text} / tokens {string.Join('|', result.Tokens)}");
            var clear = result.Ambiguous.Count == 0;
            foreach (var other in rest.Select(m => m.Sample).Concat(mapLines))
            {
                if (!clear) break; // ambiguous picks may hit their look-alikes; reported as warnings
                Assert.False(result.Tokens.Any(t => Hits(t, other)), $"other line matched: {other} / tokens {string.Join('|', result.Tokens)}");
            }
            Assert.All(result.Tokens, t => Assert.DoesNotMatch(@"[\\()\[\]{}.*+?^$|""]", t));
        }
    }

    [Fact]
    public void Map_regex_combines_avoid_want_and_thresholds()
    {
        var mods = RealMods();
        var reflect = mods.First(m => m.Text.Contains("reflect", StringComparison.OrdinalIgnoreCase) && m.Text.Contains("Physical"));
        var noRegen = mods.First(m => m.Text.Contains("Regenerate", StringComparison.OrdinalIgnoreCase));
        var wanted = mods.First(m => m.Category == "Rewards");

        var r = MapModData.Build(mods, new MapRegexRequest(new() { reflect.Key, noRegen.Key }, new() { wanted.Key }, false, 80, 0, 20));
        Assert.StartsWith("\"!", r.Regex);
        Assert.Contains("\"tity: \\+(\\d\\d\\d|[89]\\d)%\"", r.Regex);
        Assert.Contains("\"size: \\+(\\d\\d\\d|[2-9]\\d)%\"", r.Regex);
        Assert.Equal(r.Regex.Length, r.Length);
        Assert.Empty(r.Warnings);

        // Thresholds behave like the game: "Item Quantity: +85%" passes 80, "+79%" doesn't.
        var quantity = Regex.Match(r.Regex, "\"(tity[^\"]*)\"").Groups[1].Value;
        Assert.Matches(new Regex(quantity, RegexOptions.IgnoreCase), "Item Quantity: +85% (augmented)");
        Assert.DoesNotMatch(new Regex(quantity, RegexOptions.IgnoreCase), "Item Quantity: +79% (augmented)");
        Assert.DoesNotMatch(new Regex(quantity, RegexOptions.IgnoreCase), "Item Rarity: +120% (augmented)");

        var all = MapModData.Build(mods, new MapRegexRequest(null, mods.Where(m => m.Category == "Rewards").Take(3).Select(m => m.Key).ToList(), true, null, null, null));
        Assert.Equal(3, Regex.Matches(all.Regex, "\"[^\"]+\"").Count);

        // Every "must have" mod is its own quoted part, so 40 of them can't fit.
        var huge = MapModData.Build(mods, new MapRegexRequest(null, mods.Select(m => m.Key).Take(40).ToList(), true, null, null, null));
        Assert.Contains(huge.Warnings, w => w.Contains("250"));
    }

    [Fact]
    public void Parses_poeredux_catalog_and_keeps_map_categories()
    {
        const string source = """
            new("a", "#% increased Monster Damage", "45% increased Monster Damage", "Monsters"),
            new("b", "Players Prevent {0:+d}% of Suppressed Spell Damage", "Players Prevent -20% of Suppressed Spell Damage", "Players"),
            new("c", "Casts Ice Nova", "Casts Ice Nova", "Strongbox"),
            """;
        var mods = MapModData.ParseCatalog(source);
        Assert.Equal(new[] { "b", "a" }, mods.Select(m => m.Key)); // Players before Monsters, Strongbox dropped
        Assert.Equal("players prevent #% of suppressed spell damage", SearchRegex.Normalize(mods[0].Text));
    }

    [Fact]
    public void Gem_search_finds_missing_gems_and_no_others()
    {
        using var gems = JsonDocument.Parse(Fixture("gems.json"));
        using var quests = JsonDocument.Parse(Fixture("quests.json"));
        var sold = BuildService.VendorGemNames(gems.RootElement, quests.RootElement);
        Assert.True(sold.Count > 200);
        Assert.Contains("Spell Echo Support", sold);
        Assert.DoesNotContain("Awakened Spell Echo Support", sold);
        var names = sold;
        // Names as PoB gives them (no " Support").
        var missing = new List<string> { "Spell Echo", "Arcane Surge", "Raise Spectre", "Frost Bomb", "Fireball" };
        var strings = BuildService.GemSearch(missing, sold);

        Assert.All(strings, s => Assert.True(s.Length <= SearchRegex.MaxLength));
        var tokens = strings.SelectMany(s => s.Trim('"').Split('|')).ToList();
        foreach (var gem in new[] { "Spell Echo Support", "Arcane Surge Support", "Raise Spectre", "Frost Bomb", "Fireball" })
            Assert.Contains(tokens, t => Hits(t, gem));
        foreach (var other in names.Where(n => !missing.Any(m => n == m || n == m + " Support")))
            Assert.DoesNotContain(tokens, t => Hits(t, other));

        var many = BuildService.GemSearch(names.Take(200).ToList(), names);
        Assert.True(many.Count > 1);
        Assert.All(many, s => Assert.True(s.Length <= SearchRegex.MaxLength));
    }

    [Fact]
    public async Task Map_mod_list_updates_from_poeredux()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        var bundled = Path.Combine(root, "bundled", "regex-data");
        Directory.CreateDirectory(bundled);
        File.WriteAllText(Path.Combine(bundled, "map-mods.json"), Fixture("map-mods.json"));
        File.WriteAllText(Path.Combine(bundled, "version.json"), """{"poeRedux":{"repo":"Gineticus/PoeRedux","commit":"old","date":"2026-11-18T00:00:00Z"},"generatedFrom":"2026-11-18","updatedAt":null}""");
        var files = new WebFiles(new PhysicalFileProvider(Path.Combine(root, "bundled")), new AppPaths(Path.Combine(root, "data")));
        var data = new MapModData(files);

        var catalog = "// Written by tools/ModCatalogGen from the PoE 1 game files on 2026-12-02.\n" + string.Join("\n",
            data.Mods().Select(m => $"new(\"{m.Key}\", \"{m.Text}\", \"{m.Sample}\", \"{m.Category}\"),")) +
            "\nnew(\"brand_new\", \"Area contains a brand new thing\", \"Area contains a brand new thing\", \"Area\"),";
        var handler = new StubHandler(url =>
            url.EndsWith("/commits/HEAD") ? """{"sha":"new","commit":{"committer":{"date":"2026-12-02T00:00:00Z"}}}"""
            : url.Contains("/Gineticus/PoeRedux/new/") ? catalog : null);
        var updater = new MapModsUpdater(new HttpClient(handler), files, data);

        var before = data.Mods().Count;
        var result = await updater.UpdateAsync(CancellationToken.None);
        Assert.True(result.Changed);
        Assert.Equal(before + 1, data.Mods().Count);
        Assert.Equal("2026-12-02", updater.Status().Current.GeneratedFrom);
        Assert.True(updater.Status().IsUpdated);
        Assert.False((await updater.UpdateAsync(CancellationToken.None)).Changed);

        updater.Reset();
        Assert.Equal(before, data.Mods().Count);
    }

    private sealed class StubHandler(Func<string, string?> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = answer(Uri.UnescapeDataString(request.RequestUri!.AbsoluteUri));
            return Task.FromResult(body is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }
}
