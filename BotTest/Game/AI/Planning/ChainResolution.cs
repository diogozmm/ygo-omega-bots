using OmegaBotWrapper;
using OmegaBotWrapper.Enum;
using OmegaBotWrapper.Struct;

namespace BotTest.Game.AI.Planning;

// Forecast the public portion of the chain. A possible reply is a separate branch,
// never evidence that the opponent has activated it.
internal static class ChainResolution
{
    internal const int TwinTwisters = 43898403;

    internal static double TwisterThreat(DynamicCard source, IEnumerable<DynamicCard> spells,
        bool banishing, out string why)
    {
        var declared = (source.ChainOnlyOwnTargets is { Length: > 0 } outgoing ? outgoing :
            source.CurrentChainTargets ?? Array.Empty<CardCoordinate>()).ToHashSet();
        var ours = spells.Where(c => declared.Contains(c.CurrentCoordinates) ||
            (c.CurrentChainTargets?.Contains(source.CurrentCoordinates) ?? false))
            .DistinctBy(c => c.CurrentCoordinates).ToArray();
        if (ours.Length > 2 || declared.Count > 2 || ours.Length == 0 && declared.Count == 0)
        {
            why = "Twin Twisters: targets unconfirmed";
            return 5;
        }
        double loss = 0;
        var details = new List<string>();
        foreach (var c in ours)
        {
            // A resolving one-shot spell normally leaves anyway. Continuous cards must survive.
            bool disposable = c.HasStatus(Status.Chaining) && !Persistent(c);
            bool recoverable = !banishing && c.ID is 59921227 or 23526128 or 64049762 or 37654623 or 27412542 or 53417695
                or 13068112 or 54171327 or 48340269 or 59062857 or 7922915 or 36709484;
            double cost = disposable || c.HasStatus(Status.DestroyConfirmed | Status.LeaveConfirmed) ? 0 :
                c.IsDisabled() ? 1 : recoverable ? 2 : Persistent(c) ? 5 : 4;
            loss += cost;
            details.Add($"{c.ID} zone {c.CurrentCoordinates.Sequence}: {cost:0}" + (recoverable ? " (GY potential)" : ""));
        }
        why = $"Twin Twisters: {ours.Length} own target(s) " + string.Join(", ", details);
        return loss == 0 ? 0 : Math.Min(10, loss + 1);
    }

    internal const int Karmael = 77675029, Magnifica = 59242457;
    internal enum Effect { Resolve, Negate, Remove, Replace, Swap, Support }
    internal readonly record struct Link(Effect Effect, int Target = -1, bool NeedsField = false);
    internal readonly record struct Result(bool Stopped, bool Removed, bool Replaced, bool Escaped);
    internal readonly record struct Forecast(bool Useful, double Adjustment, string Reason, bool StopsEffect = false, bool RemovesBody = false);

    internal static bool Threatened(DynamicCard source, DynamicCard answer)
    {
        var slot = answer.CurrentCoordinates;
        if (source.ID <= 0 || source.Negator.Location != 0 || answer.ID <= 0 || source.CurrentCoordinates.Controller == slot.Controller ||
            (slot.Location & (int)(CardLocation.MonsterZone | CardLocation.SpellZone)) == 0 ||
            answer.HasStatus(Status.Chaining | Status.LeaveConfirmed | Status.DestroyConfirmed) || answer.IsDisabled())
            return false;
        if (source.ChainOnlyOwnTargets is { Length: > 0 } targets) return targets.Contains(slot);
        return source.CurrentChainTargets?.Contains(slot) == true ||
            answer.CurrentChainTargets?.Contains(source.CurrentCoordinates) == true;
    }

    // Only adjust a required payment, never turn an optional sacrifice into a mandatory one.
    internal static double CostRelief(DynamicCard source, DynamicCard card, DHint hint, int minimum)
    {
        if (minimum <= 0 || hint is not (DHint.RTOHAND or DHint.RELEASE or DHint.TRIBUTE or DHint.TODECK or DHint.TOGRAVE)
            || !Threatened(source, card)) return 0;
        return hint == DHint.RTOHAND ? 8 : 4;
    }

    internal static double ResponsePriority(Forecast line, DynamicCard source, DynamicCard answer) =>
        line.Adjustment + (line.Useful && Threatened(source, answer) ? 2 : 0);

    internal static string Declined(DynamicCard card, int description, int index, int chosen, DynamicCard source) =>
        $"option={index} card={card.ID} location={card.CurrentCoordinates.Location} zone={card.CurrentCoordinates.Sequence} desc={description} chosen={chosen} source={source.ID}";

    internal static Result Resolve(params Link[] chain)
    {
        if (chain.Length < 2) throw new ArgumentException("Expected an activation and a response.", nameof(chain));
        var negated = new bool[chain.Length];
        var gone = new bool[chain.Length];
        var replaced = new bool[chain.Length];
        var escaped = new bool[chain.Length];
        for (int i = chain.Length - 1; i >= 0; i--)
        {
            var link = chain[i];
            int t = link.Target;
            if (negated[i] || replaced[i] || gone[i] && link.NeedsField || t < 0 || t >= i) continue;
            switch (link.Effect)
            {
                case Effect.Negate: negated[t] = true; break;
                case Effect.Remove: if (!escaped[t]) gone[t] = true; break;
                case Effect.Replace: replaced[t] = true; break;
                case Effect.Swap: escaped[t] = true; break;
            }
        }
        return new(negated[0] || gone[0] && chain[0].NeedsField, gone[0], replaced[1], escaped[0]);
    }

