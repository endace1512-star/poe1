using System.Text.RegularExpressions;

namespace Poe1.Searches;

/// <summary>
/// Builds short search strings for the game's search boxes (stash, vendor), which take a case-insensitive regex
/// of up to <see cref="MaxLength"/> characters. Quoted parts must all match; a part starting with ! must not.
/// </summary>
public static partial class SearchRegex
{
    public const int MaxLength = 250;

    /// <summary>Characters a token may contain: none of them mean anything special in a regex.</summary>
    private static bool Plain(char c) => char.IsLetterOrDigit(c) || c is ' ' or '%' or ':' or ',' or '\'' or '-';

    [GeneratedRegex(@"\{\d+(:[^}]*)?\}")]
    private static partial Regex FormatPlaceholder();

    /// <summary>Lower case, and every number or {0:+d} placeholder as '#'.</summary>
    public static string Normalize(string text)
    {
        var t = FormatPlaceholder().Replace(text, "#").ToLowerInvariant();
        return Regex.Replace(t, @"\d+(\.\d+)?", "#");
    }

    public sealed record TokenResult(List<string> Tokens, List<int> Ambiguous);

    /// <summary>
    /// Short pieces of text such that every wanted line contains one of them and no other line contains any.
    /// Lines are normalized (<see cref="Normalize"/>); a piece never spans a number.
    /// Picks pieces that cover several wanted lines at once when that is shorter (greedy set cover).
    /// <see cref="TokenResult.Ambiguous"/> lists wanted lines that can't be told apart from some other line.
    /// </summary>
    public static TokenResult Tokens(IReadOnlyList<string> wanted, IReadOnlyList<string> others, int minLength = 3, int maxLength = 24)
    {
        var want = wanted.Select(Normalize).ToList();
        var other = others.Select(Normalize).Where(o => !want.Contains(o)).ToList();
        bool Valid(string t) => !other.Any(o => o.Contains(t, StringComparison.Ordinal));

        // A few of the shortest valid pieces of each wanted line.
        var pool = new HashSet<string>();
        var ambiguous = new List<int>();
        for (var i = 0; i < want.Count; i++)
        {
            var found = 0;
            var line = want[i];
            for (var len = minLength; len <= Math.Min(maxLength, line.Length) && found < 12; len++)
            {
                for (var start = 0; start + len <= line.Length && found < 12; start++)
                {
                    var t = line.Substring(start, len);
                    if (t[0] == ' ' || t[^1] == ' ' || !t.All(Plain)) continue;
                    if (pool.Contains(t)) { found++; continue; }
                    if (Valid(t)) { pool.Add(t); found++; }
                }
            }
            if (found == 0) ambiguous.Add(i);
        }

        var covers = pool.ToDictionary(t => t, t => Enumerable.Range(0, want.Count).Where(i => want[i].Contains(t, StringComparison.Ordinal)).ToHashSet());
        var uncovered = Enumerable.Range(0, want.Count).Except(ambiguous).ToHashSet();
        var tokens = new List<string>();
        while (uncovered.Count > 0)
        {
            var best = covers
                .Select(kv => (Token: kv.Key, Gain: kv.Value.Count(uncovered.Contains)))
                .Where(x => x.Gain > 0)
                .OrderByDescending(x => (double)x.Gain / (x.Token.Length + 1))
                .ThenBy(x => x.Token.Length)
                .ThenBy(x => x.Token, StringComparer.Ordinal)
                .First();
            tokens.Add(best.Token);
            uncovered.ExceptWith(covers[best.Token]);
        }

        // Lines that can't be told apart still get their longest number-free piece, so they are at least found.
        foreach (var i in ambiguous)
        {
            var piece = want[i].Split('#').Select(p => new string(p.Where(Plain).ToArray()).Trim()).OrderByDescending(p => p.Length).First();
            if (piece.Length > 0 && !tokens.Contains(piece)) tokens.Add(piece);
        }
        return new TokenResult(tokens, ambiguous);
    }

    /// <summary>A regex for whole numbers ≥ <paramref name="n"/> (up to three digits): 85 → "\d\d\d|9\d|8[5-9]".</summary>
    public static string AtLeast(int n)
    {
        n = Math.Clamp(n, 0, 999);
        if (n == 0) return @"\d+";
        var s = n.ToString();
        var parts = new List<string>();
        // Numbers with more digits than n.
        if (s.Length == 1) parts.Add(@"\d\d\d?");
        else if (s.Length == 2) parts.Add(@"\d\d\d");
        for (var i = 0; i < s.Length; i++)
        {
            var d = s[i] - '0';
            // When only zeros follow (or this is the last digit) this digit itself is included: 80 → [89]\d.
            var inclusive = s[(i + 1)..].All(c => c == '0');
            var from = inclusive ? d : d + 1;
            if (from <= 9)
            {
                var digit = from == 9 ? "9" : from == 8 ? "[89]" : from == 0 ? @"\d" : $"[{from}-9]";
                parts.Add(s[..i] + digit + string.Concat(Enumerable.Repeat(@"\d", s.Length - i - 1)));
            }
            if (inclusive) break;
        }
        return string.Join('|', parts);
    }

    /// <summary>One quoted search part; "!" makes it a "must not match" part.</summary>
    public static string Quote(IEnumerable<string> alternatives, bool negate = false) =>
        $"\"{(negate ? "!" : "")}{string.Join('|', alternatives)}\"";
}
