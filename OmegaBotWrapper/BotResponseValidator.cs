using OmegaBotWrapper.Enum;
using OmegaBotWrapper.States;
using OmegaBotWrapper.Struct;

namespace OmegaBotWrapper
{
    /// <summary>
    /// Validates bot responses before they are serialized into packets sent to Omega.
    /// Invalid responses are corrected to the safest legal value and logged.
    /// </summary>
    internal static class BotResponseValidator
    {
        // ---- SelectBattleCmd -----------------------------------------------

        private static int AttackIndex(DynamicCard c) =>
            c.ActionIndex is { Length: > 1 } ? c.ActionIndex[(int)BattleAction.Attack] : -1;

        // Rebuild from this prompt only. Omega can retain Main Phase entries on the same card.
        public static void SanitizeBattleCmd(ref BattleCmdData state, int botId)
        {
            var cards = state.ActivableCards ?? Array.Empty<DynamicCard>();
            var descriptions = state.ActivableDescriptions ?? Array.Empty<int>();
            int count = descriptions.Length > 0 ? descriptions.Length : cards.Length;
            var clean = new List<DynamicCard>();
            foreach (var original in cards)
            {
                var card = original;
                var entries = original.ActionActivateIndex ?? Array.Empty<ActivationCardIndex>();
                var valid = entries.Where(x => IsOwnEntry(original, x, count, descriptions)).Distinct().ToList();
                // With exactly one card and one action, the wire index is necessarily zero.
                if (valid.Count == 0 && cards.Length == 1 && count == 1)
                {
                    var only = new ActivationCardIndex { ActionIndex = 0, ActionDescription = descriptions.FirstOrDefault() };
                    if (IsOwnEntry(original, only, count, descriptions)) valid.Add(only);
                }
                if (valid.Count == 0 && descriptions.Length > 0)
                {
                    // A unique effect owner can recover a displaced index, never guess between copies.
                    foreach (var old in entries.Where(x => x.ActionDescription >= SystemStringLimit))
                    {
                        int owner = old.ActionDescription >> 4;
                        if (cards.Count(c => c.ID == owner || c.Alias == owner) != 1 ||
                            descriptions.Count(d => d == old.ActionDescription) != 1) continue;
                        var mapped = old;
                        mapped.ActionIndex = Array.IndexOf(descriptions, old.ActionDescription);
                        if (IsOwnEntry(card, mapped, count, descriptions)) valid.Add(mapped);
                    }
                }
                BotLogger.Log(botId, "BattleCmd", $"ID={card.ID} activations [{string.Join(",", entries.Select(x => $"{x.ActionIndex}/{x.ActionDescription}"))}] -> [{string.Join(",", valid.Select(x => $"{x.ActionIndex}/{x.ActionDescription}"))}]");
                if (valid.Count == 0) continue;
                card.ActionActivateIndex = valid.ToArray();
                clean.Add(card);
            }
            // Two different cards claiming the same generic wire index cannot both own it.
            var conflicts = clean.SelectMany(c => c.ActionActivateIndex.Select(e => e.ActionIndex).Distinct())
                .GroupBy(i => i).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
            if (conflicts.Count > 0)
            {
                BotLogger.Warn(botId, $"[SelectBattleCmd] Ambiguous activation indexes: {string.Join(",", conflicts)}");
                for (int i = 0; i < clean.Count; i++)
                {
                    var card = clean[i];
                    card.ActionActivateIndex = card.ActionActivateIndex.Where(e => !conflicts.Contains(e.ActionIndex)).ToArray();
                    clean[i] = card;
                }
            }
            state.ActivableCards = clean.Where(c => c.ActionActivateIndex.Length > 0).ToArray();
            var attackers = state.AttackableCards ?? Array.Empty<DynamicCard>();
            var known = attackers.GroupBy(AttackIndex).Where(g => g.Key >= 0 && g.Key < attackers.Length &&
                g.Count() == 1).Select(g => g.Key).ToHashSet();
            var missing = new Queue<int>(Enumerable.Range(0, attackers.Length).Where(i => !known.Contains(i)));
            for (int i = 0; i < attackers.Length; i++)
            {
                int current = AttackIndex(attackers[i]);
                if (known.Contains(current)) continue;
                var indices = attackers[i].ActionIndex?.ToArray() ?? Array.Empty<int>();
                if (indices.Length < 2) Array.Resize(ref indices, 2);
                // Preserve every unambiguous index; assign remaining slots in prompt order.
                int repaired = missing.Dequeue();
                indices[(int)BattleAction.Attack] = repaired;
                attackers[i].ActionIndex = indices;
                BotLogger.Warn(botId, $"[SelectBattleCmd] ID={attackers[i].ID} attack {current} -> {repaired}");
            }
            state.AttackableCards = attackers;
        }

