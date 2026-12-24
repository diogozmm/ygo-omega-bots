using BotTest.Game.AI.Brains;
using BotTest.Utils;
using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Heuristics;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;

namespace BotTest.Game.AI.Bots.MasterDuel.BlueEyes
{
    /// <summary>
    /// Blue-Eyes brain (first playable version).
    ///
    /// Opening (going first or any own Main Phase):
    ///   searchers (Wishes / Deep-Eyes / Bingo) -> Mausoleum -> Normal Summon Kaibaman (BEWD from Deck)
    ///   or Sage (search a Lv1 LIGHT Tuner) -> Maiden of White (place True Light) -> Guiding Flute ->
    ///   True Light (BEWD from hand/GY) -> Sage discard (Blue-Eyes from Deck) -> Roar ->
    ///   Synchro Blue-Eyes Spirit Dragon (Lv1 Tuner + Lv8 Blue-Eyes) as the end board.
    /// Every step is only taken when Omega lists it as legal, so an interrupted line simply falls through
    /// to the next legal step, and finally to battle/end phase.
    ///
    /// Contingency (no starter in hand): Bingo Machine / Deep-Eyes / Wishes dig for one; if nothing
    /// comes, summon a non-hand-trap monster if any and pass, keeping every hand trap in hand.
    ///
    /// Interruption: hand traps are saved for the opponent's turn and only answer an opponent's chain link
    /// during their Main Phase (Ash / Ghost Ogre / Veiler / Droll / Mulcharmy / Nibiru), max one per chain.
    /// </summary>
    public sealed class BlueEyesBotBrain : DeckBotBrain
    {
        private enum BlueEyesContext
        {
            None,
            WishesSearch,
            TunerSearch,
            KaibamanSearch,
            SageSummonFromDeck,
            SageTarget,
            FluteSummon,
            TrueLight,
            RoarSummon,
            SpiritDragonMaterials,
            HandTrapTarget
        }

        private const int MaxIdleActionsPerTurn = 40;

        private static readonly int[] HandTraps =
        {
            BlueEyesCardId.AshBlossom,
            BlueEyesCardId.GhostOgre,
            BlueEyesCardId.EffectVeiler,
            BlueEyesCardId.DrollAndLockBird,
            BlueEyesCardId.MulcharmyFuwalos,
            BlueEyesCardId.MulcharmyPurulia,
            BlueEyesCardId.MulcharmyMeowls,
            BlueEyesCardId.Nibiru,
            BlueEyesCardId.InfiniteImpermanence
        };

        private static readonly int[] Level1LightTuners =
        {
            BlueEyesCardId.KaibamanTheLegend,
            BlueEyesCardId.SageWithEyesOfBlue,
            BlueEyesCardId.MaidenOfWhite
        };

        private static readonly int[] BlueEyesMainMonsters =
        {
            BlueEyesCardId.BlueEyesWhiteDragon,
            BlueEyesCardId.BlueEyesWhitePhantomBeast,
            BlueEyesCardId.BlueEyesJetDragon,
            BlueEyesCardId.DeepEyesWhiteDragon
        };

        // Cards we are happy to discard as a cost, best first. Hand traps go last.
        private static readonly int[] DiscardPriority =
        {
            BlueEyesCardId.DeepEyesWhiteDragon,
            BlueEyesCardId.BlueEyesJetDragon,
            BlueEyesCardId.BlueEyesWhiteDragon,
            BlueEyesCardId.UltimateFusion,
            BlueEyesCardId.SuperPolymerization,
            BlueEyesCardId.BingoMachineGo,
            BlueEyesCardId.WishesForEyesOfBlue,
            BlueEyesCardId.GuidingFlute,
            BlueEyesCardId.RoarOfTheBlueEyedDragons,
            BlueEyesCardId.MausoleumOfWhite,
            BlueEyesCardId.BlueEyesWhitePhantomBeast,
            BlueEyesCardId.Typhoon,
            BlueEyesCardId.Nibiru,
            BlueEyesCardId.DrollAndLockBird,
            BlueEyesCardId.MulcharmyFuwalos,
            BlueEyesCardId.MulcharmyPurulia,
            BlueEyesCardId.MulcharmyMeowls,
            BlueEyesCardId.GhostOgre,
            BlueEyesCardId.InfiniteImpermanence,
            BlueEyesCardId.EffectVeiler,
            BlueEyesCardId.AshBlossom
        };

        // Lower = spent first as Synchro/Link/Fusion material.
        private static readonly int[] MaterialPriority =
        {
            BlueEyesCardId.KaibamanTheLegend,
            BlueEyesCardId.MaidenOfWhite,
            BlueEyesCardId.SageWithEyesOfBlue,
            BlueEyesCardId.DeepEyesWhiteDragon,
            BlueEyesCardId.BlueEyesJetDragon,
            BlueEyesCardId.BlueEyesWhiteDragon,
            BlueEyesCardId.BlueEyesWhitePhantomBeast
        };

