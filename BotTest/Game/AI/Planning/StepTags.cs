using BotTest.Game.AI.Opponent;

namespace BotTest.Game.AI.Planning
{
    /// <summary>What a planned step does, in deck-independent terms. Planners tag their steps with these.</summary>
    [Flags]
    public enum StepTags
    {
        None = 0,
        /// <summary>Adds a card from the Deck to the hand (directly or through the trigger it starts).</summary>
        DeckSearch = 1,
        /// <summary>Special Summons from the Deck.</summary>
        DeckSummon = 2,
        /// <summary>Sends a card from the Deck to the GY.</summary>
        DeckSend = 4,
        /// <summary>Summons from the Extra Deck.</summary>
        ExtraSummon = 8,
        /// <summary>Any Special Summon (Deck, hand, GY, Extra Deck).</summary>
        SpecialSummon = 16,
        /// <summary>Normal Summon.</summary>
        NormalSummon = 32,
        /// <summary>Activates the effect of a monster on the field.</summary>
        MonsterEffectOnField = 64,
        /// <summary>Activates an effect of a card already on the field (monster, field spell, continuous card).</summary>
        FieldEffect = 128,
        /// <summary>Activates a Spell/Trap card or its effect.</summary>
        SpellTrapActivation = 256,
        /// <summary>Activates an effect in the GY.</summary>
        GyEffect = 512,
        /// <summary>A step the line depends on (starter, main search, payoff). Opponents spend interruptions on these.</summary>
        Engine = 1024,
        /// <summary>Ash can stop a draw. Droll can lock later draws once this one resolves.</summary>
        Draw = 2048
    }

    public static class StepTagRules
    {
        private const StepTags AnySummon = StepTags.SpecialSummon | StepTags.ExtraSummon | StepTags.DeckSummon | StepTags.NormalSummon;

        /// <summary>Whether an interruption of this kind can stop a step with these tags.</summary>
        public static bool Hits(InterruptionKind kind, StepTags tags) => kind switch
        {
            InterruptionKind.DeckAccess => (tags & (StepTags.DeckSearch | StepTags.DeckSummon | StepTags.DeckSend | StepTags.Draw)) != 0,
            InterruptionKind.MonsterEffect => (tags & StepTags.MonsterEffectOnField) != 0,
            InterruptionKind.FieldActivation => (tags & (StepTags.FieldEffect | StepTags.MonsterEffectOnField)) != 0,
            InterruptionKind.GyEffect => (tags & StepTags.GyEffect) != 0,
            InterruptionKind.SpellTrapNegate => (tags & StepTags.SpellTrapActivation) != 0,
            InterruptionKind.SearchLock => (tags & StepTags.DeckSearch) != 0,
            InterruptionKind.SummonDraw or InterruptionKind.SummonCount => (tags & AnySummon) != 0,
            _ => false
        };

        public static bool IsSummon(StepTags tags) => (tags & AnySummon) != 0;
    }
}
