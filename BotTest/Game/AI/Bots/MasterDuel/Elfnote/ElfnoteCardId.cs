namespace BotTest.Game.AI.Bots.MasterDuel.Elfnote
{
    /// <summary>
    /// Card IDs of the user's Ars Magna Elfnote list (ydke export, 41 Main / 15 Extra / 15 Side). Names, texts and
    /// effect indexes were checked against the Omega card database (texts + Lua scripts) on 2026-11-15. Effect
    /// descriptions in Omega are cardId * 16 + string index (aux.Stringid). Attributes / Types are the original ones
    /// (Rhapsodia compares original Attributes).
    /// Set codes: Elfnote 0x1d8, Power Patron 0x1ce, Ars Magna 0x1e6, Medius 0x1e8, Theorealize 0x1e0, Artmage 0x1cd.
    /// </summary>
    public static class ElfnoteCardId
    {
        // ---- Elfnote monsters (Level 6 Spellcasters unless noted) ----
        public const int Lucina = 13597785;            // FIRE 2500. Proc: SS from hand to the center zone (OPT). 0: Main Phase ign: search an Elfnote monster (not Lucina). 1: opp turn quick: swap with the center, then may bounce a Lv6- opp monster (YesNo 2).
        public const int Regina = 56651978;            // WIND 2000. 0: hand quick: send another Elfnote card from hand / face-up field, SS itself. 1: NS/SS to the center: SS an Elfnote monster from the Deck (not Regina). 2: sent as Synchro Material: add itself.
        public const int Fortuna = 85976588;           // LIGHT 2200. Proc: SS from hand to the center (OPT). 0: Main Phase ign: place an Elfnote Continuous Trap from hand/Deck face-up. 1: opp turn quick: swap with the center, then may bounce a face-up S/T (YesNo 2).
        public const int ElfnotePatron = 12375297;     // FIRE Fiend Lv1 Tuner, also "Power Patron". Lock while face-up: no SS from the Extra Deck except Synchro. 0: Main Phase quick: target the center monster, +3 Levels, then may Synchro Summon an Elfnote Synchro (YesNo 2). 1: sent as Synchro Material: search an Elfnote card.
        public const int Rhapsodia = 24092792;         // Continuous Trap (Elfnote). 0: quick: send 1 monster from hand/field, target an Elfnote in the GY with another original Attribute, SS it; with a Synchro: may negate 1 opp face-up card (YesNo 1).

        // ---- Power Patron / Medius ----
        public const int Vidolium = 70488851;          // DARK Fairy Pendulum (brick in this list; Terminus can send it). ED face-up 3: search a Power Patron card.
        public const int Junoldo = 10266279;           // DARK Fiend Pendulum Lv10, also Elfnote. P 0: a PP / Elfnote monster is SS'd: destroy itself, draw 2 discard 1. ED face-up 2: add a PP / Elfnote card from the face-up ED / GY.
        public const int MediusThePure = 97556336;     // DARK Fairy Lv4 1800. 0: NS/SS: add or SS a Power Patron monster from the Deck. 1: GY ign: shuffle a monster from hand / face-up field into the Deck, SS itself (banished when it leaves).
        public const int TheorealizedMedius = 90875418;// DARK Fairy Lv4 1800, also Power Patron + Theorealize. 0: hand ign (a PP card on the field): SS itself, then may add a Theorealize S/T (YesNo 2). 1: field trigger, a monster banished face-up: option 3 add an Ars Magna card / option 4 banish itself, SS a "Diactorus".

        // ---- Ars Magna (Level 8, 1000 ATK) ----
        public const int ArsFinite = 36270527;         // EARTH Warrior. 0: banish from hand: add a non-Warrior Ars Magna monster. Returns on a Fusion/Link SS while banished. With a PP Link: banish 1 monster on the field.
        public const int ArsDivision = 99753860;       // FIRE Spellcaster. 0: banish from hand: SS a non-Spellcaster Ars Magna from GY / banishment. 1: returns on a Synchro/Link SS. 2: with a PP Link: banish an Ars Magna from the GY, draw 1.
        public const int ArsCorruption = 62368221;     // WIND Dragon. 0: banish from hand: add an Ars Magna S/T. Returns on an Xyz/Link SS. With a PP Link: banish S/Ts up to the number of PP Links.

        // ---- Spells / Traps ----
        public const int Acropolis = 74733322;         // Field Spell (Artmage card): extra Normal Summon of Medius the Pure.
        public const int PastLull = 36709484;          // Normal Spell. 0: control an Artmage / DoomZ / Elfnote card: SS Medius the Pure from hand/Deck (no response). 1: GY banish: revive a F/S/X to a Link-pointed zone. 1 effect per turn.
        public const int Citrinitas = 37279096;        // Continuous Spell, also Artmage / DoomZ / Elfnote. Ars Magna monsters' effects are quick with a PP Link. 1: once while face-up: add a Medius or Ars Magna monster.
        public const int Terminus = 25661743;          // Normal Spell. 0: send a PP monster from Deck/ED to the GY, then may add a DARK Fairy (YesNo 2); only PP monsters attack.
        public const int InfiniteImpermanence = 10045474;
        public const int Typhoon = 14883228;

        // ---- Hand traps ----
        public const int MulcharmyFuwalos = 42141493;
        public const int Nibiru = 27204311;
        public const int AshBlossom = 14558127;        // the list runs the alternate-art id 14558128 (alias 14558127)
        public const int AshBlossomAlt = 14558128;
        public const int GhostOgre = 59438930;
        public const int DrollAndLockBird = 94145021;

        // ---- Extra Deck ----
        public const int JunePride = 5559570;          // Synchro Lv10 LIGHT Spellcaster (1 Tuner + 1 non-Tuner Spellcaster). 0: Main Phase quick in the center: return to the ED, SS up to 1 Elfnote each from hand, Deck and GY.
        public const int Strelitzia = 42302563;        // Synchro Lv7 FIRE Plant. 0: Main Phase quick: SS a Lv6- Elfnote from hand/GY, then may lower Lv4+ by 3 (YesNo 1); lock: only Synchro from the ED this turn.
        public const int PsychicEndPunisher = 60465049;// Synchro Lv11. Pay 1000: banish 1 of our monsters + 1 opp card.
        public const int Archethys = 87188910;         // Synchro Lv9. 0: Synchro Summoned: draw per non-Tuner material. 1: quick: discard 2, destroy 1 card.
        public const int Pluto = 37706769;             // Synchro Lv5 DARK Fairy Tuner. 0: banish a monster from our GY, target an Effect Monster: face-down Defense.
        public const int Diabell = 14307929;           // Synchro Lv8. 1: opp activation: send a S/T, SS a Lv7- Tuner Synchro from ED/GY/banishment.
        public const int Arcanite = 31924889;          // Synchro Lv7 (non-Tuner Spellcaster). Remove a counter: destroy 1 opp card (2 counters).
        public const int KewlTuneRs = 15665977;        // Synchro Lv5, needs "Kewl Tune Reco": never summonable here.
        public const int EvolzarLars = 35103106;       // Xyz R6 (2 Lv6). Opp activation: detach 2, negate a face-up opp card.
        public const int Number90 = 8165596;           // Xyz R8 (2 Lv8). Opp monster effect: detach 1, negate it.
        public const int ArtmageDiactorus = 27184601;  // Fusion Lv8 Fairy (via Theorealized Medius). 1: opp field activation with 3+ Types: negate + destroy.
        public const int PurificationPowerPatron = 31822037; // Link-2 DARK Fairy (2 non-Link). 0: Link Summoned + PP monster in GY: search a Theorealize card. 1: Main Phase quick with another DARK Fairy: Link Summon using it.
        public const int Mediclius = 4063756;          // Link-3 (2+ incl F/S/X/L). 0: negate opp face-up monsters. 1: 3 pointed, opp turn quick: banish itself + all opp cards.
        public const int DharcGloomy = 8264361;        // Link-2 (2 incl a DARK). Revive a DARK from the opp GY.
        public const int SpLittleKnight = 29301450;    // Link-2 (2 Effect). 0: Link Summoned with a F/S/X/L: banish 1 card on the field / in a GY. 1: opp activation: banish 2 face-up monsters until EP.

        public static readonly IReadOnlyDictionary<int, int> MainDeck = new Dictionary<int, int>
        {
            [Lucina] = 3, [Regina] = 3, [Fortuna] = 1, [ElfnotePatron] = 3, [MediusThePure] = 2, [TheorealizedMedius] = 1,
            [ArsFinite] = 2, [ArsDivision] = 1, [ArsCorruption] = 1, [Vidolium] = 1, [Junoldo] = 1,
            [MulcharmyFuwalos] = 3, [Nibiru] = 2, [AshBlossom] = 3, [GhostOgre] = 3, [DrollAndLockBird] = 1,
            [Acropolis] = 1, [PastLull] = 1, [Citrinitas] = 2, [Terminus] = 1, [InfiniteImpermanence] = 2, [Typhoon] = 2, [Rhapsodia] = 1
        };

        public static readonly IReadOnlyDictionary<int, int> ExtraDeck = new Dictionary<int, int>
        {
            [JunePride] = 1, [Strelitzia] = 1, [PsychicEndPunisher] = 1, [Archethys] = 1, [Pluto] = 1, [Diabell] = 1, [Arcanite] = 1,
            [KewlTuneRs] = 1, [EvolzarLars] = 1, [Number90] = 1, [ArtmageDiactorus] = 1, [PurificationPowerPatron] = 1, [Mediclius] = 1,
            [DharcGloomy] = 1, [SpLittleKnight] = 1
        };

        public static readonly HashSet<int> AllOwnCards = new(MainDeck.Keys.Concat(ExtraDeck.Keys).Append(AshBlossomAlt));

        private static readonly Dictionary<int, string> Names = new()
        {
            [Lucina] = "Elfnote Lucina", [Regina] = "Elfnote Regina", [Fortuna] = "Elfnote Fortuna", [ElfnotePatron] = "Elfnote Power Patron",
            [Rhapsodia] = "Elfnotes: Rhapsodia of Madness", [Vidolium] = "Vidolium", [Junoldo] = "Junoldo", [MediusThePure] = "Medius the Pure",
            [TheorealizedMedius] = "Theorealized Medius", [ArsFinite] = "Ars Magna Finite", [ArsDivision] = "Ars Magna Division",
            [ArsCorruption] = "Ars Magna Corruption", [Acropolis] = "Artmage Acropolis", [PastLull] = "Theorealize Past Lull",
            [Citrinitas] = "Ars Magna Citrinitas", [Terminus] = "Terminus", [InfiniteImpermanence] = "Infinite Impermanence", [Typhoon] = "Typhoon",
            [MulcharmyFuwalos] = "Mulcharmy Fuwalos", [Nibiru] = "Nibiru", [AshBlossom] = "Ash Blossom", [AshBlossomAlt] = "Ash Blossom",
            [GhostOgre] = "Ghost Ogre", [DrollAndLockBird] = "Droll & Lock Bird", [JunePride] = "Elfnote June Pride", [Strelitzia] = "Elfnote Seraphim Strelitzia",
            [PsychicEndPunisher] = "Psychic End Punisher", [Archethys] = "Ravenous Crocodragon Archethys", [Pluto] = "Pluto", [Diabell] = "Diabell",
            [Arcanite] = "Arcanite Magician", [KewlTuneRs] = "Kewl Tune RS", [EvolzarLars] = "Evolzar Lars", [Number90] = "Number 90",
            [ArtmageDiactorus] = "Artmage Diactorus", [PurificationPowerPatron] = "Purification Power Patron", [Mediclius] = "Mediclius",
            [DharcGloomy] = "Dharc the Dark Charmer, Gloomy", [SpLittleKnight] = "S:P Little Knight"
        };

        public static bool TryGetName(int id, out string name) => Names.TryGetValue(id, out name!);

        public static string NameOf(int id) => Names.TryGetValue(id, out var name) ? name : BotTest.Game.AI.Opponent.OpponentKnowledge.NameOf(id);

        // ---- Card facts the planner needs ----
        public const int Earth = 1, Water = 2, Fire = 4, Wind = 8, Light = 16, Dark = 32;

        public static int Level(int id) => id switch
        {
            Lucina or Regina or Fortuna => 6,
            ElfnotePatron => 1,
            MediusThePure or TheorealizedMedius => 4,
            ArsFinite or ArsDivision or ArsCorruption => 8,
            Junoldo => 10,
            JunePride => 10, Strelitzia => 7, PsychicEndPunisher => 11, Archethys => 9, Pluto => 5, Diabell => 8, Arcanite => 7,
            ArtmageDiactorus => 8,
            _ => 0
        };

        public static int Attribute(int id) => id switch
        {
            Lucina or ElfnotePatron or ArsDivision or Strelitzia => Fire,
            Regina or ArsCorruption => Wind,
            Fortuna or JunePride or ArtmageDiactorus => Light,
            ArsFinite => Earth,
            MediusThePure or TheorealizedMedius or Pluto or PurificationPowerPatron or Junoldo or Vidolium => Dark,
            _ => 0
        };

        public static int Attack(int id) => id switch
        {
            Lucina => 2500, Regina => 2000, Fortuna => 2200, ElfnotePatron => 300, MediusThePure or TheorealizedMedius => 1800,
            ArsFinite or ArsDivision or ArsCorruption => 1000, JunePride => 3100, Strelitzia => 3000, PsychicEndPunisher => 3500,
            Archethys => 2000, Pluto => 2300, Diabell => 2500, Arcanite => 2400, EvolzarLars => 2500, Number90 => 2500,
            ArtmageDiactorus => 2800, PurificationPowerPatron => 300, Mediclius => 3000, DharcGloomy => 1850, SpLittleKnight => 1600,
            _ => 0
        };

        public static bool IsElfnoteMonster(int id) => id is Lucina or Regina or Fortuna or ElfnotePatron or Junoldo or JunePride or Strelitzia;
        public static bool IsElfnoteCard(int id) => IsElfnoteMonster(id) || id is Rhapsodia or Citrinitas;
        public static bool IsSpellcaster(int id) => id is Lucina or Regina or Fortuna or ArsDivision or JunePride or Arcanite;
        public static bool IsDarkFairy(int id) => id is MediusThePure or TheorealizedMedius or Pluto or PurificationPowerPatron or Vidolium;
        public static bool IsPatronMonster(int id) => id is ElfnotePatron or Vidolium or Junoldo or TheorealizedMedius or PurificationPowerPatron or Mediclius;
        public static bool IsArsMagna(int id) => id is ArsFinite or ArsDivision or ArsCorruption;
        public static bool IsTuner(int id) => id is ElfnotePatron or Pluto;
        public static bool IsSynchro(int id) => id is JunePride or Strelitzia or PsychicEndPunisher or Archethys or Pluto or Diabell or Arcanite;
        public static bool IsLink(int id) => id is PurificationPowerPatron or Mediclius or DharcGloomy or SpLittleKnight;
        public static bool IsXyz(int id) => id is EvolzarLars or Number90;
        public static bool IsExtraMonster(int id) => ExtraDeck.ContainsKey(id);
        public static bool IsSpellTrap(int id) => id is Rhapsodia or Acropolis or PastLull or Citrinitas or Terminus or InfiniteImpermanence or Typhoon;
        public static bool IsHandTrap(int id) => id is MulcharmyFuwalos or Nibiru or AshBlossom or AshBlossomAlt or GhostOgre or DrollAndLockBird;
        public static int LinkRating(int id) => id switch { PurificationPowerPatron or DharcGloomy or SpLittleKnight => 2, Mediclius => 3, _ => 1 };
    }
}