        private int _botPlayer = 1;
        private bool _botPlayerKnown;
        private int _idleTurn = -1;
        private int _idleActionsThisTurn;
        private int _handTrapTurn = -1;
        private int _handTrapsUsedThisTurn;
        private readonly HashSet<int> _handTrapsUsedIds = new();
        private readonly Dictionary<(int CardId, int StrIndex), int> _activationAttempts = new();
        private int _normalSummonTurn = -1;

        public BlueEyesBotBrain(
            ICardEvaluator? cardEvaluator = null,
            IBoardEvaluator? boardEvaluator = null,
            IActionScorer? actionScorer = null)
            : base(cardEvaluator, boardEvaluator, actionScorer)
        {
        }

        #region Idle (opening + contingency)

        public override async Task<IdleCmdResponse> OnIdleCmdAsync(DecisionContext<IdleCmdData> context, CancellationToken ct = default)
        {
            await PrepareContextAsync(context, ct);
            var state = context.StateData;
            var header = context.Header;

            // The bot only receives IdleCmd on its own turn, so this is where we learn its player index.
            _botPlayer = header.CurrentPlayer;
            _botPlayerKnown = true;

            if (_idleTurn != header.CurrentTurn)
            {
                _idleTurn = header.CurrentTurn;
                _idleActionsThisTurn = 0;
                _activationAttempts.Clear();
            }

            if (++_idleActionsThisTurn > MaxIdleActionsPerTurn)
            {
                ConsoleUtils.PrintColored("[BLUE-EYES] Idle action cap reached, leaving Main Phase.");
                return LeaveMainPhase(state);
            }

            var hand = await GetBotHandCardsAsync();
            var monsters = await GetBotMonsterCardsAsync();
            bool hasStarterInHand = hand.Any(card => card.IsCode(BlueEyesCardId.KaibamanTheLegend, BlueEyesCardId.SageWithEyesOfBlue, BlueEyesCardId.MaidenOfWhite));

            ConsoleUtils.PrintColored($"[BLUE-EYES] Idle #{_idleActionsThisTurn} turn {header.CurrentTurn} phase {(DuelPhase)header.CurrentPhase} | hand {hand.Count} | starter {hasStarterInHand} | monsters {monsters.Count}");

            // 1. Searchers that find a starter / True Light.
            if (hand.Count >= 2 && Offer(state, BlueEyesCardId.WishesForEyesOfBlue, 0, out var wishes))
                return Activate(wishes, BlueEyesCardId.WishesForEyesOfBlue, 0, BlueEyesContext.WishesSearch, PendingActionKind.Search);

            if (!hand.Any(card => card.IsCode(BlueEyesCardId.KaibamanTheLegend, BlueEyesCardId.SageWithEyesOfBlue)) &&
                Offer(state, BlueEyesCardId.DeepEyesWhiteDragon, 0, out var deepEyes))
                return Activate(deepEyes, BlueEyesCardId.DeepEyesWhiteDragon, 0, BlueEyesContext.TunerSearch, PendingActionKind.Search);

            if (Offer(state, BlueEyesCardId.BingoMachineGo, -1, out var bingo))
                return Activate(bingo, BlueEyesCardId.BingoMachineGo, -1, BlueEyesContext.None, PendingActionKind.Search);

            // 2. Mausoleum gives a second Normal Summon for a Lv1 LIGHT Tuner.
            if (!await HasCardInBotSpellZoneAsync(BlueEyesCardId.MausoleumOfWhite) &&
                Offer(state, BlueEyesCardId.MausoleumOfWhite, -1, out var mausoleum))
                return Activate(mausoleum, BlueEyesCardId.MausoleumOfWhite, -1, BlueEyesContext.None, PendingActionKind.None);

            // 3. Normal Summon: Kaibaman (BEWD from Deck) > Sage (search a Tuner).
            if (TryGetSummonable(state, BlueEyesCardId.KaibamanTheLegend, out var kaibaman))
            {
                ConsoleUtils.PrintColored("[BLUE-EYES] Normal Summon Kaibaman the Legend");
                _normalSummonTurn = header.CurrentTurn;
                return kaibaman.NormalSummon();
            }

            if (TryGetSummonable(state, BlueEyesCardId.SageWithEyesOfBlue, out var sage))
            {
                ConsoleUtils.PrintColored("[BLUE-EYES] Normal Summon Sage with Eyes of Blue");
                _normalSummonTurn = header.CurrentTurn;
                SetPendingAction(PendingActionKind.Search, BlueEyesCardId.SageWithEyesOfBlue, MainAction.Summon, contextCode: (int)BlueEyesContext.TunerSearch);
                return sage.NormalSummon();
            }

            // 4. Maiden of White: place True Light (keep her on the field if she is our only Spellcaster for Flute).
            if (!await HasCardInBotSpellZoneAsync(BlueEyesCardId.TrueLight) &&
                Offer(state, BlueEyesCardId.MaidenOfWhite, 0, out var maiden) &&
                !(maiden.CurrentCoordinates.Location == (int)CardLocation.MonsterZone && ShouldKeepSpellcasterForFlute(hand, monsters)))
                return Activate(maiden, BlueEyesCardId.MaidenOfWhite, 0, BlueEyesContext.None, PendingActionKind.None);

            // 5. Guiding Flute (needs a Spellcaster on the field; Omega only lists it when legal).
            if (Offer(state, BlueEyesCardId.GuidingFlute, -1, out var flute))
                return Activate(flute, BlueEyesCardId.GuidingFlute, -1, BlueEyesContext.FluteSummon, PendingActionKind.Revive);

            // 6. True Light: BEWD from hand/GY, otherwise set a BEWD Spell/Trap.
            if (Offer(state, BlueEyesCardId.TrueLight, -1, out var trueLight) &&
                !WasCardActivatedThisTurn(BlueEyesCardId.TrueLight) &&
                monsters.Count < 5)
                return Activate(trueLight, BlueEyesCardId.TrueLight, -1, BlueEyesContext.TrueLight, PendingActionKind.Revive);

            // 7. Sage discard: send an Effect monster we control to the GY, Blue-Eyes from Deck.
            if (Offer(state, BlueEyesCardId.SageWithEyesOfBlue, 1, out var sageDiscard))
                return Activate(sageDiscard, BlueEyesCardId.SageWithEyesOfBlue, 1, BlueEyesContext.SageTarget, PendingActionKind.TargetSelection);

            // 8. Roar: Blue-Eyes from Deck/GY/banishment (BEWD if we control none).
            if (Offer(state, BlueEyesCardId.RoarOfTheBlueEyedDragons, 0, out var roar) && monsters.Count < 5)
                return Activate(roar, BlueEyesCardId.RoarOfTheBlueEyedDragons, 0, BlueEyesContext.RoarSummon, PendingActionKind.Revive);

            // 9. Extra summon of a Lv1 Tuner through Mausoleum (or first summon if nothing above applied).
            if (TryGetSummonable(state, BlueEyesCardId.MaidenOfWhite, out var maidenSummon) && monsters.Any(card => card.IsCode(BlueEyesMainMonsters)))
            {
                ConsoleUtils.PrintColored("[BLUE-EYES] Normal Summon Maiden of White as Synchro Tuner");
                _normalSummonTurn = header.CurrentTurn;
                return maidenSummon.NormalSummon();
            }

            // 10. End board: Blue-Eyes Spirit Dragon (Tuner + Blue-Eyes non-Tuner).
            if (TryGetSpecialSummon(state, BlueEyesCardId.BlueEyesSpiritDragon, out var spiritDragon) &&
                !await HasCardInBotMonsterZoneAsync(BlueEyesCardId.BlueEyesSpiritDragon))
            {
                ConsoleUtils.PrintColored("[BLUE-EYES] Synchro Summon Blue-Eyes Spirit Dragon");
                SetPendingAction(PendingActionKind.MaterialSelection, BlueEyesCardId.BlueEyesSpiritDragon, MainAction.SpSummon, contextCode: (int)BlueEyesContext.SpiritDragonMaterials);
                return spiritDragon.SpecialSummon();
            }

            // 11. Contingency: nothing in the line is available any more.
            return await ContingencyAsync(context, hand, monsters, ct);
        }