        public static BattleCmdResponse ValidateBattleCmd(BattleCmdResponse response, BattleCmdData state, int botId, int? originalCount = null)
        {
            var attackers = state.AttackableCards ?? Array.Empty<DynamicCard>();
            var cards = state.ActivableCards ?? Array.Empty<DynamicCard>();
            var descriptions = state.ActivableDescriptions ?? Array.Empty<int>();
            int count = descriptions.Length > 0 ? descriptions.Length : originalCount ?? cards.Length;
            bool legal = response.Action switch
            {
                BattleAction.Activate => cards.Count(c => c.ActionActivateIndex?.Any(e =>
                    e.ActionIndex == response.Index && IsOwnEntry(c, e, count, descriptions)) == true) == 1,
                BattleAction.Attack => response.Index < attackers.Length && attackers.Count(c => AttackIndex(c) == response.Index) == 1,
                BattleAction.ToMainPhaseTwo => state.CanMainPhaseTwo,
                BattleAction.ToEndPhase => state.CanEndPhase,
                _ => false
            };
            if (legal) return response;
            BotLogger.Warn(botId, $"[SelectBattleCmd] Rejected {response.Action} index {response.Index}. Choosing a legal alternative.");
            var safe = attackers.Where(c => !c.Attacked && c.CanDirectAttack && c.Attack > 0 &&
                AttackIndex(c) >= 0 && AttackIndex(c) < attackers.Length &&
                attackers.Count(other => AttackIndex(other) == AttackIndex(c)) == 1).OrderByDescending(c => c.Attack).FirstOrDefault();
            if (safe.ID > 0) return safe.DeclareAttack();
            if (state.CanMainPhaseTwo) return BattleAction.ToMainPhaseTwo;
            if (state.CanEndPhase) return BattleAction.ToEndPhase;
            if (attackers.Length > 0) return (BattleAction.Attack, 0);
            foreach (var card in cards)
                foreach (var entry in card.ActionActivateIndex ?? Array.Empty<ActivationCardIndex>())
                    if (IsOwnEntry(card, entry, count, descriptions)) return (BattleAction.Activate, (ushort)entry.ActionIndex);
            return BattleAction.ToEndPhase;
        }

        // ---- SelectIdleCmd ------------------------------------------------

        /// <summary>
        /// Validates an IdleCmd response.
        /// Fallback: ToEndPhase.
        /// </summary>
        public static IdleCmdResponse ValidateIdleCmd(IdleCmdResponse response, IdleCmdData state, int botId)
        {
            int actionVal = (int)response.Action;
            if (actionVal < 0 || actionVal > 8)
            {
                BotLogger.Warn(botId, $"[SelectIdleCmd] Invalid Action={actionVal}, expected 0-8. Falling back to ToEndPhase.");
                return MainAction.ToEndPhase;
            }

            if (response.Action == MainAction.ToBattlePhase && !state.CanBattlePhase)
            {
                BotLogger.Warn(botId, $"[SelectIdleCmd] ToBattlePhase chosen but CanBattlePhase=false. Falling back to ToEndPhase.");
                return MainAction.ToEndPhase;
            }

            if (response.Action == MainAction.ShuffleHand && !state.CanShuffleHand)
            {
                BotLogger.Warn(botId, $"[SelectIdleCmd] ShuffleHand chosen but CanShuffleHand=false. Falling back to ToEndPhase.");
                return MainAction.ToEndPhase;
            }

            // Card actions: the index must be one Omega offered in this prompt. An index it did not offer is
            // answered with MSG_RETRY, and Omega makes the bot surrender on the spot.
            var offered = OfferedIndexes(response.Action, state);
            if (offered != null && !offered.Contains(response.Index))
            {
                BotLogger.Warn(botId, $"[SelectIdleCmd] {response.Action} index {response.Index} was not offered (offered: [{string.Join(",", offered.OrderBy(i => i))}]). Falling back to {IdleFallback(state)}.");
                return IdleFallback(state);
            }

            return response;
        }

