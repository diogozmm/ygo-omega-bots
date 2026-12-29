using BotTest.Game.AI.Opponent;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;
using static BotTest.Game.AI.Bots.MasterDuel.Blitzclique.BlitzcliqueCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.Blitzclique
{
    public sealed partial class BlitzcliqueBotBrain
    {
        #region Opponent threat

        /// <summary>How much an opponent card on the field matters (0 = ignore, 10 = must answer).</summary>
        private double ThreatOf(DynamicCard card, View view)
        {
            if (card.ID == 0)
            {
                // Face-down: a set S/T is a possible interruption, a set monster usually a flip / floater.
                bool inSpellZone = (card.CurrentCoordinates.Location & (byte)CardLocation.SpellZone) != 0;
                return inSpellZone ? (_matchup == Matchup.SkyStriker ? 4.0 : 4.5) : 3.5;
            }

            if (card.IsCode(MechbeastToken))
            {
                // Prefer clearing the gift when it opens a lethal attack or supplies Synchro material.
                var without = view.OppMonsters.Where(c => !c.IsCode(MechbeastToken));
                int danger = Planning.DefensiveSimulator.NextTurn(view.OppMonsters, view.MyMonsters);
                if (view.MyLp > 0 && danger >= view.MyLp && danger > Planning.DefensiveSimulator.NextTurn(without, view.MyMonsters))
                    return 10;
                if (without.Any(c => c.IsFaceup() && c.HasType(CardType.Tuner)) ||
                    _matchup == Matchup.Labrynth && OpponentHasASet(view)) return 7;
                int power = view.MyMonsters.Where(c => c.IsFaceup() && c.IsAttack() && !c.Attacked).Sum(c => c.Attack);
                if (view.MyLp <= Math.Max(2000, card.Attack) || view.OppMonsters.Count == 1 && power >= view.OppLp)
                    return 6;
                // The token sits in their Main Monster Zone: it turns off every Sky Striker Spell and Exosister Martha.
                return _matchup switch
                {
                    Matchup.SkyStriker => -0.5, // keep it: destroying it re-enables their whole Spell engine
                    Matchup.Exosister => 0.8,
                    _ => 2.0
                };
            }

            if (IsToken(card))
                return 1.5;

            int id = card.Alias != 0 && OpponentKnowledge.TryGet(card.Alias, out _) ? card.Alias : card.ID;
            double value;
            if (OpponentKnowledge.TryGet(id, out var info))
            {
                value = info.Value;
                if (info.Role == ThreatRole.HandTrap)
                    value = 3;
            }
            else if (card.HasType(CardType.Monster))
            {
                value = (card.IsExtraCard() ? 5.5 : 3.0) + Math.Min(3.0, card.Attack / 1000.0);
            }
            else if (card.HasType(CardType.Field) || card.HasType(CardType.Continuous) || card.HasType(CardType.Equip))
            {
                value = 5.0;
            }
            else
            {
                value = 3.5;
            }

            if (_matchup == Matchup.Exosister && OpponentKnowledge.ExosisterMainMonsters.Contains(id))
                value += 1.5; // it converts into an Xyz the moment we touch a GY

            if (_matchup == Matchup.SkyStriker && card.HasType(CardType.Link) && view.SpellsInOppGrave >= 3)
                value += 1.0;

            if (card.IsDisabled())
                value -= 1.5;

            return Math.Max(0.1, value);
        }

        /// <summary>Score of destroying a card with one of our effects. Negative = never pick it voluntarily.</summary>
        internal static bool Expiring(DynamicCard c) =>
            c.IsFaceup() && (c.CurrentCoordinates.Location & (int)CardLocation.SpellZone) != 0 &&
            (c.HasStatus(Status.LeaveConfirmed | Status.DestroyConfirmed) ||
             (c.HasType(CardType.Spell | CardType.Trap) || c.IsCode(77891946)) &&
             !c.HasType(CardType.Continuous | CardType.Field | CardType.Equip | CardType.Pendulum | CardType.TrapMonster));

        private double CoulombCost(View v)
        {
            if (v.BanishInstead && !v.InHand(HideoutCoulomb)) return -10;
            if (!Used(HideoutCoulomb, 1) && !_searchLocked) return -10;
            int boosted = v.MyMonsters.Count(c => c.IsFaceup() && c.Attack >= c.BaseAttack + 500);
            bool spare = v.InHand(HideoutCoulomb);
            if (boosted > 0 && !spare) return -6 - boosted;
            if (spare) return 0.6;
            // A later Blitzclique destruction is required. Kamra cannot recover the field spell.
            bool followUp = v.InHand(Breakaway) && !Used(Breakaway, 0) && v.MyMonsters.Any(IsThunder)
                && v.OppField.Any(c => !Expiring(c) && DestroyScore(c, v, false) > 0.1);
            return followUp && !Used(HideoutCoulomb, 2) && !ExosisterGraveTrigger(v) ? 0.4 : -5;
        }

        internal double DestroyScore(DynamicCard card, View view, bool targeting)
        {
            if (!IsMine(card))
            {
                if (Expiring(card)) return -30;
                int id = card.ID;
                // Shared rule: Lunalight Dancers, and Lady Labrynth while they control a Set card, are not destroyed.
                if (OpponentKnowledge.IndestructibleByEffects(card, view.OppMonsters, view.OppSpells))
                    return 0.05; // legal target, but it will not be destroyed

                double score = ThreatOf(card, view) + Planning.DefensiveSimulator.RemovalGain(card, view.OppMonsters, view.MyMonsters, view.MyLp, _karmaelSpent || view.OppGrave.Count == 0);
                if (targeting && Planning.ChainResolution.CanSwap(card)) score *= 0.25;
                if (targeting && card.ID > 0 && OpponentKnowledge.ArchetypeOf(id) == Matchup.Lunalight &&
                    card.HasType(CardType.Monster) && view.OppGrave.Any(grave => grave.IsCode(94919024)))
                    score *= 0.4; // Crimson Fox in their GY negates effects that target a Lunalight monster

                bool setSpellTrap = card.ID == 0 && (card.CurrentCoordinates.Location & (byte)CardLocation.SpellZone) != 0;
                if (targeting && setSpellTrap)
                    score = SetTargetValue(score, _matchup);

                return score;
            }

            if (!_handOnly && card.IsFacedown() && card.IsCode(Prison, Escape) && RemainingInDeck(view, Kamra) > 0 && !Used(card.ID, 1))
                return 6.5;
            if (card.IsCode(Kamra) && !Used(Kamra, 1) && view.OppMonsters.Count > view.MyMonsters.Count)
                return 5;
            // Our own cards: only spent ones are acceptable fodder for a destruction.
            if (card.IsCode(HideoutCoulomb))
                return CoulombCost(view);
            if (card.IsCode(Steppleader))
                return Used(Steppleader, 1) ? 1.0 : -3;
            if (card.IsCode(Breakaway) && card.IsFaceup())
                return 0.5;
            if (IsToken(card))
                return 0.8;
            if (card.IsCode(VortexTrooper))
                return 1.6; // draws 1 when destroyed
            if (card.HasType(CardType.Monster))
                return card.IsCode(EmiBlitzclique) && Used(EmiBlitzclique, 1) ? -1.5 : -4;
            return -6;
        }

        #endregion

        #region Own card values

        /// <summary>How much we want this card added to the hand right now (searches, GY recovery).</summary>
        internal bool StarterlessSearch(View v) =>
            !_searchLocked && !Used(Alternator, 1) && !Used(CrackleBlitzclique, 0) &&
            v.MyMonsters.Count == 0 && !v.Hand.Any(c => c.IsCode(BlitzMonsters)) &&
            RemainingInDeck(v, CrackleBlitzclique) > 0 &&
            AlternatorFodder(v).Any(c => c.IsCode(Steppleader, Overvolt, Alternator));

        private double NeedScore(int id, View view, BotStateHeader header)
        {
            bool anyCardOnField = view.MyField.Any() || view.OppField.Any();
            bool anyMonsterOnField = view.MyMonsters.Any() || view.OppMonsters.Any();
            bool anySpellOnField = view.MySpells.Any() || view.OppSpells.Any();
            bool myTurn = IsMyTurn(header);

            switch (id)
            {
                case EmiBlitzclique:
                    // Added to hand (not drawn) -> immediate destroy + Special Summon.
                    bool emiTarget = BestDestroyTarget(view, false, false, targeting: true, out _) > 0;
                    return EmiTriggerAvailable && emiTarget && view.FreeMonsterZones > 0 ? 10 : 4.5;
                case WhiskerBlitzclique:
                    // Seen live: Whisker searched over Surge with no destruction possible that turn, dead in hand.
                    return WhiskerSearchValue(view.InHand(WhiskerBlitzclique) || view.OnMyField(WhiskerBlitzclique),
                        HandEffectAvailable(WhiskerBlitzclique, header) && BlitzDestroyerReady(view, header));
                case SurgeBlitzclique:
                    return HandEffectAvailable(SurgeBlitzclique, header) && anyMonsterOnField && myTurn && !view.InHand(SurgeBlitzclique) ? 7 : 3.5;
                case GrainBlitzclique:
                    return HandEffectAvailable(GrainBlitzclique, header) && anySpellOnField && myTurn && !view.InHand(GrainBlitzclique) ? 6.5 : 3.2;
                case CrackleBlitzclique:
                    return view.InHand(CrackleBlitzclique) ? 4.5 : 5.5;
                case HideoutCoulomb:
                    return !view.OnMyField(HideoutCoulomb) && !view.InHand(HideoutCoulomb) && !Used(HideoutCoulomb, 1) ? 8.5 : 2;
                case Breakaway:
                    return view.InHand(Breakaway) ? 3 : 6;
                case Overvolt:
                    // Second Spell starter: needs a face-up target, comes back from the GY on later destructions.
                    return view.InHand(Overvolt) ? 2.5 : BestFaceUpDestroyTarget(view, out _) > 0 && myTurn ? 6.8 : 5;
                case Steppleader:
                    return view.OnMyField(Steppleader) || view.InHand(Steppleader) ? 2 : 6;
                case Alternator:
                    return view.MySpells.Any(card => card.IsCode(BlitzContinuousTraps)) || view.InHand(Alternator) ? 3 : 6.5;
                case ReturnStroke:
                    double rs = view.MySpells.Any(card => card.IsCode(ReturnStroke)) || view.InHand(ReturnStroke) ? 3 : 6;
                    if (_matchup is Matchup.SkyStriker or Matchup.Lunalight)
                        rs += 1.5; // both decks run on Spells
                    return rs;
            }

            return 1;
        }

        /// <summary>Value of Special Summoning this hand card now instead of keeping it in hand.</summary>
        private double SummonFromHandValue(DynamicCard card, View view, BotStateHeader header)
        {
            if (card.IsCode(ThunderKing))
                return LiveKarmael(view.OppMonsters, view.OppGrave.Count, _karmaelSpent) ? 1 : 8;
            if (_pending == Pending.WhiskerSummon && card.IsCode(WhiskerBlitzclique))
                return 100;

            if (card.IsCode(EmiBlitzclique))
                return 8; // in hand she has nothing left to do
            if (card.IsCode(WhiskerBlitzclique))
                return Used(WhiskerBlitzclique, 0) ? 7 : 1.5; // keep the quick SS for later unless it is spent
            if (card.IsCode(SurgeBlitzclique))
                return HandEffectUsable(SurgeBlitzclique, view, header) ? 2 : 7;
            if (card.IsCode(GrainBlitzclique))
                return HandEffectUsable(GrainBlitzclique, view, header) ? 2 : 6.5;
            if (card.IsCode(CrackleBlitzclique))
                return view.Hand.Count(hand => hand.IsCode(CrackleBlitzclique)) >= 2 || !HandEffectAvailable(CrackleBlitzclique, header) ? 6 : 3;
            return card.HasRace(CardRace.Thunder) ? 4 : 0;
        }

        /// <summary>
        /// The hand effect is unused AND has a target worth destroying. On our turn a Surge/Grain without a
        /// target is just a body; on the opponent's turn their cards may become targets later.
        /// </summary>
        private bool HandEffectUsable(int id, View view, BotStateHeader header)
        {
            if (!HandEffectAvailable(id, header))
                return false;
            if (!IsMyTurn(header))
                return true;
            return id switch
            {
                SurgeBlitzclique => BestDestroyTarget(view, monstersOnly: true, spellsOnly: false, targeting: true, out _) > 0,
                GrainBlitzclique => BestDestroyTarget(view, monstersOnly: false, spellsOnly: true, targeting: true, out _) > 0,
                _ => true
            };
        }

        /// <summary>How much we lose by shuffling / discarding / bouncing this card (lower = more expendable).</summary>
        private double KeepValue(DynamicCard card, View view, BotStateHeader header)
        {
            bool onField = (card.CurrentCoordinates.Location & ((byte)CardLocation.MonsterZone | (byte)CardLocation.SpellZone)) != 0;

            if (view.BanishInstead && card.IsCode(GhostOgre, SkullMeister)) return 0.5;
            if (GenesysRoutes && !onField && card.IsCode(PairBear) && view.Hand.Count(h => h.IsCode(PairBear)) > 1)
                return 1;
            if (GenesysRoutes && !onField && IsThunder(card) && view.Hand.Count(IsThunder) == 1 &&
                view.OnMyField(Steppleader) && !Used(Steppleader, 1) && !StarterlessSearch(view)) return 10;
            if (card.IsCode(Steppleader) && StarterlessSearch(view)) return 0.5;
            if (card.IsCode(Prison, Kamra, Escape))
                return view.Hand.Count(h => h.IsCode(card.ID)) > 1 ? 2 : Used(card.ID, 0) ? 3 : 7;
            if (card.IsCode(ThunderKing, PairBear)) return view.OppMonsters.Count > 0 ? 6 : 3;
            if (card.IsCode(HideoutCoulomb))
                return onField ? (CoulombCost(view) > 0 ? 3 : 8) : (view.OnMyField(HideoutCoulomb) ? 0.5 : 7);
            if (card.IsCode(Breakaway))
                return view.Hand.Count(hand => hand.IsCode(Breakaway)) >= 2 ? 1.5 : 4;
            if (card.IsCode(EmiBlitzclique))
                return onField ? (!Used(EmiBlitzclique, 1) ? 5 : EmiTriggerAvailable ? 1.5 : 2.5) : 3;
            if (card.IsCode(WhiskerBlitzclique))
                return 9;
            if (card.IsCode(SurgeBlitzclique) || card.IsCode(GrainBlitzclique))
                return onField ? (Used(card.ID, 1) ? 2 : 4) : (HandEffectUsable(card.ID, view, header) ? 6 : 2.5);
            if (card.IsCode(CrackleBlitzclique))
                return onField ? 2.5 : 5.5;
            if (card.IsCode(Steppleader))
                return onField && Used(Steppleader, 1) ? 1 : 5;
            if (card.IsCode(Alternator) || card.IsCode(ReturnStroke))
                return onField ? 7 : 4;
            if (card.IsCode(HandTraps) || card.IsCode(InfiniteImpermanence) || card.IsCode(DominusPurge))
                return 8;
            if (card.IsCode(PotOfExtravagance))
                return 0.5;
            if (card.IsCode(ForbiddenChalice) || card.IsCode(MysticalSpaceTyphoon) || card.IsCode(Typhoon))
                return onField ? 6 : 5;
            if (card.IsCode(LinkApple))
                return 2;
            if (card.IsCode(VortexTrooper))
                return onField ? 1 : 2.5;
            if (card.IsCode(LavaGolem))
                return 3.5;
            if (card.IsCode(Overvolt))
                return onField ? 1 : 4;
            if (card.IsCode(PerformapalPopperup))
                return 1;
            if (card.IsCode(FoolishBurial))
                return 1;
            return 3;
        }

        /// <summary>Cards Alternator may shuffle: any Blitzclique card in hand (a second Alternator too) or a face-up one on the field, except Alternator itself.</summary>
        private static IEnumerable<DynamicCard> AlternatorFodder(View view) =>
            view.Hand.Where(card => IsBlitz(card.ID))
                .Concat(view.MyField.Where(card => card.IsFaceup() && IsBlitz(card.ID) && !card.IsCode(Alternator)));

        /// <summary>On-field / GY cards that will still pay off when a card is destroyed this turn.</summary>
        private int DestructionPayoffs(View view)
        {
            int payoffs = 0;
            foreach (var monster in view.MyMonsters.Where(card => card.IsFaceup()))
            {
                if (monster.IsCode(SurgeBlitzclique) && !Used(SurgeBlitzclique, 1) && RemainingInDeck(view, EmiBlitzclique) + RemainingInDeck(view, WhiskerBlitzclique) + RemainingInDeck(view, GrainBlitzclique) > 0) payoffs++;
                if (monster.IsCode(CrackleBlitzclique) && !Used(CrackleBlitzclique, 1)) payoffs++;
                if (monster.IsCode(EmiBlitzclique) && !Used(EmiBlitzclique, 1) && RemainingInDeck(view, Alternator) + RemainingInDeck(view, ReturnStroke) > 0) payoffs++;
                if (monster.IsCode(GrainBlitzclique) && !Used(GrainBlitzclique, 1)) payoffs++;
            }

            if (view.OnMyField(Steppleader) && !Used(Steppleader, 0) && view.MyGrave.Any(IsThunder)) payoffs++;
            if (view.InMyGrave(HideoutCoulomb) && !Used(HideoutCoulomb, 2)) payoffs++;
            if (view.InMyGrave(Breakaway) && !Used(Breakaway, 1)) payoffs++;
            if (view.InMyGrave(Steppleader) && !Used(Steppleader, 2)) payoffs++;
            return payoffs;
        }

        private double BestDestroyTarget(View view, bool monstersOnly, bool spellsOnly, bool targeting, out DynamicCard best)
        {
            best = default;
            double bestScore = double.MinValue;
            IEnumerable<DynamicCard> candidates = monstersOnly
                ? view.MyMonsters.Concat(view.OppMonsters)
                : spellsOnly ? view.MySpells.Concat(view.OppSpells) : view.MyField.Concat(view.OppField);

            foreach (var card in candidates)
            {
                if (monstersOnly && !card.HasType(CardType.Monster) && card.ID != 0)
                    continue;
                double score = DestroyScore(card, view, targeting);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = card;
                }
            }

            return bestScore == double.MinValue ? -10 : bestScore;
        }

        /// <summary>Best face-up card for Overvolt (targets face-up cards only, never itself).</summary>
        private double BestFaceUpDestroyTarget(View view, out DynamicCard best)
        {
            best = default;
            double bestScore = double.MinValue;
            foreach (var card in view.MyField.Concat(view.OppField).Where(card => card.ID > 0 && card.IsFaceup() && !card.IsCode(Overvolt)))
            {
                double score = DestroyScore(card, view, targeting: true);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = card;
                }
            }
            return bestScore == double.MinValue ? -10 : bestScore;
        }

        /// <summary>Best face-up opponent card for the banished Toxic Boxfish negate (0 = nothing worth it).</summary>
        private double BestNegateTarget(View view, out DynamicCard best)
        {
            best = view.OppField.Where(card => card.ID > 0 && card.IsFaceup() && !card.IsDisabled() && !IsToken(card))
                .OrderByDescending(card => ThreatOf(card, view)).FirstOrDefault();
            return best.ID > 0 ? ThreatOf(best, view) : 0;
        }

        /// <summary>Performapal Popperup: value of sending this hand card to the GY (> 0 = send it).</summary>
        private double PopperupSendValue(DynamicCard card, View view, BotStateHeader header)
        {
            bool emiRecoverable = card.IsCode(EmiBlitzclique) && EmiTriggerAvailable &&
                ((view.OnMyField(Steppleader) && !Used(Steppleader, 0)) || (view.InMyGrave(ReturnStroke) && !Used(ReturnStroke, 2)));
            if (emiRecoverable)
                return 10;
            // Spells that return from the GY on our next Blitzclique destruction: a free card back.
            if (card.IsCode(Overvolt) && !view.InMyGrave(Overvolt))
                return 6;
            if (card.IsCode(Breakaway) && !view.InMyGrave(Breakaway) && view.Hand.Count(hand => hand.IsCode(Breakaway)) >= 2)
                return 5;
            if (card.IsCode(HideoutCoulomb) && (view.OnMyField(HideoutCoulomb) || Used(HideoutCoulomb, 1)) && !view.InMyGrave(HideoutCoulomb))
                return 5;
            if (card.IsCode(Steppleader) && (view.OnMyField(Steppleader) || view.Hand.Count(hand => hand.IsCode(Steppleader)) >= 2))
                return 4;
            if (card.IsCode(Alternator) || card.IsCode(ReturnStroke))
                return view.MySpells.Any(spell => spell.IsCode(BlitzContinuousTraps)) ? 3.5 : 0; // GY banish effects
            if (card.IsCode(LavaGolem))
                return view.OppMonsters.Count >= 2 ? 0 : 3;
            double keep = KeepValue(card, view, header);
            return keep <= 2.5 ? 3 - keep : 0;
        }

        private int OpponentFieldAttack(View view) =>
            Planning.DefensiveSimulator.Visible(view.OppMonsters, view.MyMonsters);

        #endregion
    }
}