        private async Task<IdleCmdResponse> ContingencyAsync(DecisionContext<IdleCmdData> context, List<DynamicCard> hand, List<DynamicCard> monsters, CancellationToken ct)
        {
            var state = context.StateData;

            // Never Normal Summon or Set a hand trap: they are worth more in hand on the opponent's turn.
            var filteredState = state with
            {
                SummonableCards = (state.SummonableCards ?? Array.Empty<DynamicCard>()).Where(card => !card.IsCode(HandTraps)).ToArray(),
                MonsterSetableCards = (state.MonsterSetableCards ?? Array.Empty<DynamicCard>()).Where(card => !card.IsCode(HandTraps)).ToArray()
            };

            if (monsters.Count == 0)
            {
                var summon = filteredState.SummonableCards
                    .OrderByDescending(card => card.Attack)
                    .FirstOrDefault();

                if (summon.ID > 0)
                {
                    ConsoleUtils.PrintColored($"[BLUE-EYES] Contingency: Normal Summon {summon.ID}");
                    return summon.NormalSummon();
                }
            }

            ConsoleUtils.PrintColored("[BLUE-EYES] Contingency: no line left, handing over to generic logic.");
            var response = await base.OnIdleCmdAsync(context with { StateData = filteredState }, ct);

            // Base logic may still pick a Normal Summon of something useless; only allow phase changes or repositions.
            if (response.Action is MainAction.Summon or MainAction.SetMonster or MainAction.Activate or MainAction.SpSummon)
                return LeaveMainPhase(state);

            return response;
        }

        private static IdleCmdResponse LeaveMainPhase(IdleCmdData state)
        {
            return state.CanBattlePhase ? MainAction.ToBattlePhase : MainAction.ToEndPhase;
        }

