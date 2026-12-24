using BotTest.Decks;
using BotTest.Game.AI.Bots.MasterDuel.Angelechy;
using BotTest.Game.AI.Bots.MasterDuel.Blitzclique;
using BotTest.Game.AI.Bots.MasterDuel.BlueEyes;
using BotTest.Game.AI.Bots.MasterDuel.DarkMagician;
using BotTest.Game.AI.Bots.MasterDuel.DarkMagicianGirls;
using BotTest.Game.AI.Bots.MasterDuel.Elfnote;
using BotTest.Game.AI.Bots.MasterDuel.HandTraps;
using BotTest.Game.AI.Bots.MasterDuel.PowerPatron;
using BotTest.Game.AI.Bots.MasterDuel.SwordSoul;
using BotTest.Game.AI.Bots.RushDuel.SevensRoad;
using BotTest.Game.AI.Bots.SpeedDuel.Amazoness;
using BotTest.Game.AI.Bots.SpeedDuel.MachineAngelAscension;
using BotTest.Game.AI.Bots.SpeedDuel.SuperDuck;
using BotTest.Game.AI.Heuristics;
using OmegaBotWrapper;
using OmegaBotWrapper.Heuristics;

namespace BotTest.Web;

public static class DeckCatalog
{
    public static readonly IReadOnlyList<DeckDefinition> Definitions =
    [
        CreateBrain("MasterDuel", "Master Duel", MasterDuelDeck.BlueEyes.ToString(), DeckManager.GetDeckName(MasterDuelDeck.BlueEyes), DeckManager.GetDeckHash(MasterDuelDeck.BlueEyes), () => new BlueEyesBotBrain(new WindBotInspiredCardEvaluator(), new DefaultBoardEvaluator())),
        CreateBrain("MasterDuel", "Master Duel", MasterDuelDeck.Blitzclique.ToString(), DeckManager.GetDeckName(MasterDuelDeck.Blitzclique), DeckManager.GetDeckHash(MasterDuelDeck.Blitzclique), () => new BlitzcliqueBotBrain(new WindBotInspiredCardEvaluator(), new DefaultBoardEvaluator())),
        CreateBrain("MasterDuel", "Master Duel", MasterDuelDeck.BlitzcliqueGenesys.ToString(), DeckManager.GetDeckName(MasterDuelDeck.BlitzcliqueGenesys), DeckManager.GetDeckHash(MasterDuelDeck.BlitzcliqueGenesys), () => new BlitzcliqueBotBrain(new WindBotInspiredCardEvaluator(), new DefaultBoardEvaluator(), variant: BlitzcliqueVariant.Genesys)),
        CreateBrain("MasterDuel", "Master Duel", MasterDuelDeck.Angelechy.ToString(), DeckManager.GetDeckName(MasterDuelDeck.Angelechy), DeckManager.GetDeckHash(MasterDuelDeck.Angelechy), () => new AngelechyBotBrain(new WindBotInspiredCardEvaluator(), new DefaultBoardEvaluator())),
        CreateBrain("MasterDuel", "Master Duel", MasterDuelDeck.AngelechyGenesys.ToString(), DeckManager.GetDeckName(MasterDuelDeck.AngelechyGenesys), DeckManager.GetDeckHash(MasterDuelDeck.AngelechyGenesys), () => new AngelechyBotBrain(new WindBotInspiredCardEvaluator(), new DefaultBoardEvaluator(), variant: AngelechyVariant.Genesys)),
        CreateBrain("MasterDuel", "Master Duel", MasterDuelDeck.PowerPatron.ToString(), DeckManager.GetDeckName(MasterDuelDeck.PowerPatron), DeckManager.GetDeckHash(MasterDuelDeck.PowerPatron), () => new PowerPatronBotBrain(new WindBotInspiredCardEvaluator(), new DefaultBoardEvaluator())),
        CreateBrain("MasterDuel", "Master Duel", MasterDuelDeck.ArsMagnaElfnote.ToString(), DeckManager.GetDeckName(MasterDuelDeck.ArsMagnaElfnote), DeckManager.GetDeckHash(MasterDuelDeck.ArsMagnaElfnote), () => new ElfnoteBotBrain(new WindBotInspiredCardEvaluator(), new DefaultBoardEvaluator())),
        CreateBrain("MasterDuel", "Master Duel", MasterDuelDeck.DarkMagicianGirlsGenesys.ToString(), DeckManager.GetDeckName(MasterDuelDeck.DarkMagicianGirlsGenesys), DeckManager.GetDeckHash(MasterDuelDeck.DarkMagicianGirlsGenesys), () => new DmgBotBrain(new WindBotInspiredCardEvaluator(), new DefaultBoardEvaluator(), variant: DmgVariant.Genesys)),
        CreateBrain("MasterDuel", "Master Duel", MasterDuelDeck.DarkMagician.ToString(), DeckManager.GetDeckName(MasterDuelDeck.DarkMagician), DeckManager.GetDeckHash(MasterDuelDeck.DarkMagician), () => new DarkMagicianBotBrain(new WindBotInspiredCardEvaluator(), new DefaultBoardEvaluator())),
        CreateBrain("MasterDuel", "Master Duel", MasterDuelDeck.SwordSoul.ToString(), DeckManager.GetDeckName(MasterDuelDeck.SwordSoul), DeckManager.GetDeckHash(MasterDuelDeck.SwordSoul), () => new SwordSoulBotBrain(new WindBotInspiredCardEvaluator(), new DefaultBoardEvaluator())),
        CreateBrain("MasterDuel", "Master Duel", MasterDuelDeck.HandTraps.ToString(), DeckManager.GetDeckName(MasterDuelDeck.HandTraps), DeckManager.GetDeckHash(MasterDuelDeck.HandTraps), () => new HandTrapsBotBrain(new WindBotInspiredCardEvaluator(), new DefaultBoardEvaluator())),
        CreateBrain("SpeedDuel", "Speed Duel", SpeedDuelDeck.SuperDuck.ToString(), DeckManager.GetDeckName(SpeedDuelDeck.SuperDuck), DeckManager.GetDeckHash(SpeedDuelDeck.SuperDuck), () => new SuperDuckBotBrain(new WindBotInspiredCardEvaluator(), new DefaultBoardEvaluator())),
        CreateBrain("SpeedDuel", "Speed Duel", SpeedDuelDeck.MachineAngelAscension.ToString(), DeckManager.GetDeckName(SpeedDuelDeck.MachineAngelAscension), DeckManager.GetDeckHash(SpeedDuelDeck.MachineAngelAscension), () => new MachineAngelAscensionBotBrain(new WindBotInspiredCardEvaluator(), new DefaultBoardEvaluator())),
        CreateBrain("SpeedDuel", "Speed Duel", SpeedDuelDeck.Amazoness.ToString(), DeckManager.GetDeckName(SpeedDuelDeck.Amazoness), DeckManager.GetDeckHash(SpeedDuelDeck.Amazoness), () => new AmazonessBotBrain(new WindBotInspiredCardEvaluator(), new DefaultBoardEvaluator())),
        CreateBrain("RushDuel", "Rush Duel", RushDuelDeck.SevensRoad.ToString(), DeckManager.GetDeckName(RushDuelDeck.SevensRoad), DeckManager.GetDeckHash(RushDuelDeck.SevensRoad), () => new SevensRoadBotBrain(new WindBotInspiredCardEvaluator(), new DefaultBoardEvaluator())),
        CreateBrain("RushDuel", "Rush Duel", RushDuelDeck.CustomRushDeck.ToString(), DeckManager.GetDeckName(RushDuelDeck.CustomRushDeck), DeckManager.GetDeckHash(RushDuelDeck.CustomRushDeck), () => new SevensRoadBotBrain(new WindBotInspiredCardEvaluator(), new DefaultBoardEvaluator())),
    ];

