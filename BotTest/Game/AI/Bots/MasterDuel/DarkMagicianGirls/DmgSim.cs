using System.Text;
using BotTest.Game.AI.Opponent;
using BotTest.Game.AI.Planning;
using static BotTest.Game.AI.Bots.MasterDuel.DarkMagicianGirls.DmgCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.DarkMagicianGirls
{
    public sealed class SimMon
    {
        public int Id;
        public bool FaceUp = true;
        public int? Defense;
        public bool AttackPos = true;
        /// <summary>Xyz materials.</summary>
        public int Mats;
        /// <summary>Summoned by Dark Magical Curtain: its effects cannot be activated this turn.</summary>
        public bool Locked;
        public bool Disabled;
        /// <summary>Taken by Magi Magi Gal: goes back at the End Phase.</summary>
        public bool Stolen;
        public int StolenAtk;
        public double StolenValue;
        public int AtkBonus;
        /// <summary>Its "once per turn" effect was used this turn.</summary>
        public bool EffectUsed;
        public bool Attacked;

        public SimMon Clone() => (SimMon)MemberwiseClone();

        public int Attack(Sim sim)
        {
            if (Stolen)
                return StolenAtk + AtkBonus;
            int atk = BaseAttack(Id) + AtkBonus;
            if (Id == DarkMagicianGirl)
                atk += 300 * (sim.Grave.Count(IsDmNamed) + sim.OppGraveDarkMagicians);
            return atk;
        }
    }

    public sealed class SimSpell
    {
        public int Id;
        public bool FaceUp;
        public bool SetThisTurn;
        public SimSpell Clone() => (SimSpell)MemberwiseClone();
    }

    /// <summary>An opponent card as the bot sees it (public information only: face-down cards have Id 0).</summary>
    public sealed class OppCard
    {
        public int Id;
        public string Name = "";
        public double Value;
        public bool Monster;
        public bool FaceUp;
        public int Atk;
        public int Def;
        public bool Disabled, HasMaterial;
        public bool AttackPos;
        public bool ImmuneDestroyEffect;
        public bool Untargetable;
        public bool BattleImmune;
        /// <summary>Saint Azamina: battle damage they would take is dealt to us.</summary>
        public bool ReflectsDamage;
        /// <summary>A face-up main-deck Exosister: it Xyz Summons at instant speed when a card leaves a GY.</summary>
        public bool ExoTrigger;
        public OppCard Clone() => (OppCard)MemberwiseClone();
    }

    /// <summary>
    /// Public state of our turn for the planner: our hand / field / GY / banishment, what can still be in our
    /// Deck (list counts minus every copy we can see; the order is never known), and the opponent's public cards.
    /// </summary>
    public sealed class Sim
    {
        public List<int> Hand = new();
        public Dictionary<int, int> Deck = new();
        public Dictionary<int, int> Extra = new();
        public List<int> Grave = new();
        public List<int> Banished = new();
        public List<SimMon> Mons = new();
        public List<SimSpell> Spells = new();
        public List<OppCard> Opp = new();
        /// <summary>Opponent's removed cards (value gained by our removal this turn, for the log).</summary>
        public double OppRemoved;
        public int OppHand;
        public int OppGraveDarkMagicians;
        public int MyLp = 8000;
        public int OppLp = 8000;
        public HashSet<string> Used = new();
        public bool NormalSummonUsed;
        public bool SearchLocked;
        /// <summary>Expected value of random outcomes already in the line (Dark Magical Circle's excavation).</summary>
        public double Bonus;
        /// <summary>Dark Magic Expanded 2+ resolved: the opponent cannot respond to our S/T activations this turn.</summary>
        public bool ExpandedShield;
        /// <summary>Dark Magic Expanded 3+ resolved: our DARK Spellcasters on the field are unaffected this turn.</summary>
        public bool ExpandedImmune;
        /// <summary>Face-up Exosister Karmael with materials and its negate unused: hijacks one monster effect / Normal Spell / Normal Trap activation.</summary>
        public int KarmaelReady;
        /// <summary>Cards moved out of our GY while an Exosister could Xyz in response (each one costs the penalty).</summary>
        public int ExoProvoked;
        /// <summary>Times Talisman negated a hand trap / Karmael in the line.</summary>
        public int TalismanUses;
        /// <summary>Dimension Shifter is active: cards sent to the GY are banished instead.</summary>
        public bool GyToBanish;
        /// <summary>Special Summons made in the line (Mulcharmy / Nibiru exposure, logged).</summary>
        public int SpecialSummons;

        public int FreeZones => Math.Max(0, 5 - Mons.Count);
        public int FreeSpellZones => Math.Max(0, 5 - Spells.Count);

        public bool OnField(int id) => Mons.Any(m => m.FaceUp && m.Id == id);
        public bool DmOnField => Mons.Any(m => m.FaceUp && !m.Stolen && IsDmNamed(m.Id));
        public bool DmgOnField => Mons.Any(m => m.FaceUp && !m.Stolen && m.Id == DarkMagicianGirl);
        public int InDeck(int id) => Deck.GetValueOrDefault(id);
        public bool SpellFaceUp(int id) => Spells.Any(s => s.FaceUp && s.Id == id);

        /// <summary>DM / DMG on the field and in the GYs (Dark Magic Expanded's count).</summary>
        public int DmDmgCount =>
            Mons.Count(m => m.FaceUp && (IsDmNamed(m.Id) || m.Id == DarkMagicianGirl)) +
            Grave.Count(id => IsDmNamed(id) || id == DarkMagicianGirl) + OppGraveDarkMagicians;

        /// <summary>A Set Talisman ready to negate a monster effect that answers a card mentioning DM.</summary>
        public bool TalismanReady =>
            Spells.Any(s => !s.FaceUp && s.Id == DarkMagicTalisman && (!s.SetThisTurn || Hand.Any(id => Spellcasters.Contains(id))));

        public bool ExoTriggerLive => Opp.Any(o => o.ExoTrigger);

        public Sim Clone()
        {
            var s = (Sim)MemberwiseClone();
            s.Hand = new List<int>(Hand);
            s.Deck = new Dictionary<int, int>(Deck);
            s.Extra = new Dictionary<int, int>(Extra);
            s.Grave = new List<int>(Grave);
            s.Banished = new List<int>(Banished);
            s.Mons = Mons.Select(m => m.Clone()).ToList();
            s.Spells = Spells.Select(x => x.Clone()).ToList();
            s.Opp = Opp.Select(o => o.Clone()).ToList();
            s.Used = new HashSet<string>(Used);
            return s;
        }

        public void TakeFromDeck(int id)
        {
            int n = Deck.GetValueOrDefault(id);
            if (n > 0)
                Deck[id] = n - 1;
        }

        /// <summary>Sends a card to the GY (banished instead under Dimension Shifter).</summary>
        public void ToGrave(int id)
        {
            if (id == UnknownCard)
                return;
            if (GyToBanish)
                Banished.Add(id);
            else
                Grave.Add(id);
        }

        public string Signature()
        {
            var sb = new StringBuilder();
            sb.Append(string.Join(",", Hand.OrderBy(x => x))).Append('|');
            sb.Append(string.Join(",", Grave.OrderBy(x => x))).Append('|');
            sb.Append(string.Join(",", Banished.OrderBy(x => x))).Append('|');
            sb.Append(string.Join(",", Mons.Select(m => $"{m.Id}:{m.Mats}:{(m.Disabled ? 1 : 0)}{(m.Locked ? 1 : 0)}{(m.EffectUsed ? 1 : 0)}{(m.Stolen ? 1 : 0)}{(m.FaceUp ? 1 : 0)}{(m.AttackPos ? 1 : 0)}{(m.Attacked ? 1 : 0)}{m.AtkBonus}").OrderBy(x => x))).Append('|');
            sb.Append(string.Join(",", Spells.Select(x => $"{x.Id}:{(x.FaceUp ? 1 : 0)}").OrderBy(x => x))).Append('|');
            sb.Append(string.Join(",", Opp.Select(o => $"{o.Id}:{o.Value:0.0}:{(o.ExoTrigger ? 1 : 0)}").OrderBy(x => x))).Append('|');
            sb.Append(string.Join(",", Used.OrderBy(x => x))).Append('|');
            sb.Append(NormalSummonUsed ? 'N' : 'n').Append(SearchLocked ? 'L' : 'l').Append(ExpandedShield ? 'S' : 's').Append(ExpandedImmune ? 'I' : 'i');
            sb.Append(KarmaelReady).Append(ExoProvoked).Append(TalismanUses).Append(GyToBanish ? 'D' : 'd').Append($"{Bonus:0.00}").Append(MyLp);
            return sb.ToString();
        }
    }

    public enum StepKind
    {
        NormalSummon,
        SoulsHand,
        SoulsDraw,
        PharaohHand,
        PharaohWipe,
        LemonSearch,
        ChocolateDraw,
        Curtain,
        Bond,
        CircleActivate,
        BurningAttack,
        Expanded,
        Magicalized,
        Polymerization,
        GreaterPolymerization,
        XyzEbon,
        XyzMagiGal,
        XyzEbonOnGal,
        EbonSummon,
        MagiGalSteal,
        SetTalisman,
        SetMonster
    }

    /// <summary>Where the activated card is.</summary>
    public enum StepSource { Hand, SetCard, Field }

    /// <summary>
    /// One planned action. <see cref="X"/>/<see cref="Y"/> are its choices (summoned / searched / set / revealed
    /// card ids, Fusion or Xyz monster, opponent target index), <see cref="XFrom"/> where X comes from
    /// (0 Deck, 1 hand, 2 GY). <see cref="Mats"/>: materials or cards sent; a negative id is a card on our field.
    /// </summary>
    public sealed record PlanStep(StepKind Kind, int Card, int X = 0, int Y = 0, int XFrom = 0, StepSource Src = StepSource.Hand, int[]? Mats = null)
    {
        public int[] Materials => Mats ?? Array.Empty<int>();

        public StepTags Tags => DmgPlanner.TagsOf(this);

        public static string Short(int id) => Name(Math.Abs(id));

        public string Describe()
        {
            string mats = string.Join(" + ", Materials.Select(m => Short(m) + (m < 0 ? " (field)" : "")));
            string from = XFrom switch { 1 => "hand", 2 => "GY", _ => "Deck" };
            return Kind switch
            {
                StepKind.NormalSummon => (Materials.Length > 0 ? $"Tribute Summon {Short(Card)} (Tribute {mats})" : $"Normal Summon {Short(Card)}") + (Y != 0 ? $" (add {Short(Y)})" : ""),
                StepKind.SoulsHand => $"Magicians' Souls: send {Short(X)} from Deck, " + (Y == 0 ? "Special Summon Souls" : $"Souls to GY and revive {Short(Y)}"),
                StepKind.SoulsDraw => $"Magicians' Souls: send {mats}, draw {Materials.Length}",
                StepKind.PharaohHand => $"Pharaoh's Servant: reveal {Short(X)}, Special Summon" + (Y != 0 ? $", Set {Short(Y)}" : ""),
                StepKind.PharaohWipe => $"Pharaoh's Servant: discard {Short(X)}, destroy their Spells/Traps",
                StepKind.LemonSearch => $"Lemon: Tribute {Short(X)}, add {Short(Y)}",
                StepKind.ChocolateDraw => $"Chocolate: discard {Short(X)}, draw 1",
                StepKind.Curtain => $"Dark Magical Curtain{(Src == StepSource.SetCard ? " (set)" : "")}: Special Summon {Short(X)} from {from}" + (Y != 0 ? $", add {Short(Y)}" : ""),
                StepKind.Bond => $"Bond: Special Summon DMG from {from}" + (Y != 0 ? $", Set {Short(Y)}" : ""),
                StepKind.CircleActivate => "Activate Dark Magical Circle (excavate 3)",
                StepKind.BurningAttack => "Dark Burning Attack",
                StepKind.Expanded => $"Dark Magic Expanded{(Src == StepSource.SetCard ? " (set)" : "")}" + (X != 0 ? $" (+1000 on {Short(X)})" : ""),
                StepKind.Magicalized => $"Magicalized Fusion: {Short(X)} banishing {mats}",
                StepKind.Polymerization => $"Polymerization: {Short(X)} with {mats}",
                StepKind.GreaterPolymerization => $"Greater Polymerization: {Short(X)} with {mats}",
                StepKind.XyzEbon => $"Xyz Ebon Illusion Magician with {mats}",
                StepKind.XyzMagiGal => $"Xyz Magi Magi Gal with {mats}",
                StepKind.XyzEbonOnGal => "Ebon Illusion Magician on Magi Magi Gal",
                StepKind.EbonSummon => $"Ebon Illusion: detach, Special Summon {Short(X)} from {from}",
                StepKind.MagiGalSteal => $"Magi Magi Gal: banish {Short(X)}, take control of their monster #{Y}",
                StepKind.SetTalisman => "Set Dark Magic Talisman (protect the DM cards)",
                StepKind.SetMonster => $"Set {Short(Card)} face-down (blocker for their attacks)",
                _ => Kind.ToString()
            };
        }
    }

    public sealed class PlanContext
    {
        public Matchup Matchup { get; init; } = Matchup.Unknown;
        /// <summary>The Battle Phase follows (not turn 1, Main Phase 1).</summary>
        public bool CanAttack { get; init; }
        public int Budget { get; init; } = 9000;
        public int MaxDepth { get; init; } = 9;
        /// <summary>Value lost when a face-up Exosister Xyz Summons in response to a card leaving our GY.</summary>
        public double ExoPenalty { get; init; } = 3.5;
        /// <summary>We went first and this is turn 1 (no attack, the board must hold against their turn).</summary>
        public bool GoingFirstTurn { get; init; }

        public PlanContext With(int budget) => new()
        {
            Matchup = Matchup, CanAttack = CanAttack, Budget = budget, MaxDepth = Math.Min(MaxDepth, 6), ExoPenalty = ExoPenalty, GoingFirstTurn = GoingFirstTurn
        };
    }

    public sealed class PlanResult
    {
        public List<PlanStep> Steps = new();
        public PlanStep? First => Steps.Count > 0 ? Steps[0] : null;
        public double BestScore;
        public double StopScore;
        public int Nodes;
        public Sim? Final;
        /// <summary>Best line per distinct first step (for the robust choice), best first.</summary>
        public List<(List<PlanStep> Steps, List<Sim> States, double Value)> Candidates = new();
    }
}
