using BotTest.Game.AI.Opponent;
using BotTest.Game.AI.Bots.MasterDuel.Blitzclique;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.PowerPatron.PowerPatronCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.PowerPatron
{
    public static class PowerPatronNames
    {
        private static readonly Dictionary<int, string> Own = new()
        {
            [Graflare] = "Artmage Graflare", [Finmel] = "Artmage Finmel", [ArtmagePowerPatron] = "Artmage Power Patron",
            [Vidolium] = "Vidolium", [Nervedo] = "Nervedo", [Jupredo] = "Jupredo", [Junoldo] = "Junoldo",
            [MediusThePure] = "Medius the Pure", [TheorealizedMedius] = "Theorealized Medius",
            [ArsFinite] = "Ars Magna Finite", [ArsDivision] = "Ars Magna Division", [ArsCorruption] = "Ars Magna Corruption",
            [Acropolis] = "Artmage Acropolis", [Vandalism] = "Artmage Vandalism", [Citrinitas] = "Ars Magna Citrinitas",
            [PastLull] = "Theorealize Past Lull", [Theorealize] = "Theorealize", [Terminus] = "Terminus", [PendulumTreasure] = "Pendulum Treasure",
            [InfiniteImpermanence] = "Infinite Impermanence", [Philosophorum] = "Ars Magna Philosophorum", [Impasto] = "Artmage Impasto",
            [MulcharmyFuwalos] = "Mulcharmy Fuwalos", [AshBlossom] = "Ash Blossom", [AshBlossomAlt] = "Ash Blossom", [GhostOgre] = "Ghost Ogre", [DrollAndLockBird] = "Droll & Lock Bird",
            [NonFinito] = "Artmage Non-Finito", [ArtmageDiactorus] = "Artmage Diactorus", [Nerva] = "Nerva", [Dragostapelia] = "Predaplant Dragostapelia",
            [TitanicGalaxy] = "Titanic Galaxy", [DoomZBreakDiactorus] = "DoomZ Break - Diactorus", [Graflareio] = "DoomZ Graflareio",
            [GustavRocket] = "Gustav Rocket", [GustavMax] = "Gustav Max", [Junora] = "Junora", [PurificationPowerPatron] = "Purification Power Patron",
            [Mediclius] = "Mediclius", [BeyondThePendulum] = "Beyond the Pendulum", [SpLittleKnight] = "S:P Little Knight"
        };

        public static string Of(int id) => Own.TryGetValue(id, out var name) ? name : OpponentKnowledge.NameOf(id);
    }

    public sealed partial class PowerPatronBotBrain
    {
        /// <summary>How much a public opponent card matters (0 = nothing, 10 = must answer).</summary>
        private double ThreatOf(DynamicCard card, View view)
        {
            if (card.ID == 0)
                return (card.CurrentCoordinates.Location & (byte)CardLocation.SpellZone) != 0 ? 4.5 : 3.5; // set card: unknown
            int id = card.Alias != 0 && OpponentKnowledge.TryGet(card.Alias, out _) ? card.Alias : card.ID;
            double value;
            if (OpponentKnowledge.TryGet(id, out var info))
                value = info.Value;
            else if (card.HasType(CardType.Monster))
                value = card.IsExtraCard() ? 5.5 : 3.5;
            else
                value = card.HasType(CardType.Continuous) || card.HasType(CardType.Field) ? 4.5 : 3;
            if (card.IsDisabled())
                value -= 2;
            if (card.HasType(CardType.Monster) && card.Attack >= 2500)
                value += 0.5;
            return Math.Max(0, value);
        }

        private double OppFieldThreat(View view) => view.OppField.Sum(card => ThreatOf(card, view));

        /// <summary>Value of keeping one of our cards where it is (low = good cost / material / discard).</summary>
        private double KeepValue(DynamicCard card, View view, BotStateHeader header)
        {
            int id = OwnId(card);
            bool inHand = (card.CurrentCoordinates.Location & (byte)CardLocation.Hand) != 0;
            bool onField = (card.CurrentCoordinates.Location & (byte)CardLocation.MonsterZone) != 0;

            if (!IsMine(card))
                return 0;

            if (inHand)
            {
                return id switch
                {
                    AshBlossom or AshBlossomAlt => 7,
                    InfiniteImpermanence => 7,
                    GhostOgre => 6,
                    DrollAndLockBird => _wentFirst == true ? 6.5 : 5,
                    MulcharmyFuwalos => view.MyField.Any() || _wentFirst == true && IsMyTurn(header) ? 2.5 : 6,
                    Impasto => 6.5,
                    MediusThePure => Used(MediusThePure, 0) ? 3 : 9,
                    TheorealizedMedius => 6,
                    ArtmagePowerPatron => 6,
                    Vidolium => 5.5,
                    Nervedo or Jupredo or Junoldo => 4.5,
                    ArsFinite or ArsCorruption or ArsDivision => Used(id, 0) ? 3.5 : 6.5, // the banish effect is a search / summon still to use
                    Graflare or Finmel => 4.5,
                    Terminus or Vandalism or Citrinitas or PastLull => 5,
                    PendulumTreasure => Used(PendulumTreasure, 0) ? 1 : 4.5,
                    Theorealize => 2,
                    Acropolis => view.HasFieldSpell ? 1.5 : 3.5,
                    Philosophorum => 3.5,
                    _ => 3
                };
            }

            if (onField)
            {
                return id switch
                {
                    GustavRocket => 9,
                    Nerva => 9,
                    NonFinito => Used(NonFinito, 1) ? 5 : 8.5,
                    ArtmageDiactorus => 8,
                    Mediclius => 9,
                    Junora => 6,
                    Dragostapelia => 7,
                    SpLittleKnight => 6,
                    TitanicGalaxy => 6.5,
                    GustavMax => 4,
                    Finmel or Graflare => 5.5,
                    ArtmagePowerPatron => Used(ArtmagePowerPatron, 0) ? 2.5 : 7,
                    Nervedo => Used(Nervedo, 1) ? 1.5 : 4,
                    Jupredo or Junoldo => 1.5,
                    MediusThePure => Used(MediusThePure, 0) ? 2 : 6,
                    TheorealizedMedius => Used(TheorealizedMedius, 1) ? 2 : 5,
                    BeyondThePendulum => Used(BeyondThePendulum, 0) ? 1.5 : 4,
                    PurificationPowerPatron => Used(PurificationPowerPatron, 0) ? 2.5 : 4,
                    ArsFinite or ArsDivision or ArsCorruption => 3,
                    DoomZBreakDiactorus or Graflareio => 3.5,
                    _ => 3
                };
            }

            return 2;
        }

        /// <summary>Spell/Trap to discard (Non-Finito procedure, Acropolis cost): lowest first.</summary>
        private double DiscardSpellValue(DynamicCard card, View view, BotStateHeader header) => -KeepValue(card, view, header);

        /// <summary>Best opponent card to remove with a targeted effect.</summary>
        private double RemovalScore(DynamicCard card, View view)
        {
            if (IsMine(card))
                return -10 + (card.IsCode(Jupredo) || card.IsCode(Junoldo) || card.IsCode(Vidolium) ? 4 : 0);
            var masked = Mask(card);
            double value = ThreatOf(masked, view) + Planning.DefensiveSimulator.RemovalGain(masked, view.OppMonsters, view.MyMonsters, view.MyLp);
            if (masked.ID > 0 && OpponentKnowledge.Untargetable(masked.ID, OpponentKnowledge.HasASet(view.OppMonsters, view.OppSpells)))
                value -= 6;
            return value;
        }

        private double OpponentFieldAttack(View view) =>
            Planning.DefensiveSimulator.Visible(view.OppMonsters, view.MyMonsters);
    }
}