        /// <summary>
        /// Omega sometimes attaches stale activation entries to a card: entries from an earlier prompt, or entries
        /// that belong to another card (their description is another card's id * 16 + n), with indexes the
        /// current prompt does not offer. A brain that takes ActionActivateIndex[0] then sends an invalid index
        /// and Omega makes the bot surrender. Drop those entries before any brain sees the prompt.
        /// </summary>
        private const int SystemStringLimit = 100000;

        /// <summary>
        /// Omega sometimes repeats, after an attack, the entry of the monster that just attacked (same id, zone and
        /// ATK, Attacked=false) while its action index is the one of a monster that has not attacked yet (seen live:
        /// Whisker, zone 2, listed again with Surge's index; the attack declared was Surge's). A brain that reads ATK
        /// from that entry counts the wrong damage. Entries in a zone that already attacked this turn are rewritten
        /// with the attacker of the previous prompt that the new prompt no longer shows, keeping the action index.
        /// When that mapping is not one-to-one (a monster that may attack twice) the entry is left as it is.
        /// Returns how many entries were repaired.
        /// </summary>
        public static int RepairStaleAttackers(ref BattleCmdData state, DynamicCard[]? previous, IReadOnlyDictionary<int, int> attackedZones, int botId)
        {
            var cards = state.AttackableCards;
            if (cards == null || cards.Length == 0 || previous == null || attackedZones.Count == 0)
                return 0;
            // Stale = the same monster that already attacked from that zone (a new monster summoned there is real).
            var stale = Enumerable.Range(0, cards.Length)
                .Where(i => attackedZones.TryGetValue(cards[i].CurrentCoordinates.Sequence, out int attackerId) && attackerId == cards[i].ID)
                .ToList();
            if (stale.Count == 0)
                return 0;
            var shownZones = new HashSet<int>(cards.Select(card => (int)card.CurrentCoordinates.Sequence));
            var missing = previous
                .Where(card => !attackedZones.ContainsKey(card.CurrentCoordinates.Sequence) && !shownZones.Contains(card.CurrentCoordinates.Sequence))
                .OrderBy(card => card.CurrentCoordinates.Sequence)
                .ToList();
            if (missing.Count != stale.Count)
                return 0;
            for (int k = 0; k < stale.Count; k++)
            {
                int i = stale[k];
                var replacement = missing[k];
                BotLogger.Warn(botId, $"[SelectBattleCmd] Stale attacker entry: ID={cards[i].ID} Zone={cards[i].CurrentCoordinates.Sequence} already attacked; " +
                    $"index {string.Join(",", cards[i].ActionIndex ?? Array.Empty<int>())} belongs to ID={replacement.ID} Zone={replacement.CurrentCoordinates.Sequence}.");
                replacement.ActionIndex = cards[i].ActionIndex;
                replacement.Attacked = false;
                cards[i] = replacement;
            }
            return stale.Count;
        }

        public static void SanitizeIdleCmd(ref IdleCmdData state, int botId)
        {
            var cards = state.ActivableCards;
            if (cards == null)
                return;
            int offered = state.ActivableDescriptions?.Length ?? 0;
            for (int i = 0; i < cards.Length; i++)
            {
                var entries = cards[i].ActionActivateIndex;
                if (entries == null || entries.Length == 0)
                    continue;
                var card = cards[i];
                var descriptions = state.ActivableDescriptions ?? Array.Empty<int>();
                var kept = entries.Where(e => IsOwnEntry(card, e, offered, descriptions)).ToArray();
                if (kept.Length == entries.Length)
                    continue;
                BotLogger.Warn(botId, $"[SelectIdleCmd] Dropped stale activation entries on card {cards[i].ID}: " +
                    $"[{string.Join(" ", entries.Select(e => $"{e.ActionIndex}:desc{e.ActionDescription}"))}] -> " +
                    $"[{string.Join(" ", kept.Select(e => $"{e.ActionIndex}:desc{e.ActionDescription}"))}] (offered {offered}).");
                cards[i].ActionActivateIndex = kept;
            }
            // A card left with no offered activation is not activable in this prompt.
            if (cards.Any(c => c.ActionActivateIndex != null && c.ActionActivateIndex.Length == 0))
                state.ActivableCards = cards.Where(c => c.ActionActivateIndex == null || c.ActionActivateIndex.Length > 0).ToArray();
        }

