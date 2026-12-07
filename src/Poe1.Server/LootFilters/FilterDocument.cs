using System.Text;
using System.Text.RegularExpressions;

namespace Poe1.LootFilters;

/// <summary>One alert sound used in a filter, e.g. built-in sound 3 or a custom file.</summary>
public sealed record SoundUse(string Key, string Label, int Blocks, List<string> Examples);

/// <summary>What to play instead of a sound: built-in "1".."16", "file:name.mp3", or "mute".</summary>
public sealed record SoundReplacement(string Key, string With);

/// <summary>
/// A loot filter as text lines. Changes touch only the lines they must; everything else (layout, colours,
/// comments, line endings, BOM) is written back byte for byte.
/// </summary>
public sealed partial class FilterDocument
{
    private readonly List<string> _lines;
    public string NewLine { get; }
    public bool Bom { get; }

    private FilterDocument(List<string> lines, string newLine, bool bom)
    {
        _lines = lines;
        NewLine = newLine;
        Bom = bom;
    }

    public IReadOnlyList<string> Lines => _lines;

    public static FilterDocument Parse(byte[] bytes)
    {
        var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var text = Encoding.UTF8.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
        return Parse(text, bom);
    }

    public static FilterDocument Parse(string text, bool bom = false)
    {
        var newLine = text.Contains("\r\n") ? "\r\n" : "\n";
        return new FilterDocument(text.Split(newLine).ToList(), newLine, bom);
    }

    public byte[] ToBytes()
    {
        var body = Encoding.UTF8.GetBytes(string.Join(NewLine, _lines));
        return Bom ? new byte[] { 0xEF, 0xBB, 0xBF }.Concat(body).ToArray() : body;
    }

    public override string ToString() => string.Join(NewLine, _lines);

    [GeneratedRegex(@"^\s*(Show|Hide|Minimal)\b", RegexOptions.IgnoreCase)]
    private static partial Regex BlockStart();

    // PlayAlertSound 3 300 · PlayAlertSoundPositional ShChaos · CustomAlertSound "map.mp3" 200 · …Optional
    [GeneratedRegex("""^(\s*)(PlayAlertSound|PlayAlertSoundPositional|CustomAlertSound|CustomAlertSoundOptional)\s+("[^"]*"|\S+)(?:\s+(\d+))?(\s*#.*)?\s*$""", RegexOptions.IgnoreCase)]
    private static partial Regex SoundLine();

    [GeneratedRegex(@"\$type->(\S+)(?:\s+\$tier->(\S+))?")]
    private static partial Regex NeverSinkTags();

    public int BlockCount => _lines.Count(l => BlockStart().IsMatch(l));

    /// <summary>A short description of the block a line belongs to ("currency t1"), from the block's header comment.</summary>
    private string BlockLabel(int lineIndex)
    {
        for (var i = lineIndex; i >= 0; i--)
        {
            if (!BlockStart().IsMatch(_lines[i])) continue;
            var header = _lines[i];
            var tags = NeverSinkTags().Match(header);
            if (tags.Success) return tags.Groups[2].Success ? $"{tags.Groups[1].Value} {tags.Groups[2].Value}" : tags.Groups[1].Value;
            var hash = header.IndexOf('#');
            if (hash >= 0 && header[(hash + 1)..].Trim() is { Length: > 0 } c) return c.Length > 40 ? c[..40] + "…" : c;
            // No comment on the block: use its first BaseType or Class line.
            for (var j = i + 1; j < _lines.Count && !BlockStart().IsMatch(_lines[j]); j++)
            {
                var t = _lines[j].Trim();
                if (t.StartsWith("BaseType", StringComparison.OrdinalIgnoreCase) || t.StartsWith("Class", StringComparison.OrdinalIgnoreCase))
                    return t.Length > 40 ? t[..40] + "…" : t;
            }
            return header.Trim();
        }
        return "";
    }

    private static (string Key, string Label) SoundKey(Match m)
    {
        var command = m.Groups[2].Value;
        var value = m.Groups[3].Value.Trim('"');
        var custom = command.StartsWith("Custom", StringComparison.OrdinalIgnoreCase);
        if (value.Equals("None", StringComparison.OrdinalIgnoreCase)) return ("none", "Tắt âm");
        if (custom) return ($"file:{value}", $"File {value}");
        return ($"builtin:{value}", int.TryParse(value, out _) ? $"Âm số {value}" : $"Âm {value}");
    }

    /// <summary>Every distinct alert sound in the filter, most used first, with a few example blocks.</summary>
    public List<SoundUse> Sounds()
    {
        var uses = new Dictionary<string, (string Label, int Count, List<string> Examples)>();
        for (var i = 0; i < _lines.Count; i++)
        {
            var m = SoundLine().Match(_lines[i]);
            if (!m.Success) continue;
            var (key, label) = SoundKey(m);
            if (key == "none") continue;
            if (!uses.TryGetValue(key, out var u)) u = (label, 0, new List<string>());
            var example = BlockLabel(i);
            if (u.Examples.Count < 4 && example.Length > 0 && !u.Examples.Contains(example)) u.Examples.Add(example);
            uses[key] = (u.Label, u.Count + 1, u.Examples);
        }
        return uses.Select(kv => new SoundUse(kv.Key, kv.Value.Label, kv.Value.Count, kv.Value.Examples))
            .OrderByDescending(s => s.Blocks).ThenBy(s => s.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>Swaps sounds; returns how many lines changed. Volumes and the positional/plain choice are kept.</summary>
    public int ReplaceSounds(IEnumerable<SoundReplacement> replacements)
    {
        var map = replacements.Where(r => !string.IsNullOrWhiteSpace(r.With) && r.With != "keep")
            .GroupBy(r => r.Key).ToDictionary(g => g.Key, g => g.Last().With);
        if (map.Count == 0) return 0;
        var changed = 0;
        for (var i = 0; i < _lines.Count; i++)
        {
            var m = SoundLine().Match(_lines[i]);
            if (!m.Success) continue;
            var (key, _) = SoundKey(m);
            if (!map.TryGetValue(key, out var with)) continue;

            var indent = m.Groups[1].Value;
            var command = m.Groups[2].Value;
            var volume = m.Groups[4].Success ? m.Groups[4].Value : null;
            var comment = m.Groups[5].Value;
            var positional = command.Equals("PlayAlertSoundPositional", StringComparison.OrdinalIgnoreCase);
            string line;
            if (with == "mute")
                line = $"{indent}PlayAlertSound None";
            else if (with.StartsWith("file:"))
                line = $"{indent}CustomAlertSound \"{with[5..]}\"{(volume is null ? "" : " " + volume)}";
            else if (int.TryParse(with, out var id) && id is >= 1 and <= 16)
                line = $"{indent}{(positional ? "PlayAlertSoundPositional" : "PlayAlertSound")} {id}{(volume is null ? "" : " " + volume)}";
            else
                continue;
            _lines[i] = line + comment;
            changed++;
        }
        return changed;
    }

    /// <summary>Puts blocks in front of the filter's first block, so they win over everything in it.</summary>
    public void InsertBeforeFirstBlock(IEnumerable<string> lines)
    {
        var at = _lines.FindIndex(l => BlockStart().IsMatch(l));
        if (at < 0) at = _lines.Count;
        _lines.InsertRange(at, lines);
    }

    /// <summary>A comment line at the very top (after any BOM).</summary>
    public void InsertHeader(IEnumerable<string> comments) => _lines.InsertRange(0, comments.Select(c => "# " + c));
}
