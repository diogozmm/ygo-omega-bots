using BotTest.Decks;
using BotTest.Web;
using Microsoft.Extensions.Configuration;
using System.Text.Json;

int count = 0;
void Check(bool passed, string label)
{
    if (!passed) throw new Exception(label);
    count++;
    Console.WriteLine("   PASS  " + label);
}
void Reject(Action action, string label)
{
    try { action(); }
    catch (Exception e) when (e is FormatException or InvalidDataException or ArgumentException)
    {
        Check(true, label);
        return;
    }
    throw new Exception(label);
}

var root = Directory.CreateTempSubdirectory("omega-lists-");
try
{
    var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["DeckLibraryPath"] = root.FullName }).Build();
    var index = new CardIndex();
    var lib = new DeckLibrary(index, config);
    foreach (var def in DeckCatalog.Definitions)
    {
        var list = DeckList.Parse(def.Hash, id => index.Card(id).Extra);
        var result = lib.Review(def, list);
        Check(result.Errors.Count == 0, def.DeckName + " validates");
        foreach (var code in new[] { result.Omega, result.Ydke })
        {
            var restored = lib.Preview(def.DeckId, new(null, null, code, null)).List;
            Check(restored.Main.SequenceEqual(list.Main) && restored.Extra.SequenceEqual(list.Extra) &&
                restored.Side.SequenceEqual(list.Side), def.DeckName + " round-trip " + code[..5]);
        }
        Check(DeckHash.Decode(DeckCatalog.CreateBot(def, list, index).DeckHash).MainAndExtra.SequenceEqual(list.Main.Concat(list.Extra)),
            def.DeckName + " wrapper uses editor list");
        if (def.Genesys)
            Check(result.Points == (def.DeckId == "AngelechyGenesys" ? 97 : 100), def.DeckName + " includes Side");
    }

    const string key = "AngelechyGenesys";
    var bot = DeckCatalog.Definitions.Single(d => d.DeckId == key);
    var original = DeckList.Parse(bot.Hash, i => index.Card(i).Extra);
    var edited = original with { Main = original.Main.Skip(1).ToArray() };
    string Save(DeckList list)
    {
        var state = lib.Change(key, new(list, "Teste", null, null), false);
        return JsonSerializer.SerializeToElement(state).GetProperty("Versions")[1].GetProperty("Id").GetString()!;
    }
    void Use(string id) => lib.Change(key, new(null, null, null, id), true);
    var version = Save(edited);
    Check(lib.Snapshot(key).Create().DeckHash == bot.Hash, "save does not activate");
    Use(version);
    lib = new DeckLibrary(index, config);
    var captured = lib.Snapshot(key);
    Check(captured.Create().DeckHash == edited.Omega(), "active deck survives a restart");
    Use("original");
    Check(lib.Snapshot(key).Create().DeckHash == bot.Hash && captured.Create().DeckHash == edited.Omega(),
        "restoring the original does not change a queued duel");
    Use(version);
    var invalid = Save(edited with { Main = edited.Main.Skip(1).ToArray() });
    Reject(() => Use(invalid), "short drafts cannot be activated");
    Check(lib.Snapshot(key).Create().DeckHash == edited.Omega(), "failure preserves the selected version");
    lib.Override(new(edited.Main[0], 100));
    lib = new DeckLibrary(index, config);
    Reject(() => lib.Snapshot(key), "persisted correction above cap blocks a new duel");
    lib.Override(new(edited.Main[0], null));
    Check(lib.Snapshot(key).Create().DeckHash == edited.Omega(), "restoring points re-enables the list");
    Check(index.Card(14558128).Original == 14558127 && index.Card(46986414).Original == 46986414, "alternate art IDs map to bot codes");
    Check(lib.Review(bot, edited with { Side = [14558127,14558128,14558127,14558128] }).Errors.Any(x => x.Contains("3 cópias")), "shared copy limit for different art");
    Check(lib.Review(bot, edited with { Side = [22125101] }).Errors.Any(x => x.Contains("Link")), "Genesys restrictions include Side");
    Reject(() => lib.Preview(key, new(null,null,"ydke://AA==!!!",null)), "malformed YDKE");
    Reject(() => lib.Preview(key, new(null,null,"invalid",null)), "malformed Omega");
    Reject(() => lib.Get("../unknown"), "reject unregistered deck");
    Reject(() => index.ParsePoints("<html/>"), "reject incomplete update");
    Console.WriteLine($"{count} checks passed.");
}
finally { root.Delete(true); }