        private static bool IsOwnEntry(DynamicCard card, ActivationCardIndex entry, int offered, int[] descriptions)
        {
            if (entry.ActionIndex < 0 || entry.ActionIndex >= offered)
                return false;
            // The prompt's own description list says what each offered index is: an entry that disagrees is stale
            // (seen live: Pendulum Treasure carried Graflare's old hand-summon index 1 while index 1 was Treasure).
            if (descriptions.Length == offered && descriptions[entry.ActionIndex] != entry.ActionDescription)
                return false;
            // 1160 = "activate as a Pendulum scale": a non-Pendulum card carrying it holds another card's entry.
            if (entry.ActionDescription == 1160 && (card.Type & 0x1000000) == 0)
                return false;
            // Effect descriptions are cardId * 16 + n. 0 and system strings (e.g. 1160 = activate as a Pendulum
            // scale) are generic activations and belong to the card that carries them.
            if (entry.ActionDescription >= SystemStringLimit)
            {
                int owner = entry.ActionDescription >> 4;
                if (owner != card.ID && (card.Alias == 0 || owner != card.Alias))
                    return false;
            }
            return true;
        }

        /// <summary>Indexes Omega offered for a card action, or null for phase actions.</summary>
        private static HashSet<int>? OfferedIndexes(MainAction action, IdleCmdData state)
        {
            if (action == MainAction.Activate)
            {
                // The prompt offers exactly ActivableDescriptions.Length activations (indexes 0..n-1).
                int offered = state.ActivableDescriptions?.Length ?? 0;
                var activate = new HashSet<int>();
                foreach (var card in state.ActivableCards ?? Array.Empty<DynamicCard>())
                    foreach (var entry in card.ActionActivateIndex ?? Array.Empty<ActivationCardIndex>())
                        if (entry.ActionIndex >= 0 && entry.ActionIndex < offered)
                            activate.Add(entry.ActionIndex);
                return activate;
            }

            DynamicCard[]? list = action switch
            {
                MainAction.Summon => state.SummonableCards,
                MainAction.SpSummon => state.SpecialSummonableCards,
                MainAction.Repos => state.ReposableCards,
                MainAction.SetMonster => state.MonsterSetableCards,
                MainAction.SetSpell => state.SpellSetableCards,
                _ => null
            };
            if (list == null && action is MainAction.ToBattlePhase or MainAction.ToEndPhase or MainAction.ShuffleHand)
                return null;

            var indexes = new HashSet<int>();
            foreach (var card in list ?? Array.Empty<DynamicCard>())
                if (card.ActionIndex != null && card.ActionIndex.Length > (int)action && card.ActionIndex[(int)action] >= 0 &&
                    (action != MainAction.Repos || BotActionUtilities.ValidRepos(card, list!)))
                    indexes.Add(card.ActionIndex[(int)action]);
            return indexes;
        }

        // Moving on to the next phase keeps the duel alive; the brain re-plans at the next prompt.
        private static IdleCmdResponse IdleFallback(IdleCmdData state) =>
            state.CanBattlePhase ? MainAction.ToBattlePhase : MainAction.ToEndPhase;

        // ---- SelectCard / SelectUnselectCard / SelectTribute / SelectSum ---

        /// <summary>
        /// Validates a card-selection response (used by SelectCard, SelectUnselectCard, SelectTribute, SelectSum).
        /// Corrects count to satisfy [minimum, maximum] and removes out-of-bounds indexes.
        /// Fallback: indexes 0..minimum-1.
        /// </summary>
        public static IList<byte> ValidateCardSelection(
            IList<byte>? response,
            int minimum, int maximum, int selectableCount,
            string stateName, int botId)
        {
            response ??= Array.Empty<byte>();

            // Remove out-of-bounds indexes
            var valid = response.Where(idx => idx < selectableCount).ToList();
            if (valid.Count != response.Count)
                BotLogger.Warn(botId, $"[{stateName}] Removed {response.Count - valid.Count} out-of-bounds index(es) (selectableCount={selectableCount}). Original: [{string.Join(",", response)}]");

            // Clamp to maximum
            if (valid.Count > maximum)
            {
                BotLogger.Warn(botId, $"[{stateName}] Selection count {valid.Count} > maximum {maximum}. Truncating.");
                valid = valid.Take(maximum).ToList();
            }

            // Pad to minimum using first unused indexes
            if (valid.Count < minimum)
            {
                BotLogger.Warn(botId, $"[{stateName}] Selection count {valid.Count} < minimum {minimum}. Padding with sequential indexes.");
                for (byte i = 0; i < selectableCount && valid.Count < minimum; i++)
                    if (!valid.Contains(i))
                        valid.Add(i);
            }

            return valid;
        }