        private IdleCmdResponse Activate(DynamicCard card, int cardId, int strIndex, BlueEyesContext contextCode, PendingActionKind kind)
        {
            ConsoleUtils.PrintColored($"[BLUE-EYES] Activate {cardId} (effect {strIndex}) => {contextCode}");
            SetPendingAction(kind, cardId, MainAction.Activate, Description(cardId, Math.Max(strIndex, 0)), (int)contextCode);
            MarkCardActivated(cardId);
            _activationAttempts[(cardId, strIndex)] = _activationAttempts.GetValueOrDefault((cardId, strIndex)) + 1;

            if (strIndex >= 0)
            {
                int index = card.GetActivationIndexForDescription(Description(cardId, strIndex));
                if (index >= 0)
                    return (MainAction.Activate, (ushort)index);
            }

            return card.MainActivateFromIndex();
        }

        private static bool ShouldKeepSpellcasterForFlute(List<DynamicCard> hand, List<DynamicCard> monsters)
        {
            bool fluteInHand = hand.Any(card => card.IsCode(BlueEyesCardId.GuidingFlute));
            int spellcasters = monsters.Count(card => card.IsFaceup() && card.HasRace(CardRace.Spellcaster));
            return fluteInHand && spellcasters <= 1;
        }

        private static bool IsEffectMonster(DynamicCard card) => card.HasType(CardType.Effect) && card.IsFaceup();

        #endregion

        #region Chains and triggers (interruption logic)

        public override async Task<int> OnSelectChainAsync(DecisionContext<SelectChainData> context, CancellationToken ct = default)
        {
            await PrepareContextAsync(context, ct);
            RegisterChainDescriptions(context.StateData.Descriptions ?? Array.Empty<int>());

            var cards = context.StateData.SelectableCards ?? Array.Empty<DynamicCard>();
            var descriptions = context.StateData.Descriptions ?? Array.Empty<int>();
            var header = context.Header;
            bool opponentTurn = IsOpponentTurn(header);
            bool opponentChained = IsOpponent(header.LastChainPlayer);

            ConsoleUtils.PrintColored($"[BLUE-EYES] OnSelectChain turn {header.CurrentTurn} phase {(DuelPhase)header.CurrentPhase} current {header.CurrentPlayer} lastChain {header.LastChainPlayer} bot {_botPlayer}{(_botPlayerKnown ? "" : "?")} forced {context.StateData.Forced} | {string.Join(",", cards.Select(card => card.ID))}");

            // Protection / negation that is always good when it is offered against the opponent.
            if (opponentChained && TryFindChainCard(cards, BlueEyesCardId.BlueEyesSpiritDragon, out int spiritIndex) && IsSpiritDragonNegate(descriptions, spiritIndex))
                return Chain(spiritIndex, BlueEyesCardId.BlueEyesSpiritDragon);

            if (opponentChained && TryFindChainCard(cards, BlueEyesCardId.BlueEyesWhitePhantomBeast, out int phantomIndex) && descriptions.ElementAtOrDefault(phantomIndex) == Description(BlueEyesCardId.BlueEyesWhitePhantomBeast, 2))
            {
                SetPendingAction(PendingActionKind.Discard, BlueEyesCardId.BlueEyesWhitePhantomBeast, contextCode: (int)BlueEyesContext.None);
                return Chain(phantomIndex, BlueEyesCardId.BlueEyesWhitePhantomBeast);
            }

            if (opponentChained && TryFindChainCard(cards, BlueEyesCardId.MaidenOfWhite, out int maidenIndex) && descriptions.ElementAtOrDefault(maidenIndex) == Description(BlueEyesCardId.MaidenOfWhite, 2))
            {
                SetPendingAction(PendingActionKind.Revive, BlueEyesCardId.MaidenOfWhite, contextCode: (int)BlueEyesContext.TrueLight);
                return Chain(maidenIndex, BlueEyesCardId.MaidenOfWhite);
            }

            // The programmed interruption: hand traps only on the opponent's turn, against the opponent's chain link.
            for (int i = 0; i < cards.Length; i++)
            {
                if (cards[i].IsCode(HandTraps) && await ShouldUseHandTrap(cards[i], header))
                {
                    RegisterHandTrap(cards[i].ID, header);
                    SetPendingAction(PendingActionKind.TargetSelection, cards[i].ID, contextCode: (int)BlueEyesContext.HandTrapTarget);
                    ConsoleUtils.PrintColored($"[BLUE-EYES] INTERRUPTION: chaining {cards[i].ID} against the opponent.");
                    return Chain(i, cards[i].ID);
                }
            }

            // Our own deck triggers (Sage search, Kaibaman, Maiden revive, Deep-Eyes, White Phantom Beast, Jet...).
            if (!opponentTurn || !opponentChained)
            {
                var ownTrigger = cards
                    .Select((card, index) => new { Card = card, Index = index, Desc = descriptions.ElementAtOrDefault(index) })
                    .Where(x => !x.Card.IsCode(HandTraps) && !x.Card.IsCode(BlueEyesCardId.SuperPolymerization))
                    .Where(x => ShouldActivateOwnEffect(x.Card, x.Desc))
                    .OrderBy(x => TriggerPriority(x.Card))
                    .FirstOrDefault();

                if (ownTrigger != null)
                {
                    SetPendingForOwnEffect(ownTrigger.Card.ID, ownTrigger.Desc);
                    return Chain(ownTrigger.Index, ownTrigger.Card.ID);
                }
            }

            if (context.StateData.Forced && cards.Length > 0)
                return 0;

            return -1;
        }

