namespace BotTest.Game.AI.Bots.MasterDuel.DarkMagicianGirls
{
    /// <summary>
    /// Card IDs of the "Dark Magician Girls Genesys" list. Texts, Lua scripts (effect indexes, prompts, setcodes)
    /// and Genesys points were read from Omega's card DB (Contents/Files/Bundles/db) on 2026-11-17.
    /// Effect indexes are aux.Stringid(id, n): Omega reports them as id * 16 + n.
    /// </summary>
    public static class DmgCardId
    {
        // ---- Main Deck monsters ----
        /// <summary>Lv1 DARK Spellcaster. No descriptions. Hand (e1, HOPT): cost send 1 Lv6+ Spellcaster from Deck to GY, then SelectOption: 0 = SS itself, 1 = send itself to GY then may SS DM / DMG from GY (YesNo str 2). Field (e2, separate HOPT): send up to 2 S/T from hand/field, draw that many.</summary>
        public const int MagiciansSouls = 97631303;
        /// <summary>Lv6 DARK Spellcaster 2000, +300 per "Dark Magician" in the GYs. Setcodes 0x10a2, 0x30a2, 0x20a2 (she is a "Magician Girl").</summary>
        public const int DarkMagicianGirl = 38033121;
        /// <summary>Lv7 DARK Spellcaster Normal 2500.</summary>
        public const int DarkMagicianId = 46986414;
        /// <summary>Lv7. Name becomes DM on field / GY. One effect per turn (shared): 0 = hand: reveal 1 Spell, SS itself, then may Set 1 S/T that mentions DM from Deck (YesNo str 2). 1 = Quick on field: discard 1 Spell, destroy all opponent S/T.</summary>
        public const int PharaohsServant = 88570003;
        /// <summary>Fiend Lv1. 0 = Quick from hand after we took battle / opponent effect damage this turn: send itself, SS DM or DMG from Deck or GY. 1 = GY: our face-up Spellcaster destroyed by battle / opponent effect, add itself.</summary>
        public const int Magikuriboh = 31699677;
        /// <summary>Fiend Lv1. 0 = hand Quick when the opponent activates a monster effect / declares an attack: SS itself. 1 = field (once): opponent activates a monster effect on the field, or damage calc of their attack: add/SS DM or a 300/200 monster from Deck/GY, then may make that monster's ATK 0.</summary>
        public const int KuribohMultiply = 14965712;
        /// <summary>Lv5 LIGHT. 0 = discard (Quick, either turn): Magician Girls gain 300 ATK/DEF per different Magician Girl name on field + GYs. Face-up: our Spellcasters cannot be destroyed by effects nor targeted by opponent effects.</summary>
        public const int KiwiMagicianGirl = 82627406;
        /// <summary>Lv2. 0 = once per turn: Tribute 1 Magician Girl except Lemon, add 1 Spellcaster from Deck. 1 = battle target: SS a Spellcaster from hand (negated), redirect, halve.</summary>
        public const int LemonMagicianGirl = 34318086;
        /// <summary>Lv4. 0 = once per turn: discard 1 Spellcaster, draw 1. 1 = battle target: SS a Spellcaster from GY (not Chocolate), redirect, halve.</summary>
        public const int ChocolateMagicianGirl = 7198399;
        /// <summary>Lv3. Battle target: SS a Lv5- Spellcaster from hand, redirect, halve. Destroyed by battle / effect: add up to 3 other Magician Girls with different names from GY.</summary>
        public const int AppleMagicianGirl = 56132807;
        /// <summary>Lv1. 0 = Normal Summoned: add 1 Magician Girl from Deck. 1/2 = targeted by an effect / an attack: change position, SS 1 Magician Girl from Deck except Berry.</summary>
        public const int BerryMagicianGirl = 20747792;