        // ---- SelectChain --------------------------------------------------

        /// <summary>
        /// Validates a chain selection.
        /// -1 is only valid when state.Forced == false.
        /// Positive index must be within SelectableCards range.
        /// Fallback: 0 (first chain) when forced, -1 when not.
        /// </summary>
        public static int ValidateSelectChain(int response, SelectChainData state, int botId)
        {
            if (response == -1)
            {
                if (state.Forced)
                {
                    BotLogger.Warn(botId, $"[SelectChain] Returned -1 (no chain) but selection is Forced. Falling back to 0.");
                    return 0;
                }
                return -1;
            }

            int cardCount = state.SelectableCards?.Length ?? 0;
            if (response < 0 || response >= cardCount)
            {
                BotLogger.Warn(botId, $"[SelectChain] Index={response} out of range [0,{cardCount - 1}]. Falling back to {(state.Forced ? 0 : -1)}.");
                return state.Forced ? 0 : -1;
            }

            return response;
        }

        // ---- SelectCounter ------------------------------------------------

        /// <summary>
        /// Validates counter amounts.
        /// Each amount must be 0..Counters[i]; total must equal RequiredQuantity.
        /// Fallback: redistribute from front to satisfy total.
        /// </summary>
        public static IList<short> ValidateSelectCounter(IList<short> response, SelectCounterData state, int botId)
        {
            var counters = state.Counters ?? Array.Empty<short>();
            var result = response?.ToList() ?? new List<short>();

            // Pad or trim to match Counters length
            while (result.Count < counters.Length) result.Add(0);
            if (result.Count > counters.Length)
            {
                BotLogger.Warn(botId, $"[SelectCounter] Response count {result.Count} != Counters length {counters.Length}. Trimming.");
                result = result.Take(counters.Length).ToList();
            }

            // Clamp each amount to what that card actually has
            bool clamped = false;
            for (int i = 0; i < result.Count; i++)
            {
                if (result[i] < 0) { result[i] = 0; clamped = true; }
                else if (result[i] > counters[i]) { result[i] = counters[i]; clamped = true; }
            }
            if (clamped)
                BotLogger.Warn(botId, $"[SelectCounter] Clamped one or more amounts to available counter limits.");

            // Check total
            short total = (short)result.Sum(x => x);
            if (total == state.RequiredQuantity)
                return result;

            // Redistribute to hit RequiredQuantity
            BotLogger.Warn(botId, $"[SelectCounter] Total={total} != RequiredQuantity={state.RequiredQuantity}. Redistributing.");
            var fixed_ = Enumerable.Repeat((short)0, counters.Length).ToList();
            short need = state.RequiredQuantity;
            for (int i = 0; i < counters.Length && need > 0; i++)
            {
                short take = (short)Math.Min(counters[i], need);
                fixed_[i] = take;
                need -= take;
            }
            if (need > 0)
                BotLogger.Warn(botId, $"[SelectCounter] Not enough total counters available ({counters.Sum(x => x)}) to satisfy RequiredQuantity={state.RequiredQuantity}.");
            return fixed_;
        }

        // ---- SelectDisfield / SelectPlace ---------------------------------