        public override async Task<bool> OnSelectEffectYnAsync(DecisionContext<SelectEffectYnData> context, CancellationToken ct = default)
        {
            await PrepareContextAsync(context, ct);
            var card = context.StateData.EffectCard;
            int description = context.StateData.Description;

            if (card.IsCode(HandTraps))
            {
                bool use = await ShouldUseHandTrap(card, context.Header);
                if (use)
                {
                    RegisterHandTrap(card.ID, context.Header);
                    SetPendingAction(PendingActionKind.TargetSelection, card.ID, contextCode: (int)BlueEyesContext.HandTrapTarget);
                }
                return use;
            }

            if (card.IsCode(BlueEyesCardId.BlueEyesWhitePhantomBeast) && description == Description(BlueEyesCardId.BlueEyesWhitePhantomBeast, 1))
                return (await GetEnemyMonsterCardsAsync()).Any();

            if (ShouldActivateOwnEffect(card, description))
            {
                SetPendingForOwnEffect(card.ID, description);
                return true;
            }

            return await base.OnSelectEffectYnAsync(context, ct);
        }

        public override async Task<bool> OnSelectYesNoAsync(DecisionContext<SelectYesNoData> context, CancellationToken ct = default)
        {
            await PrepareContextAsync(context, ct);
            int cardId = context.StateData.Description >> 4;
            ConsoleUtils.PrintColored($"[BLUE-EYES] OnSelectYesNo desc {context.StateData.Description} (card {cardId})");

            // Guiding Flute second summon, Ultimate Fusion destruction, Tyrant set, etc.
            if (IsDeckCard(cardId))
                return true;

            return await base.OnSelectYesNoAsync(context, ct);
        }

        public override async Task<int> OnSelectOptionAsync(DecisionContext<SelectOptionData> context, CancellationToken ct = default)
        {
            await PrepareContextAsync(context, ct);
            var options = context.StateData.Options ?? Array.Empty<int>();
            ConsoleUtils.PrintColored($"[BLUE-EYES] OnSelectOption {string.Join(",", options)}");

            int trueLightSummon = Array.IndexOf(options, Description(BlueEyesCardId.TrueLight, 1));
            int trueLightSet = Array.IndexOf(options, Description(BlueEyesCardId.TrueLight, 2));
            if (trueLightSummon >= 0 || trueLightSet >= 0)
            {
                var hand = await GetBotHandCardsAsync();
                var grave = await GetBotGraveyardCardsAsync();
                bool bewdAvailable = hand.Concat(grave).Any(card => card.IsCode(BlueEyesCardId.BlueEyesWhiteDragon));
                if (trueLightSummon >= 0 && (bewdAvailable || trueLightSet < 0))
                    return trueLightSummon;
                return trueLightSet;
            }

            return await base.OnSelectOptionAsync(context, ct);
        }

        private async Task<bool> ShouldUseHandTrap(DynamicCard card, BotStateHeader header)
        {
            if (header.CurrentTurn != _handTrapTurn)
            {
                _handTrapTurn = header.CurrentTurn;
                _handTrapsUsedThisTurn = 0;
                _handTrapsUsedIds.Clear();
            }

            var phase = (DuelPhase)header.CurrentPhase;
            bool opponentTurn = IsOpponentTurn(header);
            bool opponentChained = IsOpponent(header.LastChainPlayer);
            bool mainPhase = phase is DuelPhase.Main1 or DuelPhase.Main2;

            // Never stack two of our hand traps on the same chain, and at most two per opponent turn.
            if (!opponentTurn || _handTrapsUsedThisTurn >= 2)
                return false;

            switch (card.ID)
            {
                case BlueEyesCardId.AshBlossom:
                case BlueEyesCardId.GhostOgre:
                    // Omega only offers them when the opponent's effect is a legal target (search / SS from deck / on-field effect).
                    return opponentChained && mainPhase && !_handTrapsUsedIds.Contains(card.ID);

                case BlueEyesCardId.EffectVeiler:
                case BlueEyesCardId.InfiniteImpermanence:
                    // Only if there is a face-up effect monster of theirs to stop, and in response to their play.
                    return opponentChained && mainPhase && (await GetEnemyMonsterCardsAsync(true)).Any(IsEffectMonster) && !_handTrapsUsedIds.Contains(card.ID);

                case BlueEyesCardId.DrollAndLockBird:
                    return mainPhase && !_handTrapsUsedIds.Contains(card.ID);

                case BlueEyesCardId.MulcharmyFuwalos:
                case BlueEyesCardId.MulcharmyPurulia:
                case BlueEyesCardId.MulcharmyMeowls:
                    // Draw engines: use as soon as the opponent starts playing in their Main Phase.
                    return mainPhase && !_handTrapsUsedIds.Any(id => id is BlueEyesCardId.MulcharmyFuwalos or BlueEyesCardId.MulcharmyPurulia or BlueEyesCardId.MulcharmyMeowls);

                case BlueEyesCardId.Nibiru:
                    return mainPhase && (await GetEnemyMonsterCardsAsync()).Count >= 3;
            }

            return false;
        }