    internal static bool CanSwap(DynamicCard c) => SwapTarget(c) != 0;
    internal static int SwapTarget(DynamicCard c) => c.IsCode(Magnifica) && c.IsFaceup() && !c.IsDisabled()
        ? c.Overlays?.FirstOrDefault(id => id is 42741437 or 77675029 or 78135091 or 78135071 or 5530780 or 41524885 or 41524905) ?? 0 : 0;

    internal static bool Persistent(DynamicCard c) =>
        c.HasType(CardType.Continuous | CardType.Field | CardType.Equip | CardType.Pendulum | CardType.TrapMonster);

    // The legal response constrains the source, but cannot distinguish two eligible monsters.
    internal static DynamicCard Identify(DynamicCard source, IEnumerable<DynamicCard> responses,
        IEnumerable<DynamicCard> monsters, IEnumerable<DynamicCard> spells)
    {
        bool crackle = responses.Any(c => c.IsCode(58916810));
        bool ogre = responses.Any(c => c.IsCode(59438930));
        if (!crackle && !ogre) return source;
        var candidates = monsters.Concat(spells.Where(c => !crackle && Persistent(c)))
            .Where(c => c.ID > 0 && c.IsFaceup()).ToList();
        bool matches = candidates.Any(c => c.ID == source.ID && c.CurrentCoordinates.Equals(source.CurrentCoordinates));
        if (candidates.Count == 1) return candidates[0];
        // A face-up, disabled monster can still activate and pay costs. Prefer explicit
        // flags or outgoing targets; exclude cards already confirmed to leave only as a last resort.
        // A Quick Effect that paid its last material remains eligible. Do not
        // invent an activator when several public cards can explain the prompt.
        var marked = candidates.Where(c => c.HasStatus(Status.Chaining)).ToList();
        if (marked.Count == 1) return marked[0];
        if (matches && (marked.Count > 0 || !Persistent(source) || source.ChainOnlyOwnTargets?.Length > 0 ||
            source.CurrentChainTargets?.Length > 0 || !ogre)) return source;
        var targeting = candidates.Where(c => c.ChainOnlyOwnTargets?.Length > 0).ToList();
        if (marked.Count > 0) return default;
        if (targeting.Count == 1) return targeting[0];
        if (targeting.Count > 1) return default;
        var effects = candidates.Where(c => !c.HasStatus(Status.LeaveConfirmed | Status.DestroyConfirmed) &&
            (!c.HasType(CardType.Monster) || c.HasType(CardType.Effect))).ToList();
        return effects.Count == 1 ? effects[0] : default;
    }

    internal static Forecast Evaluate(DynamicCard source, DynamicCard answer, IEnumerable<DynamicCard> enemies,
        int graveCount, bool spent = false, Effect? mode = null)
    {
        int id = answer.ID;
        var effect = mode ?? id switch
        {
            64049762 or 5318639 or 14883228 or 59438930 or 58916810 or 85976588 or 13597785 or 29301450 => Effect.Remove,
            85523502 when (answer.CurrentCoordinates.Location & (int)CardLocation.MonsterZone) != 0 => Effect.Negate,
            74203495 or 40366667 or 52038441 or 67750322 or 97268402 or 23526128 or 14558127 or 14558128 or 10045474 or 25789292 or 97045737 or 71440209 or
            35103106 or 8165596 or 44654994 or 92359409 or 63767246 or 69946549 or 27184601 => Effect.Negate,
            _ => Effect.Support
        };
        bool monster = answer.HasType(CardType.Monster) || id is 59438930 or 58916810 or 14558127 or 14558128;
        bool normal = answer.HasType(CardType.Spell | CardType.Trap) &&
            !answer.HasType(CardType.Continuous | CardType.QuickPlay | CardType.Counter | CardType.Field | CardType.Equip | CardType.Ritual);
        // Karmael cannot respond to a counter trap or to its own spent replacement.
        bool replace = !answer.HasType(CardType.Counter) && !spent && graveCount > 0 && (monster || normal || id is 10045474 or 97045737 or 14883228 or 71440209) &&
            enemies.Any(c => c.IsCode(Karmael) && c.IsFaceup() && !c.IsDisabled() && c.Overlays?.Length > 0);
        bool swap = effect == Effect.Remove && CanSwap(source);
        bool spell = (source.CurrentCoordinates.Location & (int)CardLocation.SpellZone) != 0;
        var first = new Link(Effect.Resolve, NeedsField: spell && Persistent(source));
        var reply = new Link(effect, 0);
        var baseline = Resolve(first, reply);
        var risk = Resolve(first, reply, replace ? new(Effect.Replace, 1) : swap ? new(Effect.Swap, 0) : new(Effect.Support));
        if (risk.Replaced) return new(false, -10, "Karmael can replace the response");
        if (risk.Escaped) return new(false, -8, "Magnifica can change form before removal");
        if (effect == Effect.Remove && source.ID > 0 && !spell &&
            (source.CurrentCoordinates.Location & (int)CardLocation.MonsterZone) == 0 &&
            id is 64049762 or 5318639 or 14883228)
            return new(false, -8, "source is no longer on the field");
        if (baseline.Stopped) return new(true, 1, baseline.Removed ?
            "removes persistent source, stops the current effect" : "negates the current effect", true, baseline.Removed);
        if (baseline.Removed && spell && (source.HasType(CardType.Spell | CardType.Trap) || source.IsCode(77913594, 77891946)))
            return new(false, -8, "one-shot effect resolves after removal");
        if (baseline.Removed && source.ID == 0 && id is 64049762 or 5318639 or 14883228)
            return new(false, -8, "no confirmed target for targeted removal");
        if (baseline.Removed && source.ID == 0) return new(true, 0, "removal only, unknown source");
        return baseline.Removed ? new(true, -0.5, "removes a body, effect still resolves", false, true) : new(true, 0, "follow-up");
    }
}
