using System.Text.Json;
using BotTest.Decks;
using OmegaBotWrapper;

namespace BotTest.Web;

public record SavedDeck(string Id, string Name, DateTimeOffset Created, DeckList List);
public record DeckHistory(string Active, SavedDeck[] Versions);
public record DeckEdit(DeckList? List, string? Name, string? Code, string? Version);
public record PointEdit(int Id, int? Points);
public record DeckReview(DeckList List, int Points, List<string> Errors, string Ydke, string Omega);

public sealed class DeckLibrary
{
    readonly object sync = new();
    readonly string directory;
    readonly CardIndex index;
    PointTable points;
    readonly Dictionary<string, DeckDefinition> definitions = DeckCatalog.Definitions.ToDictionary(d => d.DeckId);
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 2_000_000 };

    public DeckLibrary(CardIndex index, IConfiguration config)
    {
        this.index = index;
        directory = config["DeckLibraryPath"] ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OmegaBot", "Decklists");
        Directory.CreateDirectory(directory);
        points = Read<PointTable>("points") ?? index.BuiltIn();
    }

    T? Read<T>(string key) where T : class
    {
        var path = Path.Combine(directory, key + ".json");
        return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ?? throw new InvalidDataException() : null;
    }

    void Write<T>(string key, T value)
    {
        var path = Path.Combine(directory, key + ".json");
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(value));
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    DeckDefinition Definition(string id) => definitions.GetValueOrDefault(id) ?? throw new ArgumentException("Bot desconhecido.");

    DeckHistory History(DeckDefinition def)
    {
        var data = Read<DeckHistory>(def.DeckId) ?? new("original", []);
        var original = new SavedDeck("original", "Original do bot", DateTimeOffset.MinValue,
            DeckList.Parse(def.Hash, id => index.Card(id).Extra));
        return data with { Versions = [original, .. data.Versions] };
    }

    public DeckReview Review(DeckDefinition def, DeckList list)
    {
        list.Check();
        var errors = new List<string>();
        var cards = list.Cards().Select(index.Card).ToArray();
        bool speed = def.FormatId == "SpeedDuel", rush = def.FormatId == "RushDuel";
        int main = list.Main.Count(i => index.Card(i).Zone != "skill");
        if (speed ? main is < 20 or > 30 : main is < 40 or > 60)
            errors.Add(speed ? "Use de 20 a 30 cartas no Main, além da habilidade." : "Use de 40 a 60 cartas no Main.");
        if (list.Extra.Length > (speed ? 6 : 15) || list.Side.Length > (speed ? 6 : 15))
            errors.Add(speed ? "Extra e Side aceitam até 6 cartas cada." : "Extra e Side aceitam até 15 cartas cada.");
        if (list.Main.Any(i => index.Card(i).Extra) || list.Extra.Any(i => index.Card(i).Zone is not "unknown" && !index.Card(i).Extra))
            errors.Add("Verifique as cartas do Main e do Extra. Há cartas na seção errada.");
        if (!speed && cards.Any(c => c.Zone == "skill")) errors.Add("Habilidades são exclusivas de Speed Duel.");
        if (cards.Any(c => c.Zone == "unknown" && !(rush && c.Id is >= 120000000 and < 121000000)))
            errors.Add("Há códigos fora do catálogo. Verifique as cartas antes de ativar.");
        foreach (var group in cards.GroupBy(c => c.Original).Where(g => g.Count() > 3))
            errors.Add($"{group.First().Name} excede 3 cópias entre as seções.");
        var table = Volatile.Read(ref points);
        int total = def.Genesys ? cards.Sum(c => table.Cost(c.Original)) : 0;
        if (def.Genesys && cards.Any(c => c.Restricted)) errors.Add("Genesys não permite Link ou Pêndulo.");
        if (total > 100) errors.Add($"Remova {total - 100} ponto(s) para respeitar o teto Genesys de 100.");
        return new(list, total, errors, list.Ydke(), list.Omega());
    }

    public DeckReview Preview(string id, DeckEdit edit)
    {
        var def = Definition(id);
        var list = edit.Code is null ? edit.List : DeckList.Parse(edit.Code, i => index.Card(i).Extra);
        return Review(def, list ?? throw new ArgumentException("Informe a lista."));
    }

    public object Get(string id)
    {
        lock (sync)
        {
            var def = Definition(id);
            var history = History(def);
            return new { def.DeckName, def.Genesys, def.FormatId, history.Active, history.Versions,
                Known = DeckCatalog.KnownCards(def, index), Points = def.Genesys ? points : null };
        }
    }

    public object Change(string id, DeckEdit edit, bool activate)
    {
        lock (sync)
        {
            var def = Definition(id);
            var history = History(def);
            var versions = history.Versions.Skip(1).ToList();
            string active = history.Active;
            if (activate)
            {
                var target = history.Versions.FirstOrDefault(v => v.Id == edit.Version) ?? throw new ArgumentException("Versão desconhecida.");
                Validate(def, target.List);
                active = target.Id;
            }
            else
            {
                var name = edit.Name?.Trim();
                if (string.IsNullOrEmpty(name) || name.Length > 64) throw new ArgumentException("Nomeie a versão com até 64 caracteres.");
                var list = Preview(id, edit).List;
                versions.Insert(0, new(Guid.NewGuid().ToString("N"), name, DateTimeOffset.UtcNow, list));
            }
            Write(def.DeckId, new DeckHistory(active, versions.ToArray()));
            return Get(id);
        }
    }

    void Validate(DeckDefinition def, DeckList list)
    {
        var review = Review(def, list);
        if (review.Errors.Count > 0) throw new ArgumentException(string.Join(" ", review.Errors));
    }

    public (string Name, Func<DuelBotWrapper> Create) Snapshot(string id)
    {
        lock (sync)
        {
            var def = Definition(id);
            var history = History(def);
            var current = history.Versions.Single(v => v.Id == history.Active);
            if (def.Genesys || current.Id != "original") Validate(def, current.List);
            return (current.Name, current.Id == "original" ? def.Factory : () => DeckCatalog.CreateBot(def, current.List, index));
        }
    }

    public PointTable Override(PointEdit edit)
    {
        lock (sync)
        {
            if (!index.Cards.TryGetValue(edit.Id, out var card) || edit.Points is < 0 or > 100)
                throw new ArgumentException("Use um valor inteiro de 0 a 100 para uma carta do catálogo.");
            var overrides = new Dictionary<int,int>(points.Overrides);
            if (edit.Points is int n) overrides[card.Original] = n;
            else overrides.Remove(card.Original);
            return Commit(points with { Overrides = overrides });
        }
    }

    PointTable Commit(PointTable next)
    {
        Write("points", next);
        Volatile.Write(ref points, next);
        return next;
    }

    public async Task<PointTable> Refresh(CancellationToken token)
    {
        var values = index.ParsePoints(await http.GetStringAsync(CardIndex.Source, token));
        lock (sync) return Commit(new(DateTime.Today.ToString("yyyy-MM-dd"), values, points.Overrides));
    }
}