        private void RegisterHandTrap(int cardId, BotStateHeader header)
        {
            if (header.CurrentTurn != _handTrapTurn)
            {
                _handTrapTurn = header.CurrentTurn;
                _handTrapsUsedThisTurn = 0;
                _handTrapsUsedIds.Clear();
            }

            _handTrapsUsedThisTurn++;
            _handTrapsUsedIds.Add(cardId);
        }

        private bool ShouldActivateOwnEffect(DynamicCard card, int description)
        {
            if (card.IsCode(BlueEyesCardId.SuperPolymerization))
                return false;

            if (card.IsCode(BlueEyesCardId.BlueEyesSpiritDragon))
                // Tribute-into-Synchro is not part of this version; GY negate is handled by the chain logic.
                return false;

            return IsDeckCard(card.ID) || IsDeckCard(card.Alias);
        }

        private void SetPendingForOwnEffect(int cardId, int description)
        {
            switch (cardId)
            {
                case BlueEyesCardId.SageWithEyesOfBlue:
                case BlueEyesCardId.DeepEyesWhiteDragon:
                    SetPendingAction(PendingActionKind.Search, cardId, contextCode: (int)BlueEyesContext.TunerSearch);
                    break;
                case BlueEyesCardId.KaibamanTheLegend:
                    SetPendingAction(
                        description == Description(BlueEyesCardId.KaibamanTheLegend, 1) ? PendingActionKind.Search : PendingActionKind.Revive,
                        cardId,
                        contextCode: (int)(description == Description(BlueEyesCardId.KaibamanTheLegend, 1) ? BlueEyesContext.KaibamanSearch : BlueEyesContext.TrueLight));
                    break;
                case BlueEyesCardId.SpiritWithEyesOfBlue:
                    SetPendingAction(PendingActionKind.Revive, cardId, contextCode: (int)BlueEyesContext.RoarSummon);
                    break;
            }

            MarkCardActivated(cardId);
        }

        private static int TriggerPriority(DynamicCard card) => card.ID switch
        {
            BlueEyesCardId.BlueEyesWhitePhantomBeast => 0,
            BlueEyesCardId.KaibamanTheLegend => 1,
            BlueEyesCardId.SageWithEyesOfBlue => 2,
            BlueEyesCardId.MaidenOfWhite => 3,
            BlueEyesCardId.DeepEyesWhiteDragon => 4,
            BlueEyesCardId.BlueEyesJetDragon => 5,
            _ => 10
        };

        private static bool IsSpiritDragonNegate(int[] descriptions, int index)
        {
            int description = descriptions.ElementAtOrDefault(index);
            return description == 0 || description == Description(BlueEyesCardId.BlueEyesSpiritDragon, 0);
        }

        private static bool TryFindChainCard(DynamicCard[] cards, int cardId, out int index)
        {
            index = Array.FindIndex(cards, card => card.IsCode(cardId));
            return index >= 0;
        }

        private int Chain(int index, int cardId)
        {
            ConsoleUtils.PrintColored($"[BLUE-EYES] Chain => {cardId}");
            MarkCardActivated(cardId);
            return index;
        }

        private bool IsOpponentTurn(BotStateHeader header) => header.CurrentPlayer != _botPlayer;

        private bool IsOpponent(int player) => player is 0 or 1 && player != _botPlayer;

        #endregion

        #region Selections

        public override async Task<IList<byte>?> OnSelectCardAsync(DecisionContext<SelectCardData> context, CancellationToken ct = default)
        {
            await PrepareContextAsync(context, ct);
            var state = context.StateData;
            var hint = (DHint)state.SelectionHint;
            var pending = (BlueEyesContext)PendingAction.ContextCode;
            ConsoleUtils.PrintColored($"[BLUE-EYES] OnSelectCard {hint} / {pending} min {state.Minimum} max {state.Maximum} | {string.Join(",", (state.SelectableCards ?? Array.Empty<DynamicCard>()).Select(card => card.ID))}");

            IList<byte>? selection = hint switch
            {
                DHint.ATOHAND => await SelectSearch(state),
                DHint.SPSUMMON or DHint.TOFIELD => await SelectSummonFromDeck(state),
                DHint.DISCARD => SelectByPriority(state, DiscardPriority),
                DHint.TARGET when pending == BlueEyesContext.SageTarget => SelectByPriority(state, MaterialPriority),
                DHint.TOGRAVE when pending == BlueEyesContext.SageTarget => SelectByPriority(state, MaterialPriority),
                DHint.SMATERIAL or DHint.FMATERIAL or DHint.LMATERIAL or DHint.XMATERIAL => SelectByPriority(state, MaterialPriority),
                DHint.TODECK => SelectByPriority(state, MaterialPriority),
                DHint.CONFIRM => SelectFirst(state),
                _ => null
            };

            if (selection != null)
                return selection;

            return await base.OnSelectCardAsync(context, ct);
        }