    public static IReadOnlyList<FormatOption> GetFormatOptions()
    {
        return Definitions
            .GroupBy(definition => new { definition.FormatId, definition.FormatName })
            .Select(group => new FormatOption(
                group.Key.FormatId,
                group.Key.FormatName,
                group.Select(definition => new DeckOptionDto(definition.DeckId, definition.DeckName, definition.AssetDeckId)).ToArray()))
            .ToArray();
    }

    public static DuelBotWrapper CreateBot(string formatId, string deckId)
    {
        var definition = Definitions.FirstOrDefault(item =>
            item.FormatId.Equals(formatId, StringComparison.OrdinalIgnoreCase) &&
            item.DeckId.Equals(deckId, StringComparison.OrdinalIgnoreCase));

        if (definition is null)
            throw new InvalidOperationException($"No bot implementation found for format '{formatId}' and deck '{deckId}'.");

        return definition.Factory();
    }

    // Each duel receives an isolated copy. Never mutate the shared Advanced/Genesys defaults.
    public static DuelBotWrapper CreateBot(DeckDefinition def, DeckList list, CardIndex cards)
    {
        Dictionary<int, int> Counts(int[] section) => section.GroupBy(id => cards.Card(id).Original)
            .ToDictionary(group => group.Key, group => group.Count());
        var main = Counts(list.Main);
        var extra = Counts(list.Extra);
        var evaluator = new WindBotInspiredCardEvaluator();
        var board = new DefaultBoardEvaluator();
        IBotBrain brain = def.DeckId switch
        {
            "Angelechy" or "AngelechyGenesys" => new AngelechyBotBrain(evaluator, board, variant:
                (def.Genesys ? AngelechyVariant.Genesys : AngelechyVariant.Advanced) with { MainDeck = main, ExtraDeck = extra }),
            "Blitzclique" or "BlitzcliqueGenesys" => new BlitzcliqueBotBrain(evaluator, board, variant:
                (def.Genesys ? BlitzcliqueVariant.Genesys : BlitzcliqueVariant.Advanced) with { MainDeck = main }),
            "ArsMagnaElfnote" => new ElfnoteBotBrain(evaluator, board, variant: ElfnoteVariant.Advanced with { MainDeck = main, ExtraDeck = extra }),
            "PowerPatron" => new PowerPatronBotBrain(evaluator, board, variant: PowerPatronVariant.Advanced with { MainDeck = main, ExtraDeck = extra }),
            "DarkMagicianGirlsGenesys" => new DmgBotBrain(evaluator, board, variant:
                DmgVariant.Genesys with { MainDeck = main, ExtraDeck = extra, SideDeck = Counts(list.Side) }),
            _ => def.BrainFactory()
        };
        return new DuelBotWrapper(def.DeckName, list.Omega(), brain);
    }

