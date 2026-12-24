namespace BotTest.Game.AI.Bots.MasterDuel.PowerPatron
{
    /// <summary>
    /// Card IDs of the user's Power Patron Ars Magna Artmage list (Omega export, 40 Main / 15 Extra / 15 Side).
    /// Names, texts and effect indexes were checked against the Omega card database (texts + Lua scripts) on
    /// 2026-11-14. Effect descriptions in Omega are cardId * 16 + string index (aux.Stringid).
    /// Set codes: Artmage 0x1cd, Power Patron 0x1ce, Ars Magna 0x1e6, Medius 0x1e8, Theorealize 0x1e0, DoomZ 0x1d2, Elfnote 0x1d8.
    /// Pendulum monsters destroyed / tributed / used as material go to the Extra Deck face-up: that is the
    /// "added to the Extra Deck face-up" trigger of every Power Patron Pendulum (EVENT_TO_DECK, face-up in ED).
    /// </summary>
    public static class PowerPatronCardId
    {
        // ---- Main Deck: Artmage monsters ----
        public const int Graflare = 60946049;          // WIND Dragon Lv5. 0: SS from hand (control Artmage card), then Set Artmage Spell from Deck (YesNo 2). 1: destroy opp S/T (quick with 3+ Types).
        public const int Finmel = 34541940;            // WIND Warrior Lv7. 0: SS from hand (control Artmage card), then draw 1 (YesNo 2). 1: Main Phase quick (3+ Types): negate all opp face-up monsters, halve ATK.
        public const int ArtmagePowerPatron = 23829452;// EARTH Illusion Lv1. Lock: no SS from ED except Fusion while face-up. 0: Main Phase quick Fusion (Artmage Fusion / Nerva) using it. 1: sent from hand/field to GY: search Artmage S/T (name not in GY).

        // ---- Main Deck: Power Patron Pendulums (scale 1, Lv10 / Vidolium scale 11, Lv12) ----
        public const int Vidolium = 70488851;          // DARK Fairy. P 0: destroy itself + (1) SS Power Patron monster from hand/GY or (2) Lv12 PP +5000. ED face-up 3: search PP card. SS proc: return F+S+X. SS 4: banish all GYs face-down.
        public const int Nervedo = 17473466;           // DARK Illusion, Artmage + PP. P (cont, yes/no 0): negate opp monster effect chained to our PP/Artmage monster effect, destroy itself. MZ 1: banish top 3 face-down, destroy itself -> Nerva. ED face-up 2: SS PP/Artmage from Deck/face-up ED (not Nervedo).
        public const int Jupredo = 43871165;           // DARK Machine, DoomZ + PP. P 0: destroy itself + a PP/DoomZ monster in hand/field, then destroy 1 card. MZ 1: Jupiter (not in this list). ED face-up 2: search PP/DoomZ S/T.
        public const int Junoldo = 10266279;           // DARK Fiend, Elfnote + PP. P 0: a PP monster is SS'd -> destroy itself, draw 2 discard 1. MZ 1: Junora (treated as Synchro). ED face-up 2: add PP/Elfnote card from face-up ED/GY.

        // ---- Main Deck: Medius ----
        public const int MediusThePure = 97556336;     // DARK Fairy Lv4. 0: NS/SS -> add or SS 1 PP monster from Deck. 1: GY: shuffle 1 monster from hand/face-up field into Deck -> SS itself (banished when it leaves).
        public const int TheorealizedMedius = 90875418;// DARK Fairy Lv4, treated as PP. 0: SS from hand (PP card on field), then add Theorealize S/T (YesNo 2). 1: a monster is banished face-up -> option 3 add Ars Magna card / option 4 banish itself, SS a "Diactorus" from ED.

        // ---- Main Deck: Ars Magna (Lv8: Finite LIGHT Warrior, Division EARTH Spellcaster, Corruption FIRE Dragon) ----
        public const int ArsFinite = 36270527;         // 0: banish from hand: search non-Warrior Ars Magna monster. (return on Fusion/Link SS). Banish 1 monster with PP Link.
        public const int ArsDivision = 99753860;       // 0: banish from hand: SS non-Spellcaster Ars Magna from GY/banishment. 1: return on Synchro/Link SS. 2: banish Ars Magna from GY: draw 1.
        public const int ArsCorruption = 62368221;     // 0: banish from hand: search Ars Magna S/T. (return on Xyz/Link SS). Banish S/T up to # PP Links.

        // ---- Main Deck: Spells / Traps ----
        public const int Acropolis = 74733322;         // Field. Extra NS of Medius. Ign (no desc): discard S/T, declare Artmage monster -> search it; lock: SS only Artmage / Medius the Pure / from ED.
        public const int Vandalism = 1122030;          // Continuous Spell. Activation (no desc): may add Medius the Pure (YesNo 1). 0: target face-up monster, treated as Artmage for Fusion this turn.
        public const int Citrinitas = 37279096;        // Continuous Spell, treated as Artmage + DoomZ + Elfnote. Ars Magna monsters' effects are quick with a PP Link. 1: once while face-up: search Medius / Ars Magna monster.
        public const int PastLull = 36709484;          // Normal Spell. 0: control Artmage/DoomZ/Elfnote card: SS Medius the Pure from hand/Deck (opp cannot respond). 1: GY banish: revive F/S/X to a Link-pointed zone.
        public const int Theorealize = 48739627;       // Normal Spell. Act (no desc): send Medius the Pure from Deck to GY, look at opp top card (options 2 top / 3 bottom). 1: GY banish: change Type + Attribute.
        public const int Terminus = 25661743;          // Normal Spell. 0: send PP monster from Deck/ED to GY, then add DARK Fairy (YesNo 2); only PP monsters attack this turn. 1: GY banish: banish (face-down) the monster our PP battles.
        public const int PendulumTreasure = 26237713;  // Normal Spell. Add 1 Pendulum Monster from Deck to the ED face-up (1 per turn).
        public const int InfiniteImpermanence = 10045474;
        public const int Philosophorum = 90728287;     // Normal Trap. 0: banish up to 3 Ars Magna (field/GY), negate that many face-up cards. 1: GY banish: return PP Link from GY to ED, SS it.
        public const int Impasto = 44654994;           // Counter Trap. 0: opp activates a monster effect: banish a Fusion we control until EP -> negate + destroy; 3+ Types: bounce opp S/T (YesNo 1). Same turn it is Set if we control an Artmage monster.

        // ---- Main Deck: hand traps ----
        public const int MulcharmyFuwalos = 42141493;
        public const int AshBlossom = 14558127;        // the list runs the alternate-art id 14558128 (alias 14558127)
        public const int AshBlossomAlt = 14558128;
        public const int GhostOgre = 59438930;
        public const int DrollAndLockBird = 94145021;

        // ---- Extra Deck ----
        public const int NonFinito = 74631897;         // Fusion Lv7 Illusion. Proc: discard S/T + tribute Lv7+ Artmage. 0: SS -> Set Artmage S/T from Deck. 1: once per opp turn quick Fusion using monsters we control.
        public const int ArtmageDiactorus = 27184601;  // Fusion Lv8 Fairy (Medius the Pure + Artmage). 0: change position. 1: negate field activation (3+ Types). 2: destroyed -> SS Medius.
        public const int Nerva = 53589300;             // Fusion Lv10 Illusion (3 Artmage / tribute 3 different Types, DEF). 0: when we activate an Artmage monster effect: it becomes "destroy all opp cards".
        public const int Dragostapelia = 69946549;     // Fusion Lv8 (Fusion + DARK). Quick: Predator Counter, negates the monster.
        public const int TitanicGalaxy = 63767246;     // Xyz R8 (2 Lv8). Negate a Spell effect on the field.
        public const int DoomZBreakDiactorus = 31010081;// Xyz R4 (2 Lv4). 0: SS -> destroy a DoomZ card in hand/field, then destroy 1 monster.
        public const int Graflareio = 65848113;        // Xyz R5. 1: detach -> search DoomZ S/T, then destroy 1 card.
        public const int GustavRocket = 92359409;      // Xyz R10. Quick (with material): negate opp monster effect + destroy + 1000.
        public const int GustavMax = 56910167;         // Xyz R10 (2 Lv10). Detach: 2000 damage.
        public const int Junora = 5914858;             // Synchro Lv10. On Synchro Summon: negate all opp face-up cards.
        public const int PurificationPowerPatron = 31822037; // Link-2 (2 non-Link). 0: Link Summoned + PP in GY: search Theorealize card. 1: quick Link with another DARK Fairy.
        public const int Mediclius = 4063756;          // Link-3 (2+ incl F/S/X/L). 0 (1+ pointed): negate opp monsters. 2+: unaffected. 1 (3 pointed): opp turn quick, banish itself + all opp cards.
        public const int BeyondThePendulum = 22125101; // Link-2 (2 effect incl a Pendulum). 0: Link Summoned in EMZ: pay 1200, search a Pendulum (lock: no monster effects until we Pendulum Summon).
        public const int SpLittleKnight = 29301450;    // Link-2. 0: banish a card (field/GY). 1: opp activation: banish 2 face-up monsters until EP.

        // ---- Opponent / generic ----
        public const int EffectVeiler = 97268402;
        public const int CalledByTheGrave = 24224830;
    }
}