        public override async Task<IList<byte>?> OnSelectUnselectCardAsync(DecisionContext<SelectUnselectCardData> context, CancellationToken ct = default)
        {
            await PrepareContextAsync(context, ct);
            var state = context.StateData;
            ConsoleUtils.PrintColored($"[BLUE-EYES] OnSelectUnselect {(DHint)state.SelectionHint} min {state.Minimum} max {state.Maximum} | {string.Join(",", (state.SelectableCards ?? Array.Empty<DynamicCard>()).Select(card => card.ID))}");

            var cards = state.SelectableCards ?? Array.Empty<DynamicCard>();
            if (cards.Length == 0 || state.Minimum <= 0)
                return await base.OnSelectUnselectCardAsync(context, ct);

            int[] priority = (DHint)state.SelectionHint == DHint.DISCARD ? DiscardPriority : MaterialPriority;
            return cards
                .Select((card, index) => new { Card = card, Index = index })
                .OrderBy(x => PriorityOf(x.Card, priority))
                .Take(Math.Max(1, state.Minimum))
                .Select(x => (byte)x.Index)
                .ToList();
        }

        public override async Task<IList<byte>?> OnSelectSumAsync(DecisionContext<SelectSumData> context, CancellationToken ct = default)
        {
            await PrepareContextAsync(context, ct);
            var state = context.StateData;
            var cards = state.SelectableCards ?? Array.Empty<DynamicCard>();

            // Same search as the wrapper helper, but over cards sorted so the cheapest materials are tried first.
            var ordered = cards
                .Select((card, index) => new { Card = card, Index = index })
                .OrderBy(x => PriorityOf(x.Card, MaterialPriority))
                .ToArray();

            var reordered = state with { SelectableCards = ordered.Select(x => x.Card).ToArray() };
            var picked = BotActionUtilities.SelectSum(reordered);
            if (picked != null)
            {
                ClearPendingAction();
                return picked.Select(i => (byte)ordered[i].Index).ToList();
            }

            return await base.OnSelectSumAsync(context, ct);
        }

        public override async Task<CardPosition> OnSelectPositionAsync(DecisionContext<SelectPositionData> context, CancellationToken ct = default)
        {
            await PrepareContextAsync(context, ct);
            var positions = context.StateData.Positions ?? Array.Empty<byte>();

            // Lv1 tuners are better in Defense; dragons attack.
            CardPosition wanted = context.StateData.CardID is BlueEyesCardId.SageWithEyesOfBlue or BlueEyesCardId.MaidenOfWhite or BlueEyesCardId.KaibamanTheLegend
                ? CardPosition.FaceUpDefence
                : CardPosition.FaceUpAttack;

            if (positions.Contains((byte)wanted))
                return wanted;

            return await base.OnSelectPositionAsync(context, ct);
        }

        private async Task<IList<byte>?> SelectSearch(SelectCardData state)
        {
            var hand = await GetBotHandCardsAsync();
            var spellZone = await GetPlayerCardsInZoneAsync(CardLocation.SpellZone);
            var monsters = await GetBotMonsterCardsAsync();
            bool normalSummonUsed = WasNormalSummonUsed();
            var cards = state.SelectableCards ?? Array.Empty<DynamicCard>();

            var tunerOrder = new List<int>();
            if (!normalSummonUsed && !hand.Any(card => card.IsCode(BlueEyesCardId.KaibamanTheLegend)))
                tunerOrder.Add(BlueEyesCardId.KaibamanTheLegend);
            if (!hand.Any(card => card.IsCode(BlueEyesCardId.MaidenOfWhite)))
                tunerOrder.Add(BlueEyesCardId.MaidenOfWhite);
            tunerOrder.AddRange(new[] { BlueEyesCardId.SageWithEyesOfBlue, BlueEyesCardId.KaibamanTheLegend, BlueEyesCardId.MaidenOfWhite });

            bool hasTrueLight = hand.Concat(spellZone).Any(card => card.IsCode(BlueEyesCardId.TrueLight));
            var spellOrder = new List<int>();
            if (!hasTrueLight)
                spellOrder.Add(BlueEyesCardId.TrueLight);
            spellOrder.AddRange(new[] { BlueEyesCardId.RoarOfTheBlueEyedDragons, BlueEyesCardId.GuidingFlute, BlueEyesCardId.MausoleumOfWhite, BlueEyesCardId.UltimateFusion, BlueEyesCardId.TrueLight });

            var blueEyesOrder = new[]
            {
                BlueEyesCardId.BlueEyesWhitePhantomBeast,
                BlueEyesCardId.DeepEyesWhiteDragon,
                BlueEyesCardId.BlueEyesJetDragon,
                BlueEyesCardId.BlueEyesWhiteDragon
            };

            var order = (BlueEyesContext)PendingAction.ContextCode == BlueEyesContext.KaibamanSearch
                ? blueEyesOrder.Concat(tunerOrder).Concat(spellOrder)
                : tunerOrder.Concat(spellOrder).Concat(blueEyesOrder);

            // Wishes adds two different cards (Tuner + Spell/Trap); others add one.
            var result = new List<byte>();
            foreach (int id in order.Distinct())
            {
                if (result.Count >= Math.Max(1, state.Minimum))
                    break;
                int index = Array.FindIndex(cards, card => card.IsCode(id) && !result.Contains((byte)Array.IndexOf(cards, card)));
                if (index >= 0 && !result.Contains((byte)index))
                    result.Add((byte)index);
            }

            if (result.Count >= state.Minimum && result.Count > 0)
            {
                ClearPendingAction();
                return result;
            }

            return null;
        }