    public static HashSet<int> KnownCards(DeckDefinition def, CardIndex index)
    {
        Type? type = def.DeckId switch
        {
            "Angelechy" or "AngelechyGenesys" => typeof(AngelechyCardId),
            "Blitzclique" or "BlitzcliqueGenesys" => typeof(BlitzcliqueCardId),
            "DarkMagicianGirlsGenesys" => typeof(DmgCardId),
            "ArsMagnaElfnote" => typeof(ElfnoteCardId),
            "PowerPatron" => typeof(PowerPatronCardId),
            "BlueEyes" => typeof(BlueEyesCardId),
            "HandTraps" => typeof(HandTrapsCardId),
            "SwordSoul" => typeof(SwordSoulCardId),
            "SuperDuck" => typeof(SuperDuckCardId),
            "MachineAngelAscension" => typeof(MachineAngelAscensionCardId),
            "Amazoness" => typeof(AmazonessCardId),
            _ => null
        };
        return type?.GetFields().Where(f => f.IsLiteral && f.FieldType == typeof(int))
            .Select(f => index.Card((int)f.GetRawConstantValue()!).Original).ToHashSet() ?? new();
    }

    private static DeckDefinition CreateBrain(
        string formatId,
        string formatName,
        string deckId,
        string deckName,
        string deckHash,
        Func<IBotBrain> brainFactory) =>
        new(formatId, formatName, deckId, deckName, deckId, deckHash, brainFactory);
}

public sealed record DeckDefinition(
    string FormatId,
    string FormatName,
    string DeckId,
    string DeckName,
    string AssetDeckId,
    string Hash,
    Func<IBotBrain> BrainFactory)
{
    public bool Genesys => DeckId.EndsWith("Genesys");
    public DuelBotWrapper Factory() => new(DeckName, Hash, BrainFactory());
}
