using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Poe1.Infrastructure;
using Poe1.LootFilters;
using Poe1.Pricing;

namespace Poe1.Tests;

public class LootFilterTests
{
    private const string Sample =
        "#===== Example filter =====\r\n" +
        "# !! Waypoint c0\r\n" +
        "\r\n" +
        "Show # %D8 $type->currency $tier->t1\r\n" +
        "\tBaseType == \"Mirror of Kalandra\" \"Divine Orb\"\r\n" +
        "\tSetTextColor 255 0 0 255\r\n" +
        "\tPlayAlertSound 6 300\r\n" +
        "\tPlayEffect Red\r\n" +
        "\r\n" +
        "Show # $type->currency $tier->t3\r\n" +
        "\tClass == \"Stackable Currency\"\r\n" +
        "\tPlayAlertSoundPositional 2 200 # quiet\r\n" +
        "\r\n" +
        "Show # $type->maps $tier->t16\r\n" +
        "\tMapTier >= 16\r\n" +
        "\tCustomAlertSound \"map.mp3\" 150\r\n" +
        "\r\n" +
        "Hide\r\n" +
        "\tClass \"Gloves\"\r\n" +
        "\tPlayAlertSound 2 300\r\n";

    [Fact]
    public void Untouched_filter_round_trips_byte_for_byte()
    {
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes(Sample)).ToArray();
        var doc = FilterDocument.Parse(bytes);
        Assert.True(doc.Bom);
        Assert.Equal("\r\n", doc.NewLine);
        Assert.Equal(4, doc.BlockCount);
        Assert.Equal(bytes, doc.ToBytes());
    }

    [Fact]
    public void Lists_sounds_with_their_blocks()
    {
        var sounds = FilterDocument.Parse(Sample).Sounds();
        Assert.Equal(new[] { "builtin:2", "builtin:6", "file:map.mp3" }, sounds.Select(s => s.Key));
        var two = sounds[0];
        Assert.Equal(2, two.Blocks);
        Assert.Equal(new[] { "currency t3", "BaseType == …" }.Length, two.Examples.Count);
        Assert.Equal("currency t3", two.Examples[0]);
        Assert.Equal("Âm số 2", two.Label);
        Assert.Equal(new[] { "currency t1" }, sounds[1].Examples);
    }

    [Fact]
    public void Swaps_only_sound_lines_and_keeps_volume_and_positional()
    {
        var doc = FilterDocument.Parse(Sample);
        var changed = doc.ReplaceSounds(new[]
        {
            new SoundReplacement("builtin:6", "file:divine.mp3"),
            new SoundReplacement("builtin:2", "9"),
            new SoundReplacement("file:map.mp3", "mute"),
            new SoundReplacement("builtin:1", "keep"),
        });
        Assert.Equal(4, changed);
        var expected = Sample
            .Replace("\tPlayAlertSound 6 300", "\tCustomAlertSound \"divine.mp3\" 300")
            .Replace("\tPlayAlertSoundPositional 2 200 # quiet", "\tPlayAlertSoundPositional 9 200 # quiet")
            .Replace("\tCustomAlertSound \"map.mp3\" 150", "\tPlayAlertSound None")
            .Replace("\tClass \"Gloves\"\r\n\tPlayAlertSound 2 300", "\tClass \"Gloves\"\r\n\tPlayAlertSound 9 300");
        Assert.Equal(expected, doc.ToString());
    }

    private static PriceBook Book() => new("Test", DateTimeOffset.UtcNow, 200, new List<NinjaLine>
    {
        new() { Type = "Currency", Name = "Orb of Alteration", ChaosValue = 0.2, Exchange = true },
        new() { Type = "Currency", Name = "Chaos Orb", ChaosValue = 1, Exchange = true },
        new() { Type = "Currency", Name = "Divine Orb", ChaosValue = 200, Exchange = true },
        new() { Type = "DivinationCard", Name = "Rain of Chaos", ChaosValue = 0.5, Exchange = true },
        new() { Type = "Thread", Name = "Abyss Thread", ChaosValue = 4, Exchange = true },
        new() { Type = "UniqueArmour", Name = "Goldrim", BaseType = "Leather Cap", ChaosValue = 1, ListingCount = 50 },
        new() { Type = "UniqueArmour", Name = "Tabula Rasa", BaseType = "Simple Robe", ChaosValue = 5, ListingCount = 50 },
        new() { Type = "UniqueArmour", Name = "Cheap Robe", BaseType = "Simple Robe", ChaosValue = 1, ListingCount = 50 },
    });

    [Fact]
    public void Hides_priced_items_below_the_threshold()
    {
        var config = new LootFilterConfig { MinChaos = 2, AlwaysShow = new() { "rain of chaos" } };
        var groups = LootFilterService.HiddenItems(Book(), config);
        Assert.Equal(new[] { "Chaos Orb", "Orb of Alteration" }, groups.Single(g => g.Category == "currency").Names);
        Assert.DoesNotContain(groups, g => g.Category == "card"); // kept on purpose
        Assert.DoesNotContain(groups, g => g.Category == "unique"); // off by default

        config.HideCheapUniques = true;
        var uniques = LootFilterService.HiddenItems(Book(), config).Single(g => g.Category == "unique");
        Assert.Equal(new[] { "Leather Cap" }, uniques.Names); // Simple Robe also drops Tabula Rasa (5c)

        config.KeepStacksOf = 20;
        var blocks = LootFilterService.HideBlocks(LootFilterService.HiddenItems(Book(), config), config, "Test", DateTimeOffset.UtcNow);
        var text = string.Join("\n", blocks);
        Assert.Contains("Hide # poe1: Currency < 2c\n\tBaseType == \"Chaos Orb\" \"Orb of Alteration\"\n\tStackSize < 20", text);
        Assert.EndsWith("Hide # poe1: Unique (theo base) < 2c\n\tRarity Unique\n\tBaseType == \"Leather Cap\"\n", text);
    }

    [Fact]
    public async Task Generates_a_copy_next_to_the_original()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        var folder = Path.Combine(root, "My Games", "Path of Exile");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "NeverSink.filter"), Sample);
        var paths = new AppPaths(Path.Combine(root, "data"));
        var settings = new SettingsStore(paths);
        settings.Update(s => { s.FilterFolder = folder; s.League = "Test"; });
        var prices = new PriceService(null!, settings, NullLogger<PriceService>.Instance);
        typeof(PriceService).GetField("_book", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(prices, Book());
        var service = new LootFilterService(paths, settings, prices, NullLogger<LootFilterService>.Instance);

        var source = Assert.Single(service.Sources());
        Assert.Equal("local", source.Kind);
        var config = new LootFilterConfig { Source = source.Path, OutputName = "mine", MinChaos = 2, Sounds = new() { new("builtin:6", "1") } };
        var result = await service.GenerateAsync(config, write: true, CancellationToken.None);

        Assert.True(result.Written);
        Assert.Equal(Path.Combine(folder, "mine.filter"), result.Path);
        var output = File.ReadAllText(result.Path);
        Assert.StartsWith("# Tạo bởi poe1", output);
        // Our blocks come before the filter's first block; the original follows unchanged except the swapped sound.
        Assert.True(output.IndexOf("Hide # poe1: Currency", StringComparison.Ordinal) < output.IndexOf("Show # %D8", StringComparison.Ordinal));
        Assert.Contains("\tPlayAlertSound 1 300\r\n", output);
        Assert.Contains("\tSetTextColor 255 0 0 255\r\n", output);
        Assert.Equal(1, result.SoundLines);
        Assert.Equal(3, result.HiddenItems); // Chaos, Alteration, Rain of Chaos

        // The output is not offered as a source for itself.
        Assert.DoesNotContain(service.Sources(), s => s.Path == result.Path);

        // A pasted filter becomes the source.
        var uploaded = service.Upload("pasted.filter", "Show\n\tBaseType == \"Chaos Orb\"\n");
        Assert.Equal("upload", uploaded.Kind);
        Assert.Equal(uploaded.Path, service.Config().Source);
        Assert.Throws<FormatException>(() => service.Upload("x", "not a filter"));
    }
}