        // ---- Main Deck Spells / Traps ----
        /// <summary>Normal Spell: if we control a face-up "Dark Magician Girl" (0x30a2): destroy all face-up opponent monsters. Does not mention DM.</summary>
        public const int DarkBurningAttack = 49702428;
        /// <summary>Quick-Play, 1 activation per turn: each player may SS 1 DARK Spellcaster from hand/Deck (their effects cannot activate this turn); if ours is an original DM / DMG, may add 1 S/T that mentions DM except Curtain. 30 Genesys points.</summary>
        public const int DarkMagicalCurtain = 41350417;
        /// <summary>Normal Spell, 1 activation per turn: if we control DM: SS DMG from hand / Deck / GY, then may Set DBA (only listed card in the list) from Deck.</summary>
        public const int BondTeacherStudent = 60709218;
        /// <summary>Quick-Play: count DM / DMG on field + GYs. 1+: a DARK Spellcaster +1000 ATK. 2+: the opponent cannot respond to our S/T activations this turn and our S/T cannot be destroyed by their effects. 3+: our DARK Spellcasters are unaffected by their effects this turn.</summary>
        public const int DarkMagicExpanded = 111280;
        /// <summary>Continuous Spell. Activation (HOPT): look at top 3, may add DM or an S/T that mentions DM. Trigger (str 1, HOPT): DM Normal/Special Summoned to our field, banish 1 opponent card (target).</summary>
        public const int DarkMagicalCircle = 47222536;
        public const int MagicalizedFusion = 11827244;
        public const int Polymerization = 24094653;
        public const int GreaterPolymerization = 7614732;
        /// <summary>Normal Trap (str 0: activate the turn it is Set by revealing a Spellcaster). Str 1: a monster effect activated in response to a card that mentions DM: negate it, and that name's monster effects this turn. Str 2 (GY): we SS DM, pay 2500 LP, Set it.</summary>
        public const int DarkMagicTalisman = 71440209;
        /// <summary>Normal Trap: SS DM from hand, then SS 1 Lv7- DARK Spellcaster from Deck. GY (str 0): we control DM, not the turn it was sent: banish it, negate a face-up opponent S/T until end of turn.</summary>
        public const int MagicianNavigation = 7922915;

        // ---- Extra Deck ----
        /// <summary>Fusion Lv8 2800: DM or DMG + 1 Spellcaster. Str 1, once per turn: a S/T card or effect is activated, draw 1; if a S/T may Set it (str 0); a Trap / Quick-Play may be activated this turn. Destroyed: SS DM and DMG from hand / Deck / GY.</summary>
        public const int TheDarkMagicians = 50237654;
        /// <summary>Fusion Lv12 4500: 5 Spellcasters, must be Fusion Summoned. Fusion Summoned with 5 different Spellcaster names: destroy all opponent cards. Cannot be Tributed / Fusion material / destroyed by card effects.</summary>
        public const int QuintetMagician = 84433295;
        /// <summary>Xyz Rank 6: 2 Lv6 Spellcasters. Once per turn: detach 1 + banish 1 card from hand: take control of an opponent monster until End Phase, or SS 1 monster from their GY.</summary>
        public const int MagiMagiGal = 10000030;
        /// <summary>Xyz Rank 7: 2 Lv7, or on a Rank 6 Spellcaster Xyz. Str 1: detach 1, SS 1 Spellcaster Normal monster (DM) from hand / Deck. Str 2 (HOPT): a Spellcaster Normal monster declares an attack: banish 1 opponent card.</summary>
        public const int EbonIllusionMagician = 96471335;

        // ---- Side Deck ----
        public const int DarkMagicAttack = 2314238;

        /// <summary>Unknown card drawn during a simulated line (cannot be used by the planner).</summary>
        public const int UnknownCard = -1;

        public static readonly Dictionary<int, string> Names = new()
        {
            [MagiciansSouls] = "Magicians' Souls",
            [DarkMagicianGirl] = "Dark Magician Girl",
            [DarkMagicianId] = "Dark Magician",
            [PharaohsServant] = "Dark Magician, the Pharaoh's Servant",
            [Magikuriboh] = "Magikuriboh",
            [KuribohMultiply] = "Kuriboh - Multiply!",
            [KiwiMagicianGirl] = "Kiwi Magician Girl",
            [LemonMagicianGirl] = "Lemon Magician Girl",
            [ChocolateMagicianGirl] = "Chocolate Magician Girl",
            [AppleMagicianGirl] = "Apple Magician Girl",
            [BerryMagicianGirl] = "Berry Magician Girl",
            [DarkBurningAttack] = "Dark Burning Attack",
            [DarkMagicalCurtain] = "Dark Magical Curtain",
            [BondTeacherStudent] = "Bond Between Teacher and Student",
            [DarkMagicExpanded] = "Dark Magic Expanded",
            [DarkMagicalCircle] = "Dark Magical Circle",
            [MagicalizedFusion] = "Magicalized Fusion",
            [Polymerization] = "Polymerization",
            [GreaterPolymerization] = "Greater Polymerization",
            [DarkMagicTalisman] = "Dark Magic Talisman",
            [MagicianNavigation] = "Magician Navigation",
            [TheDarkMagicians] = "The Dark Magicians",
            [QuintetMagician] = "Quintet Magician",
            [MagiMagiGal] = "Magi Magi ☆ Magician Gal",
            [EbonIllusionMagician] = "Ebon Illusion Magician",
            [DarkMagicAttack] = "Dark Magic Attack",
        };