        /// <summary>
        /// Validates a zone selection response for SelectDisfield or SelectPlace.
        /// The response is a 4-byte LE int: [controller, location, seq, 0].
        /// Validates that seq (byte 2) is 0-6 and that the corresponding zone
        /// bit is set in Filter.
        /// Fallback: first zone bit set in Filter.
        /// </summary>
        public static int ValidateZoneSelection(int response, int filter, byte expectedPlayer, byte expectedLocation, string stateName, int botId)
        {
            byte[] bytes = BitConverter.GetBytes(response);
            byte player = bytes[0];
            byte location = bytes[1];
            byte seq = bytes[2];

            bool anyIssue = false;

            if (player != expectedPlayer)
            {
                BotLogger.Warn(botId, $"[{stateName}] Response Player={player} != expected {expectedPlayer}. Correcting.");
                bytes[0] = expectedPlayer;
                anyIssue = true;
            }

            if (location != expectedLocation)
            {
                BotLogger.Warn(botId, $"[{stateName}] Response Location=0x{location:X2} != expected 0x{expectedLocation:X2}. Correcting.");
                bytes[1] = expectedLocation;
                anyIssue = true;
            }

            if (seq > 6)
            {
                BotLogger.Warn(botId, $"[{stateName}] Zone seq={seq} is out of range (0-6). Will recompute from Filter=0x{filter:X8}.");
                anyIssue = true;
                seq = 7; // force recompute below
            }
            else if (!IsZoneBitSet(seq, filter))
            {
                BotLogger.Warn(botId, $"[{stateName}] Zone seq={seq} not available in Filter=0x{filter:X8}. Will pick first available.");
                anyIssue = true;
                seq = 7; // force recompute below
            }

            if (anyIssue)
            {
                // Recompute seq from filter
                byte corrected = FindFirstZoneBit(filter);
                if (corrected > 6)
                    BotLogger.Warn(botId, $"[{stateName}] No valid zone bits in Filter=0x{filter:X8}, defaulting to seq=0.");
                bytes[2] = corrected <= 6 ? corrected : (byte)0;
                bytes[3] = 0;
                return BitConverter.ToInt32(bytes, 0);
            }

            return response;
        }

        private static bool IsZoneBitSet(byte seq, int filter) => (filter & (1 << seq)) != 0;

        private static byte FindFirstZoneBit(int filter)
        {
            for (byte seq = 0; seq < 7; seq++)
                if ((filter & (1 << seq)) != 0)
                    return seq;
            return 0;
        }

        // ---- SelectOption -------------------------------------------------

        /// <summary>
        /// Validates a SelectOption index.
        /// Fallback: 0.
        /// </summary>
        public static int ValidateSelectOption(int response, SelectOptionData state, int botId)
        {
            int count = state.Options?.Length ?? 0;
            if (count == 0)
            {
                BotLogger.Warn(botId, $"[SelectOption] Options array is empty. Returning 0.");
                return 0;
            }
            if (response < 0 || response >= count)
            {
                BotLogger.Warn(botId, $"[SelectOption] Index={response} out of range [0,{count - 1}]. Falling back to 0.");
                return 0;
            }
            return response;
        }

        // ---- RockPaperScissors --------------------------------------------

        /// <summary>
        /// Validates RPS choice: must be 1 (scissors), 2 (rock), or 3 (paper).
        /// Fallback: 1.
        /// </summary>
        public static byte ValidateRockPaperScissors(byte response, int botId)
        {
            if (response < 1 || response > 3)
            {
                BotLogger.Warn(botId, $"[RockPaperScissors] Value={response} invalid (expected 1-3). Falling back to 1.");
                return 1;
            }
            return response;
        }

        // ---- SelectPosition -----------------------------------------------

        /// <summary>
        /// Validates a position selection.
        /// Response must be one of the values in state.Positions.
        /// Fallback: first available position.
        /// </summary>
        public static CardPosition ValidateSelectPosition(CardPosition response, SelectPositionData state, int botId)
        {
            var positions = state.Positions;
            if (positions == null || positions.Length == 0)
            {
                BotLogger.Warn(botId, $"[SelectPosition] Positions array is empty. Returning FaceUpAttack.");
                return CardPosition.FaceUpAttack;
            }
            if (!positions.Contains((byte)response))
            {
                BotLogger.Warn(botId, $"[SelectPosition] Position=0x{(byte)response:X2} not in available positions [{string.Join(",", positions.Select(p => $"0x{p:X2}"))}]. Falling back to first.");
                return (CardPosition)positions[0];
            }
            return response;
        }

        // ---- SortCard -----------------------------------------------------

