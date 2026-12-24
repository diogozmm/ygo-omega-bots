using static BotTest.Game.AI.Bots.MasterDuel.Angelechy.AngelechyCardId;

namespace BotTest.Game.AI.Bots.MasterDuel.Angelechy
{
    /// <summary>
    /// One Angelechy list. The planner, the chain logic and the selections are shared; a variant only says
    /// which cards exist (so searches, placements and Synchro targets are counted from the right list) and
    /// which matchup model it uses. Lines whose cards a list does not run simply never appear, because the
    /// planner reads every copy count from here.
    /// </summary>
    public sealed record AngelechyVariant
    {
        public string Name { get; private init; } = "";

        /// <summary>Banlist / room the list is built for (informative, logged at duel start).</summary>
        public string Format { get; private init; } = "";

        public IReadOnlyDictionary<int, int> MainDeck { get; internal init; } = new Dictionary<int, int>();
        public IReadOnlyDictionary<int, int> ExtraDeck { get; internal init; } = new Dictionary<int, int>();

        /// <summary>
        /// Exosister model. false = the Advanced rule (fixed penalty per card moved out of our GY, lowered when
        /// Endgame / Mourner / Hyperion can answer the Xyz). true = the planner transforms the face-up Exosister
        /// into an Xyz at the first GY move, so it can compare removing the Exosister first, provoking the Xyz and
        /// answering it, or not moving the card at all.
        /// </summary>
        public bool DynamicExosisterModel { get; private init; }

        /// <summary>
        /// Judge lines against the interruptions the opponent likely holds (shared OpponentModel + RobustLineSelector)
        /// instead of assuming nothing will be stopped.
        /// </summary>
        public bool RobustPlanning { get; private init; } = true;

        public int Copies(int id) => MainDeck.TryGetValue(id, out int copies) ? copies : 0;

        public static readonly AngelechyVariant Advanced = new()
        {
            Name = "Angelechy",
            Format = "TCG Advanced (banlist TCG 19.10.2026)",
            MainDeck = AngelechyCardId.MainDeck,
            ExtraDeck = AngelechyCardId.ExtraDeck,
            DynamicExosisterModel = false
        };

        /// <summary>
        /// Genesys list (banlist "Genesys", 100-point cap; 97 points with the Side Deck, 94 Main + Extra).
        /// Second engine: Checkker -> Planet Pathfinder -> Angelechy Problem (Normal Summon, needs an empty field)
        /// plus Traptantalizing Tune (Normal Trap discard -> draw 2). Interaction: Ghost Ogre, Skull Meister,
        /// PSY-Framegear Delta (needs an empty field on their turn), Dominus Purge, Typhoon.
        /// </summary>
        public static readonly AngelechyVariant Genesys = new()
        {
            Name = "Angelechy Genesys",
            Format = "Genesys (Omega banlist 'Genesys', 100 points)",
            MainDeck = new Dictionary<int, int>
            {
                [Checkker] = 3, [PlanetPathfinder] = 1, [PsyFrameDriver] = 1, [PsyFramegearDelta] = 3,
                [GhostOgre] = 3, [SkullMeister] = 3,
                [Problem] = 3, [StrategyScore] = 3, [Opposition] = 3, [BrilliantMove] = 1,
                [FoolishBurialGoods] = 2, [TraptantalizingTune] = 3,
                [DominusPurge] = 3, [Typhoon] = 3, [Disturbance] = 3, [Verdict] = 3
            },
            ExtraDeck = new Dictionary<int, int>
            {
                [Shatranga] = 2, [Enlisted] = 2, [Seneschal] = 1, [Bastion] = 2, [Destrier] = 2,
                [CrystronPhoenix] = 1, [DoomedDragon] = 1, [Legatia] = 1, [Hyperion] = 1, [Kusanagi] = 1, [BlackWingedAssaultDragon] = 1
            },
            DynamicExosisterModel = true
        };
    }
}
