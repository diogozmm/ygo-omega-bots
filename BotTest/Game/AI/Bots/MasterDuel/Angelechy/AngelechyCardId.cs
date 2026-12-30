namespace BotTest.Game.AI.Bots.MasterDuel.Angelechy
{
    /// <summary>
    /// Card IDs of the Angelechy list (TCG, banlist TCG 19.10.2026). Names, texts and effect indexes were
    /// checked against the Omega card database (texts + Lua scripts) on 2026-11-14.
    /// Effect descriptions in Omega are cardId * 16 + string index (aux.Stringid).
    /// </summary>
    public static class AngelechyCardId
    {
        // ---- Main Deck: Angelechy Spells ----
        public const int Problem = 17782288;          // Field. Ign (no desc): discard S/T -> SS Lv2 Angelechy from ED + place 1. 0: on destruction, return placed piece + SS. YesNo 2.
        public const int StrategyScore = 13068112;    // Normal. Act (no desc): search Angelechy S/T (lock: LIGHT/DARK Synchro). 1: GY (not the turn sent) return piece + SS. YesNo 2.
        public const int Opposition = 86457955;       // Normal. 0: 2 from ED, SS 1 to opponent's MMZ, place the other. 1: GY banish, shuffle up to 5.
        public const int BrilliantMove = 59062857;    // Normal. 0: return piece to ED, then SS it (YesNo 2). 1: GY banish + send Angelechy (hand/field) -> SS Angelechy from ED.
        public const int EndgameProblem = 12845564;   // Field. 1: draw at opp Standby (1+). 2+: we choose their summon zones. 3: trap in set turn. 4: banish their SS (4+). 5: SS from ED (5).

        // ---- Main Deck: Angelechy Traps ----
        public const int OpeningToE4 = 80565021;      // 0: place Field from hand/Deck/GY, SS Lv2/7 to EMZ, place 1. 1: hand activation (opp first turn, Standby).
        public const int Disturbance = 54171327;      // 0: give an Angelechy monster to the opponent, negate adjacent cards. 1: GY quick: search Angelechy S/T.
        public const int Verdict = 48340269;          // 0: 1-4 pieces negate 1 face-up / 5+ banish all opp cards. 1: GY quick: send Angelechy, place a piece (YesNo 2).

        // ---- Main Deck: generic ----
        public const int PotOfProsperity = 84211599;  // options 0 = banish 3, 1 = banish 6
        public const int FoolishBurialGoods = 35726888;
        public const int Terraforming = 73628505;
        public const int DominusPurge = 97045737;     // negate a search; from hand: no DARK/WATER/FIRE monster effects for the Duel
        public const int DominusImpulse = 40366667;   // negate a Special Summon effect; from hand: no LIGHT/EARTH/WIND monster effects for the Duel
        public const int Raigeki = 12580477;
        public const int SantaClaws = 46565218;
        public const int ForbiddenChalice = 25789292;
        public const int DominusSpark = 6325660;      // banish a monster; from hand: no EARTH/WATER/FIRE/WIND monster effects for the Duel
        public const int BookOfEclipse = 35480699;

        // ---- Main Deck: hand traps ----
        public const int AshBlossom = 14558127;       // FIRE
        public const int GhostMourner = 52038441;     // WIND
        public const int GhostOgre = 59438930;        // LIGHT
        public const int DrollAndLockBird = 94145021; // WIND
        public const int EffectVeiler = 97268402;     // LIGHT

        // ---- Genesys list only (checked against the Omega card database on 2026-11-14) ----
        public const int Checkker = 77435268;         // EARTH Machine Lv4 2000/0. NS only with no monster. 1: tribute -> SS Machine ATK=DEF from Deck (Pathfinder). 2: GY banish + discard 1 -> Iron Rubble Token.
        public const int PlanetPathfinder = 97526666; // EARTH Machine Lv4 1000/1000. 0: tribute -> add 1 Field Spell from Deck.
        public const int IronRubbleToken = 77435269;  // Lv1, cannot be Fusion/Synchro/Link material.
        public const int TraptantalizingTune = 48805472; // Normal Spell. 0: discard a Normal Trap, draw 2. 1: GY banish -> a banished Normal Trap to the bottom of the Deck.
        public const int Typhoon = 14883228;          // Normal Trap: destroy 1 face-up Spell/Trap (from hand if they control 2+ S/T and we control none).
        public const int SkullMeister = 67750322;     // DARK. Negate an effect activated in the opponent's GY.
        public const int PsyFramegearDelta = 74203495;// LIGHT. Opponent activates a Spell while we control no monsters: SS with Driver, negate + destroy.
        public const int PsyFrameDriver = 49036338;   // Normal monster, only summoned by Delta.
        public const int CrystronPhoenix = 2743001;   // WATER Synchro Lv9 (Tuner Synchro + non-Tuner Synchro). 0: on Synchro Summon banish their S/T on field and in GY. 1: destroyed -> revive.
        public const int DoomedDragon = 58071334;     // FIRE Fusion Lv8 3000. Contact: send 2 face-up Monster Cards from our S/T Zone. 0: on SS place 1 face-up monster in its owner's S/T Zone.

        // ---- Extra Deck: Angelechy Synchros (Fairy, LIGHT except Seneschal) ----
        public const int Shatranga = 42410161;        // Lv10 3000. 0: banish target opp monster. 1: placed -> add Angelechy Trap from Deck/GY. Placed: opp max 5 monster effects/turn.
        public const int Enlisted = 81797573;         // Lv2 Tuner 1500. 0: banish adjacent-column opp monster, move to their field. 1: control changed -> back to ED, owner SS an Angelechy.
        public const int Castellan = 50284408;        // Lv7 2000. 0: banish adjacent-column monster / S/T 2 columns away. 1: placed -> send Angelechy from Deck to GY. Placed: 1 card per chain.
        public const int Seneschal = 86673403;        // Lv10 DARK 3000. 0: on SS, each player may SS a negated Fairy Synchro (YesNo 3). 1: Angelechy attacks it -> negate, control swaps.
        public const int Bastion = 28904860;          // Lv8 3000. 0: banish another card in its column. 1: placed -> place Shatranga from ED. Placed: other Angelechy cards indestructible by opp effects.
        public const int Destrier = 55393975;         // Lv7 2500. 0: banish monster in another column. 1: placed -> add Angelechy Spell. Placed: 500 per opp activation.

        // ---- Extra Deck: generic Synchros ----
        public const int ChaosAngel = 22850702;       // Lv10. 2: on SS banish 1 card on the field.
        public const int Legatia = 15982593;          // Lv12. 0: on SS draw 1, then may destroy their highest ATK (YesNo 2).
        public const int Hyperion = 63101468;         // Lv10 (Fairy non-tuners). 1: quick on opp activation: banish a Fairy from hand/GY, banish 1 card.
        public const int Kusanagi = 31114334;         // Lv9. Gains materials' ATK, attacks all, piercing.
        public const int BlackWingedAssaultDragon = 73218989; // Lv10 (Tuner Synchro + non-tuner). 700 per opp monster effect; 1: tribute with 4 counters, destroy all.

        public static readonly int[] Pieces = { Shatranga, Enlisted, Castellan, Seneschal, Bastion, Destrier };
        public static readonly int[] FieldSpells = { Problem, EndgameProblem };
        public static readonly int[] AngelechySpells = { Problem, StrategyScore, Opposition, BrilliantMove, EndgameProblem };
        public static readonly int[] AngelechyTraps = { OpeningToE4, Disturbance, Verdict };
        public static readonly int[] HandTraps = { AshBlossom, GhostMourner, GhostOgre, DrollAndLockBird, EffectVeiler, SkullMeister, PsyFramegearDelta };

        /// <summary>Normal Traps (Traptantalizing Tune discard, Typhoon included).</summary>
        public static readonly int[] NormalTraps = { OpeningToE4, Disturbance, Verdict, DominusPurge, DominusImpulse, DominusSpark, Typhoon };

        /// <summary>Extra Deck monsters that are not LIGHT/DARK Synchros: blocked by Strategy Score / Opposition.</summary>
        public static bool IsNonLightDarkSynchro(int id) => id is CrystronPhoenix or DoomedDragon;

        /// <summary>Advanced (TCG) Main Deck copies (40). The brain reads the active list from <see cref="AngelechyVariant"/>.</summary>
        public static readonly Dictionary<int, int> MainDeck = new()
        {
            [AshBlossom] = 3, [GhostMourner] = 3, [GhostOgre] = 3, [DrollAndLockBird] = 1, [EffectVeiler] = 3,
            [Problem] = 3, [StrategyScore] = 3, [Opposition] = 3, [BrilliantMove] = 1, [EndgameProblem] = 1,
            [PotOfProsperity] = 1, [FoolishBurialGoods] = 3, [Terraforming] = 1, [DominusPurge] = 3, [DominusImpulse] = 3,
            [OpeningToE4] = 3, [Disturbance] = 1, [Verdict] = 1
        };

        /// <summary>Extra Deck (15).</summary>
        public static readonly Dictionary<int, int> ExtraDeck = new()
        {
            [Shatranga] = 2, [Enlisted] = 2, [Castellan] = 1, [Seneschal] = 1, [Bastion] = 2, [Destrier] = 2,
            [ChaosAngel] = 1, [Legatia] = 1, [Hyperion] = 1, [Kusanagi] = 1, [BlackWingedAssaultDragon] = 1
        };

        public static bool IsPiece(int id) => Array.IndexOf(Pieces, id) >= 0;
        public static bool IsAngelechySpellTrap(int id) => Array.IndexOf(AngelechySpells, id) >= 0 || Array.IndexOf(AngelechyTraps, id) >= 0;
        public static bool IsAngelechy(int id) => IsPiece(id) || IsAngelechySpellTrap(id);
        public static bool IsSpellTrap(int id) => IsTrap(id) || Array.IndexOf(AngelechySpells, id) >= 0 ||
            id is PotOfProsperity or FoolishBurialGoods or Terraforming or TraptantalizingTune or BookOfEclipse or Raigeki or ForbiddenChalice;
        public static bool IsTrap(int id) => IsNormalTrap(id);
        public static bool IsNormalTrap(int id) => Array.IndexOf(NormalTraps, id) >= 0;

        public static int Level(int id) => id switch
        {
            Enlisted => 2,
            Castellan or Destrier => 7,
            Bastion or DoomedDragon => 8,
            Kusanagi or CrystronPhoenix => 9,
            Shatranga or Seneschal or ChaosAngel or Hyperion or BlackWingedAssaultDragon => 10,
            Legatia => 12,
            _ => 0
        };

        public static int Attack(int id) => id switch
        {
            Enlisted => 1500,
            Castellan or Checkker => 2000,
            PlanetPathfinder => 1000,
            CrystronPhoenix => 2800,
            DoomedDragon => 3000,
            Destrier => 2500,
            Shatranga or Seneschal or Bastion or Kusanagi => 3000,
            Hyperion or BlackWingedAssaultDragon => 3200,
            ChaosAngel or Legatia => 3500,
            _ => 0
        };

        public static bool IsFairySynchro(int id) => IsPiece(id) || id == Hyperion;

        private static readonly Dictionary<int, string> Names = new()
        {
            [Problem] = "Angelechy Problem", [StrategyScore] = "Angelechy Strategy Score", [Opposition] = "Angelechy Opposition",
            [BrilliantMove] = "Angelechy Brilliant Move", [EndgameProblem] = "Angelechy Endgame Problem", [OpeningToE4] = "Angelechy Opening to e4",
            [Disturbance] = "Angelechy Disturbance", [Verdict] = "Angelechy Verdict", [PotOfProsperity] = "Pot of Prosperity",
            [FoolishBurialGoods] = "Foolish Burial Goods", [Terraforming] = "Terraforming", [DominusPurge] = "Dominus Purge",
            [DominusImpulse] = "Dominus Impulse", [AshBlossom] = "Ash Blossom & Joyous Spring", [GhostMourner] = "Ghost Mourner & Moonlit Chill",
            [Raigeki] = "Raigeki", [SantaClaws] = "Santa Claws", [ForbiddenChalice] = "Forbidden Chalice",
            [DominusSpark] = "Dominus Spark", [BookOfEclipse] = "Book of Eclipse",
            [GhostOgre] = "Ghost Ogre & Snow Rabbit", [DrollAndLockBird] = "Droll & Lock Bird", [EffectVeiler] = "Effect Veiler",
            [Shatranga] = "Angelechy Shatranga", [Enlisted] = "Angelechy Enlisted", [Castellan] = "Angelechy Castellan",
            [Seneschal] = "Angelechy Seneschal", [Bastion] = "Angelechy Bastion", [Destrier] = "Angelechy Destrier",
            [ChaosAngel] = "Chaos Angel", [Legatia] = "Centur-Ion Legatia", [Hyperion] = "Masterflare Hyperion",
            [Kusanagi] = "Assault Blackwing - Kusanagi the Gathering Storm", [BlackWingedAssaultDragon] = "Black-Winged Assault Dragon",
            [Checkker] = "Checkker", [PlanetPathfinder] = "Planet Pathfinder", [IronRubbleToken] = "Iron Rubble Token",
            [TraptantalizingTune] = "Traptantalizing Tune", [Typhoon] = "Typhoon", [SkullMeister] = "Skull Meister",
            [PsyFramegearDelta] = "PSY-Framegear Delta", [PsyFrameDriver] = "PSY-Frame Driver", [CrystronPhoenix] = "Crystron Phoenix",
            [DoomedDragon] = "Snake-Eyes Doomed Dragon"
        };

        public static bool TryGetName(int id, out string name) => Names.TryGetValue(id, out name!);
    }
}