        /// <summary>Spellcaster monsters of the list (Main + Extra).</summary>
        public static readonly HashSet<int> Spellcasters = new()
        {
            MagiciansSouls, DarkMagicianGirl, DarkMagicianId, PharaohsServant, KiwiMagicianGirl, LemonMagicianGirl,
            ChocolateMagicianGirl, AppleMagicianGirl, BerryMagicianGirl, TheDarkMagicians, QuintetMagician, MagiMagiGal, EbonIllusionMagician
        };

        /// <summary>"Magician Girl" (0x20a2) monsters: the five Girls and Dark Magician Girl.</summary>
        public static readonly HashSet<int> MagicianGirls = new()
        {
            DarkMagicianGirl, KiwiMagicianGirl, LemonMagicianGirl, ChocolateMagicianGirl, AppleMagicianGirl, BerryMagicianGirl
        };

        /// <summary>DARK Spellcasters of the Main Deck (Curtain / Navigation / Dark Magic Expanded).</summary>
        public static readonly HashSet<int> DarkSpellcasters = new() { MagiciansSouls, DarkMagicianGirl, DarkMagicianId, PharaohsServant };

        /// <summary>Cards whose script lists "Dark Magician" (aux.AddCodeList 46986414): Talisman protects their activations.</summary>
        public static readonly HashSet<int> MentionsDarkMagician = new()
        {
            MagiciansSouls, DarkMagicianGirl, Magikuriboh, KuribohMultiply, DarkMagicalCurtain, BondTeacherStudent, DarkMagicExpanded,
            DarkMagicalCircle, DarkMagicTalisman, MagicianNavigation, DarkMagicAttack
        };

        /// <summary>Spells/Traps that mention DM and can be searched / set from the Deck (Curtain search excludes Curtain).</summary>
        public static readonly int[] DmSpellTraps =
        {
            BondTeacherStudent, DarkMagicalCircle, DarkMagicExpanded, DarkMagicTalisman, MagicianNavigation, DarkMagicalCurtain
        };

        public static readonly HashSet<int> NormalSpells = new() { DarkBurningAttack, BondTeacherStudent, MagicalizedFusion, Polymerization, GreaterPolymerization };
        public static readonly HashSet<int> QuickPlaySpells = new() { DarkMagicalCurtain, DarkMagicExpanded };
        public static readonly HashSet<int> Traps = new() { DarkMagicTalisman, MagicianNavigation };

        public static bool IsSpell(int id) => NormalSpells.Contains(id) || QuickPlaySpells.Contains(id) || id == DarkMagicalCircle || id == DarkMagicAttack;

        public static bool IsSpellTrap(int id) => IsSpell(id) || Traps.Contains(id);

        public static bool IsMonster(int id) => Spellcasters.Contains(id) || id is Magikuriboh or KuribohMultiply;

        public static bool IsExtra(int id) => id is TheDarkMagicians or QuintetMagician or MagiMagiGal or EbonIllusionMagician;

        /// <summary>Name for "different names" / "Dark Magician" checks: the Pharaoh's Servant is named DM on the field and in the GY.</summary>
        public static int NameCode(int id) => id == PharaohsServant ? DarkMagicianId : id;

        public static bool IsDmNamed(int id) => id is DarkMagicianId or PharaohsServant;

        public static int Level(int id) => id switch
        {
            MagiciansSouls or Magikuriboh or KuribohMultiply or BerryMagicianGirl => 1,
            LemonMagicianGirl => 2,
            AppleMagicianGirl => 3,
            ChocolateMagicianGirl => 4,
            KiwiMagicianGirl => 5,
            DarkMagicianGirl => 6,
            DarkMagicianId or PharaohsServant => 7,
            TheDarkMagicians => 8,
            QuintetMagician => 12,
            _ => 0
        };

        public static int BaseAttack(int id) => id switch
        {
            MagiciansSouls => 0,
            DarkMagicianGirl => 2000,
            DarkMagicianId or PharaohsServant => 2500,
            Magikuriboh or KuribohMultiply => 300,
            KiwiMagicianGirl => 1800,
            LemonMagicianGirl => 800,
            ChocolateMagicianGirl => 1600,
            AppleMagicianGirl => 1200,
            BerryMagicianGirl => 400,
            TheDarkMagicians => 2800,
            QuintetMagician => 4500,
            MagiMagiGal => 2400,
            EbonIllusionMagician => 2500,
            _ => 0
        };

        public static string Name(int id) => id == UnknownCard ? "unknown draw" : Names.TryGetValue(id, out var name) ? name : $"#{id}";
    }
}