        /// <summary>
        /// Validates a sort-card response (must be a permutation of 0..N-1).
        /// Fallback: sequential order 0..N-1.
        /// </summary>
        public static IList<byte> ValidateSortCard(IList<byte> response, SortCardData state, int botId)
        {
            int n = state.SelectableCards?.Length ?? 0;
            var sequential = Enumerable.Range(0, n).Select(i => (byte)i).ToList();

            if (response == null || response.Count != n)
            {
                BotLogger.Warn(botId, $"[SortCard] Response count {response?.Count ?? 0} != expected {n}. Falling back to sequential order.");
                return sequential;
            }

            bool hasOutOfBounds = response.Any(idx => idx >= n);
            bool hasDuplicates = response.Distinct().Count() != n;

            if (hasOutOfBounds || hasDuplicates)
            {
                BotLogger.Warn(botId, $"[SortCard] Response is not a valid permutation of 0-{n - 1} (outOfBounds={hasOutOfBounds}, duplicates={hasDuplicates}). Falling back to sequential.");
                return sequential;
            }

            return response;
        }

        // ---- AnnounceAttribute --------------------------------------------

        /// <summary>
        /// Validates an AnnounceAttribute response.
        /// Count must equal RequiredCount; each attribute must be in SelectableOptions.
        /// Fallback: first RequiredCount options cast to CardAttribute.
        /// </summary>
        public static IList<CardAttribute> ValidateAnnounceAttribute(IList<CardAttribute> response, AnnounceAttributeData state, int botId)
        {
            var options = state.SelectableOptions ?? Array.Empty<byte>();
            int required = state.RequiredCount;

            var valid = response?.Where(a => options.Contains((byte)a)).ToList() ?? new List<CardAttribute>();

            if (valid.Count != required)
            {
                BotLogger.Warn(botId, $"[AnnounceAttribute] Valid count={valid.Count} != RequiredCount={required}. Rebuilding from SelectableOptions.");
                valid = options.Take(required).Select(b => (CardAttribute)b).ToList();
            }

            return valid;
        }

        // ---- AnnounceRace -------------------------------------------------

        /// <summary>
        /// Validates an AnnounceRace response.
        /// Count must equal RequiredCount; each race must be in SelectableOptions.
        /// Fallback: first RequiredCount options cast to CardRace.
        /// </summary>
        public static IList<CardRace> ValidateAnnounceRace(IList<CardRace> response, AnnounceRaceData state, int botId)
        {
            var options = state.SelectableOptions ?? Array.Empty<int>();
            int required = state.RequiredCount;

            var valid = response?.Where(r => options.Contains((int)r)).ToList() ?? new List<CardRace>();

            if (valid.Count != required)
            {
                BotLogger.Warn(botId, $"[AnnounceRace] Valid count={valid.Count} != RequiredCount={required}. Rebuilding from SelectableOptions.");
                valid = options.Take(required).Select(v => (CardRace)v).ToList();
            }

            return valid;
        }

        // ---- AnnounceNumber -----------------------------------------------

        /// <summary>
        /// Validates an AnnounceNumber response (must be one of the selectable option values).
        /// Fallback: first option value.
        /// </summary>
        public static int ValidateAnnounceNumber(int response, AnnounceNumberData state, int botId)
        {
            var options = state.SelectableOptions;
            if (options == null || options.Length == 0)
            {
                BotLogger.Warn(botId, $"[AnnounceNumber] SelectableOptions is empty. Returning 0.");
                return 0;
            }
            if (!options.Contains(response))
            {
                BotLogger.Warn(botId, $"[AnnounceNumber] Value={response} not in SelectableOptions [{string.Join(",", options)}]. Falling back to first.");
                return options[0];
            }
            return response;
        }

        // ---- AnnounceCard / AnnounceCardFilter ----------------------------

        /// <summary>
        /// Validates an AnnounceCard response: card ID must be positive.
        /// Cannot validate against the full DB here; just ensures non-zero.
        /// Fallback: 0 (Omega will likely reject it, but avoids crashing the loop).
        /// </summary>
        public static int ValidateAnnounceCard(int response, string stateName, int botId)
        {
            if (response <= 0)
                BotLogger.Warn(botId, $"[{stateName}] Card ID={response} is not positive. Sending 0 (may be rejected by Omega).");
            return response;
        }
    }
}