        private async Task<IList<byte>?> SelectSummonFromDeck(SelectCardData state)
        {
            var cards = state.SelectableCards ?? Array.Empty<DynamicCard>();
            bool enemyHasMonsters = (await GetEnemyMonsterCardsAsync()).Any();

            var order = enemyHasMonsters
                ? new[] { BlueEyesCardId.BlueEyesWhitePhantomBeast, BlueEyesCardId.BlueEyesWhiteDragon, BlueEyesCardId.BlueEyesJetDragon, BlueEyesCardId.DeepEyesWhiteDragon, BlueEyesCardId.MaidenOfWhite, BlueEyesCardId.SageWithEyesOfBlue }
                : new[] { BlueEyesCardId.BlueEyesWhiteDragon, BlueEyesCardId.BlueEyesWhitePhantomBeast, BlueEyesCardId.BlueEyesJetDragon, BlueEyesCardId.DeepEyesWhiteDragon, BlueEyesCardId.MaidenOfWhite, BlueEyesCardId.SageWithEyesOfBlue };

            var selection = SelectByPriority(state, order);
            if (selection != null)
                ClearPendingAction();
            return selection;
        }

        private static IList<byte>? SelectByPriority(SelectCardData state, int[] priority)
        {
            var cards = state.SelectableCards ?? Array.Empty<DynamicCard>();
            if (cards.Length == 0 || state.Minimum > cards.Length)
                return null;

            return cards
                .Select((card, index) => new { Card = card, Index = index })
                .OrderBy(x => PriorityOf(x.Card, priority))
                .Take(Math.Max(1, state.Minimum))
                .Select(x => (byte)x.Index)
                .ToList();
        }

        private static IList<byte>? SelectFirst(SelectCardData state) =>
            (state.SelectableCards ?? Array.Empty<DynamicCard>()).Length >= state.Minimum
                ? BotActionUtilities.BuildSequentialListSelection(Math.Max(1, state.Minimum))
                : null;

        private static int PriorityOf(DynamicCard card, int[] priority)
        {
            int index = Array.FindIndex(priority, id => card.IsCode(id));
            return index >= 0 ? index : priority.Length + (card.IsCode(HandTraps) ? 100 : 0);
        }

        private bool WasNormalSummonUsed() => _normalSummonTurn == CurrentHeader.CurrentTurn;

        #endregion

        #region Helpers

        private static int Description(int cardId, int strIndex) => cardId * 16 + strIndex;

        /// <summary>
        /// Same as TryGetActivableEffect, but gives up on an effect after two attempts in the same turn so a
        /// negated or cancelled activation cannot keep the bot looping in the Main Phase.
        /// </summary>
        private bool Offer(IdleCmdData state, int cardId, int strIndex, out DynamicCard card)
        {
            if (_activationAttempts.TryGetValue((cardId, strIndex), out int attempts) && attempts >= 2)
            {
                card = default;
                return false;
            }

            return TryGetActivableEffect(state, cardId, strIndex, out card);
        }

        /// <summary>
        /// Finds an activable entry for the card. strIndex >= 0 requires the matching effect description
        /// (cardId * 16 + strIndex); -1 accepts any entry for that card.
        /// </summary>
        private static bool TryGetActivableEffect(IdleCmdData state, int cardId, int strIndex, out DynamicCard card)
        {
            card = default;
            var activable = state.ActivableCards ?? Array.Empty<DynamicCard>();
            foreach (var candidate in activable)
            {
                if (!candidate.IsCode(cardId))
                    continue;

                if (strIndex < 0 || (candidate.ActionActivateIndex ?? Array.Empty<ActivationCardIndex>()).Any(action => action.ActionDescription == Description(cardId, strIndex)))
                {
                    card = candidate;
                    return true;
                }
            }

            return false;
        }

        private static readonly HashSet<int> DeckCardIds = typeof(BlueEyesCardId)
            .GetFields()
            .Where(field => field.IsLiteral && field.FieldType == typeof(int))
            .Select(field => (int)field.GetRawConstantValue()!)
            .ToHashSet();

        private static bool IsDeckCard(int cardId) => cardId != 0 && DeckCardIds.Contains(cardId) && !HandTraps.Contains(cardId);

        #endregion
    }
}
