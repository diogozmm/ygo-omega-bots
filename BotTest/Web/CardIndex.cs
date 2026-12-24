using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Globalization;

namespace BotTest.Web;

public record CardInfo(int Id, int Original, string Zone, string Name)
{
    public bool Extra => Zone.StartsWith("extra");
    public bool Restricted => Zone.EndsWith("restricted");
}

public record PointTable(string Date, Dictionary<int, int> Values, Dictionary<int, int> Overrides)
{
    public int Cost(int original) => Overrides.GetValueOrDefault(original, Values.GetValueOrDefault(original));
}

public sealed class CardIndex
{
    public const string Source = "https://www.yugioh-card.com/en/genesys/";
    static IEnumerable<string[]> Rows(string file)
    {
        using var reader = new StreamReader(typeof(CardIndex).Assembly.GetManifestResourceStream($"BotTest.Decks.{file}.tsv")!);
        while (reader.ReadLine() is { } line) yield return line.Split('\t');
    }

    public readonly Dictionary<int, CardInfo> Cards = Rows("cards").Select(c => new CardInfo(int.Parse(c[0]), int.Parse(c[1]), c[2], c[3])).ToDictionary(c => c.Id);
    public CardInfo Card(int id) => Cards.TryGetValue(id, out var c) ? c : new(id, id, "unknown", $"Carta #{id}");
    public PointTable BuiltIn() => new("2026-12-23", Rows("genesys").ToDictionary(x => int.Parse(x[0]), x => int.Parse(x[1])), new());

    static string Key(string text) => string.Concat(text.ToLowerInvariant().Replace('ω','o')
        .Normalize(NormalizationForm.FormKD).Where(char.IsAsciiLetterOrDigit));

    public Dictionary<int,int> ParsePoints(string html)
    {
        var names = Cards.Values.GroupBy(c => Key(c.Name)).ToDictionary(g => g.Key, g => g.Select(c => c.Original).Distinct().ToArray());
        var table = Regex.Match(html, """<table id="tablepress-genesys".*?</table>""", RegexOptions.Singleline, TimeSpan.FromSeconds(2));
        var result = new Dictionary<int,int>();
        foreach (Match row in Regex.Matches(table.Value, """<tr\b[^>]*>.*?</tr>""", RegexOptions.Singleline))
        {
            var cells = Regex.Matches(row.Value, """<td\b[^>]*>(.*?)</td>""", RegexOptions.Singleline);
            if (cells.Count == 0) continue;
            if (cells.Count != 2 || !int.TryParse(cells[1].Groups[1].Value.Trim(), out int value) || value is < 0 or > 100)
                throw new FormatException("Tabela de pontos inválida.");
            string name = WebUtility.HtmlDecode(cells[0].Groups[1].Value.Trim());
            if (!names.TryGetValue(Key(name), out var ids) || ids.Length != 1 || !result.TryAdd(ids[0], value))
                throw new FormatException($"Carta não identificada na tabela da Konami ({name}).");
        }
        if (result.Count < 500) throw new FormatException("Tabela incompleta.");
        return result;
    }
}
