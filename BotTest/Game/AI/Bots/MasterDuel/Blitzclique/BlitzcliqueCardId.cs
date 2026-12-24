namespace BotTest.Game.AI.Bots.MasterDuel.Blitzclique
{
    /// <summary>
    /// Card IDs of the Blitzclique list (TCG). Names and effect indexes were checked against the
    /// Omega card database (texts + Lua scripts) on 2026-11-13.
    /// </summary>
    public static class BlitzcliqueCardId
    {
        /// <summary>Names of the cards the shared opponent table does not hold (registered for the log).</summary>
        public const int Kamra = 68625623;
        public const int Prison = 27412542;
        public const int Escape = 53417695;
        public const int ThunderKing = 48770333;
        public const int PairBear = 21501961;
        public const int Shatranga = 42410161;
        public const int Packbit = 72444406;
        public const int Gymir = 86682165;
        public const int PrimaDonna = 50793215;
        public const int Archethys = 87188910;
        public const int CoralDragon = 42566602;
        public const int Brionac = 50321796;
        public const int Dingirsu = 93854893;
        public const int Drastrius = 95626382;
        public const int SilentArk = 48739166;
        public static readonly Dictionary<int, string> Names = new()
        {
            [Kamra] = "Unchained Zealot - Kamra",
            [Prison] = "Abomination's Prison",
            [Escape] = "Escape of the Unchained",
            [ThunderKing] = "Thunder King, the Lightningstrike Kaiju",
            [PairBear] = "Pair Bear Scare!!",
            [Shatranga] = "Angelechy Shatranga",
            [Packbit] = "Enigmaster Packbit",
            [Gymir] = "Icejade Gymir Aegirine",
            [PrimaDonna] = "Deep Sea Prima Donna",
            [Archethys] = "Ravenous Crocodragon Archethys",
            [CoralDragon] = "Coral Dragon",
            [Brionac] = "Brionac, Dragon of the Ice Barrier",
            [Dingirsu] = "Dingirsu, the Orcust of the Evening Star",
            [Drastrius] = "DoomZ XII End - Drastrius",
            [SilentArk] = "Number 101: Silent Honor ARK",
            [AngelechyEnlisted] = "Angelechy Enlisted",
            [AlbaLenatus] = "Alba-Lenatus the Abyss Dragon",
            [SurgeBlitzclique] = "Surge Blitzclique",
            [CrackleBlitzclique] = "Crackle Blitzclique",
            [WhiskerBlitzclique] = "Whisker Blitzclique",
            [EmiBlitzclique] = "Emi Blitzclique",
            [GrainBlitzclique] = "Grain Blitzclique",
            [HideoutCoulomb] = "Hideout in the Sky, Coulomb",
            [Breakaway] = "Blitzclique - Breakaway",
            [Steppleader] = "Blitzclique - Steppleader",
            [PotOfExtravagance] = "Pot of Extravagance",
            [FoolishBurial] = "Foolish Burial",
            [DominusPurge] = "Dominus Purge",
            [Alternator] = "Blitzclique Alternator",
            [ReturnStroke] = "Blitzclique Return Stroke",
            [MechbeastToken] = "Mech Beast Token",
            [LinkApple] = "Link Apple",
            [VortexTrooper] = "Vortex Trooper",
            [SkullMeister] = "Skull Meister",
            [LavaGolem] = "Lava Golem",
            [Overvolt] = "Blitzclique Overvolt",
            [PerformapalPopperup] = "Performapal Popperup",
            [MysticalSpaceTyphoon] = "Mystical Space Typhoon",
            [ForbiddenChalice] = "Forbidden Chalice",
            [Typhoon] = "Typhoon",
            [ToxicBoxfish] = "Toxic Boxfish",
            [ThunderDragonColossus] = "Thunder Dragon Colossus",
            [SpLittleKnight] = "S:P Little Knight",
            [UnderworldGoddess] = "Underworld Goddess of the Closed World",
        };

        // Main Deck - Blitzclique monsters (all LIGHT Thunder)
        public const int SurgeBlitzclique = 22912101;   // Lv4. 0: hand reveal, destroy 1 monster, SS Thunder. 1: on destroy, search Blitzclique monster.
        public const int CrackleBlitzclique = 58916810; // Lv3. (no desc): opp turn, opp field monster effect -> destroy it, SS Thunder. 1: on destroy, send Blitzclique S/T to GY.
        public const int WhiskerBlitzclique = 85523502; // Lv8. 0: quick from hand after a Blitzclique destruction, SS up to 3 Thunder. 1: field negate (bounce Thunder). 2: destroy yes/no.
        public const int EmiBlitzclique = 11895663;     // Lv1. 0: added to hand (not draw) -> destroy 1 card, SS Thunder. 1: on destroy, search Blitzclique Trap.
        public const int GrainBlitzclique = 84401954;   // Lv2. 0: hand reveal, destroy 1 S/T, SS Thunder. 1: on destroy, search Blitzclique Spell or Coulomb.

        // Main Deck - hand traps
        public const int AshBlossom = 14558127;
        public const int GhostOgre = 59438930;
        public const int DrollAndLockBird = 94145021;

        // Main Deck - Spells
        public const int HideoutCoulomb = 37654623;      // Field. 1: token to opp field + search Blitzclique monster. 2: GY return.
        public const int Breakaway = 64049762;           // Quick-Play. 0: activate, 2: place Continuous Trap, 3: bounce Thunder + destroy. 1: GY return.
        public const int Steppleader = 433377;           // Continuous. 0: on destroy, Thunder GY -> hand. 1: SS Thunder from hand then destroy itself. 2: GY return.
        public const int PotOfExtravagance = 49238328;   // 0: banish 3, 1: banish 6.
        public const int FoolishBurial = 81439173;

        // Main Deck - Traps
        public const int InfiniteImpermanence = 10045474;
        public const int DominusPurge = 97045737;
        public const int Alternator = 59921227;          // Continuous. 1: shuffle Blitzclique card -> search Thunder. 2: banish from GY -> Blitzclique Spell / Coulomb.
        public const int ReturnStroke = 23526128;        // Continuous. 1: negate opp Spell (bounce Blitzclique monster). 2: banish from GY -> Blitzclique monster to hand.

        // Extra Deck (mostly Pot of Extravagance fodder: every Blitzclique hand effect locks Extra Deck Effect Monsters)
        public const int ThunderDragonColossus = 15291624;
        public const int AlbaLenatus = 3410461;
        public const int Garura = 11765832;
        public const int Mudragon = 54757758;
        public const int SnakeEyesVengeanceDragon = 79415624;
        public const int Odin = 93483212;
        public const int AngelechyEnlisted = 81797573;
        public const int AaZeus = 90448279;
        public const int TyPhon = 93039339;
        public const int RelinquishedAnima = 94259633;
        public const int UnderworldGoddess = 98127546;
        public const int AussaImmovable = 97661969;
        public const int IpMasquerena = 65741786;
        public const int SpLittleKnight = 29301450;
        public const int HaggardLizardose = 9763474;

        // ---- Genesys list only (checked against the Omega DB texts + Lua scripts on 2026-11-14) ----
        public const int LinkApple = 7925734;            // Lv1 Cyberse. 0: reveal, banish 1 random face-down Extra Deck card; not a Link -> discard itself, draw 1.
        public const int VortexTrooper = 7736719;        // Lv3. 0: Normal Summoned -> shuffle 2 from hand, draw 2 (optional). 1: destroyed -> draw 1 (forced).
        public const int SkullMeister = 67750322;        // Hand trap: negate an effect activated in the opponent's GY.
        public const int LavaGolem = 102380;             // SS proc to the opponent's field by Tributing 2 of their monsters (no Normal Summon that turn).
        public const int Overvolt = 30945251;            // Normal Spell. 0: destroy 1 face-up card (only hand SS of Effect Monsters this turn). 1: GY -> hand after a Blitzclique destruction.
        public const int PerformapalPopperup = 11481610; // Send 1-3 from hand to GY, draw that many, then lose 1000 LP per card in hand (no Pendulum Zones).
        public const int MysticalSpaceTyphoon = 5318639;
        public const int ForbiddenChalice = 25789292;
        public const int Typhoon = 14883228;             // Normal Trap: destroy 1 face-up S/T (from hand if they have 2+ S/T and we have none).
        public const int ToxicBoxfish = 48882106;        // Extra Deck (3x). Never summoned: Link Apple banishes it -> 1: target 1 face-up opponent card, negate it until End Phase.

        // Token created by Coulomb on the opponent's field (Coulomb id + 1, see c37654623.lua).
        public const int MechbeastToken = 37654624;
    }
}
