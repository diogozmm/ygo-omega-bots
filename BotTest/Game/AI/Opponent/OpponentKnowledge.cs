using OmegaBotWrapper;

namespace BotTest.Game.AI.Opponent
{
    public enum Matchup
    {
        Unknown,
        Lunalight,
        SkyStriker,
        Exosister,
        Labrynth,
        WhiteForest
    }

    /// <summary>What an opponent's activation means for the duel, used to decide whether it deserves an interruption.</summary>
    public enum ThreatRole
    {
        /// <summary>Small value, the opponent keeps playing either way.</summary>
        Minor,
        /// <summary>Prolongs a line that is already established.</summary>
        Extender,
        /// <summary>Gives access to the engine (search, deck summon, draw into combo).</summary>
        EngineAccess,
        /// <summary>Directly enables the Fusion / Xyz / Link payoff.</summary>
        Enabler,
        /// <summary>Generates advantage again every turn (recursion, end-phase search, set from GY).</summary>
        Recurring,
        /// <summary>Removes or steals our cards, or threatens lethal.</summary>
        BoardThreat,
        /// <summary>Negates or protects (we may want to bait it first).</summary>
        Protection,
        /// <summary>Generic hand trap used against us.</summary>
        HandTrap
    }

    /// <summary>What an opponent interruption can hit in our line (used by the opponent model and robust planning).</summary>
    [Flags]
    public enum InterruptionKind
    {
        None = 0,
        /// <summary>Negates an effect that adds, summons or sends from the Deck (Ash Blossom, Crossout Designator).</summary>
        DeckAccess = 1,
        /// <summary>Negates a monster effect on the field (Infinite Impermanence, Effect Veiler, Forbidden Chalice, Ghost Mourner).</summary>
        MonsterEffect = 2,
        /// <summary>Destroys the card whose effect was activated on the field (Ghost Ogre).</summary>
        FieldActivation = 4,
        /// <summary>No more adds from the Deck for the turn (Droll &amp; Lock Bird).</summary>
        SearchLock = 8,
        /// <summary>Draws a card for each Special Summon (Maxx "C", Mulcharmy): makes long lines cost cards.</summary>
        SummonDraw = 16,
        /// <summary>Ends the line after the 5th summon (Nibiru).</summary>
        SummonCount = 32,
        /// <summary>Stops effects in / banishes from the GY (Skull Meister, Ghost Belle, D.D. Crow, Dimension Shifter, Bystials).</summary>
        GyEffect = 64,
        /// <summary>Negates a Spell/Trap activation.</summary>
        SpellTrapNegate = 128
    }

    public readonly record struct CardKnowledge(string Name, Matchup Archetype, ThreatRole Role, int Value);

    /// <summary>
    /// Public knowledge about the three practice matchups. Values come from reading the real card texts
    /// (Omega DB) and are only used for cards the opponent has legally shown: field, GY, banishment or
    /// an activation on the chain.
    /// </summary>
    public static class OpponentKnowledge
    {
        private static readonly Dictionary<int, CardKnowledge> Cards = new()
        {
            // ---------------- Lunalight ----------------
            [11317977] = new("Lunalight Black Sheep", Matchup.Lunalight, ThreatRole.EngineAccess, 7),   // discard: search Polymerization / recover
            [35618217] = new("Lunalight Kaleido Chick", Matchup.Lunalight, ThreatRole.Enabler, 6),     // name copy as material, GY Poly recovery
            [8379983] = new("Lunalight Gold Leo", Matchup.Lunalight, ThreatRole.EngineAccess, 6),       // summon: search Lunalight
            [11876803] = new("Lunalight Scarlet Tiger", Matchup.Lunalight, ThreatRole.EngineAccess, 6), // SS + Polymerization
            [47705572] = new("Lunalight Wolf", Matchup.Lunalight, ThreatRole.Enabler, 8),               // pendulum Fusion from field/GY
            [83190280] = new("Lunalight Tiger", Matchup.Lunalight, ThreatRole.Extender, 4),
            [14152693] = new("Lunalight Emerald Bird", Matchup.Lunalight, ThreatRole.Extender, 4),
            [48427163] = new("Lunalight Purple Butterfly", Matchup.Lunalight, ThreatRole.Extender, 3),
            [50546208] = new("Lunalight Yellow Marten", Matchup.Lunalight, ThreatRole.Extender, 4),
            [84812868] = new("Lunalight White Rabbit", Matchup.Lunalight, ThreatRole.Extender, 4),
            [11439455] = new("Lunalight Blue Cat", Matchup.Lunalight, ThreatRole.Extender, 4),
            [35763582] = new("Lunalight Silver Hound", Matchup.Lunalight, ThreatRole.Protection, 7),    // GY: negate S/T activation
            [94919024] = new("Lunalight Crimson Fox", Matchup.Lunalight, ThreatRole.Protection, 7),     // GY: negate targeting of Lunalight
            [87931906] = new("Lunalight Fusion", Matchup.Lunalight, ThreatRole.Enabler, 8),
            [24094653] = new("Polymerization", Matchup.Lunalight, ThreatRole.Enabler, 8),
            [2344618] = new("Lunalight Masquerade", Matchup.Lunalight, ThreatRole.Recurring, 5),
            [11193246] = new("Lunalight Reincarnation Dance", Matchup.Lunalight, ThreatRole.EngineAccess, 6),
            [13935001] = new("Lunalight Serenade Dance", Matchup.Lunalight, ThreatRole.Extender, 5),
            [51777272] = new("Lunalight Cat Dancer", Matchup.Lunalight, ThreatRole.BoardThreat, 6),
            [97165977] = new("Lunalight Panther Dancer", Matchup.Lunalight, ThreatRole.BoardThreat, 6),
            [24550676] = new("Lunalight Leo Dancer", Matchup.Lunalight, ThreatRole.BoardThreat, 9),     // untargetable, indestructible by opp effects
            [54701958] = new("Lunalight Liger Dancer", Matchup.Lunalight, ThreatRole.BoardThreat, 10),
            [81196066] = new("Lunalight Perfume Dancer", Matchup.Lunalight, ThreatRole.Extender, 5),
            [88753594] = new("Lunalight Sabre Dancer", Matchup.Lunalight, ThreatRole.BoardThreat, 7),

            // ---------------- Sky Striker ----------------
            [26077387] = new("Sky Striker Ace - Raye", Matchup.SkyStriker, ThreatRole.EngineAccess, 7),
            [37351133] = new("Sky Striker Ace - Roze", Matchup.SkyStriker, ThreatRole.Extender, 4),
            [63166095] = new("Sky Striker Mobilize - Engage!", Matchup.SkyStriker, ThreatRole.EngineAccess, 7),
            [98338152] = new("Sky Striker Mecha - Widow Anchor", Matchup.SkyStriker, ThreatRole.BoardThreat, 8),
            [99550630] = new("Sky Striker Maneuver - Afterburners!", Matchup.SkyStriker, ThreatRole.BoardThreat, 7),
            [25955749] = new("Sky Striker Maneuver - Jamming Waves!", Matchup.SkyStriker, ThreatRole.BoardThreat, 6),
            [46271408] = new("Sky Striker Maneuver - Scissors Cross", Matchup.SkyStriker, ThreatRole.Extender, 5),
            [21623008] = new("Sky Striker Maneuver - Vector Blast", Matchup.SkyStriker, ThreatRole.Minor, 3),
            [52340444] = new("Sky Striker Mecha - Hornet Drones", Matchup.SkyStriker, ThreatRole.Extender, 4),
            [51227866] = new("Sky Striker Mecha - Shark Cannon", Matchup.SkyStriker, ThreatRole.Minor, 3),
            [25733157] = new("Sky Striker Mecha - Eagle Booster", Matchup.SkyStriker, ThreatRole.Protection, 6),
            [24010609] = new("Sky Striker Mecha Modules - Multirole", Matchup.SkyStriker, ThreatRole.Recurring, 7),
            [50005218] = new("Sky Striker Airspace - Area Zero", Matchup.SkyStriker, ThreatRole.Recurring, 6),
            [9726840] = new("Sky Striker Mobilize - Linkage!", Matchup.SkyStriker, ThreatRole.Enabler, 6),
            [34433770] = new("Sky Striker Special Maneuver - Lemnisgate!", Matchup.SkyStriker, ThreatRole.Extender, 5),
            [97616504] = new("Sky Striker Mecharmory - Hercules Base", Matchup.SkyStriker, ThreatRole.Recurring, 5),
            [61151074] = new("Sky Striker Mecha - Adil Saber", Matchup.SkyStriker, ThreatRole.Minor, 4),
            [63288573] = new("Sky Striker Ace - Kagari", Matchup.SkyStriker, ThreatRole.Recurring, 7),
            [90673288] = new("Sky Striker Ace - Shizuku", Matchup.SkyStriker, ThreatRole.Recurring, 6),
            [8491308] = new("Sky Striker Ace - Hayate", Matchup.SkyStriker, ThreatRole.Minor, 4),
            [12421694] = new("Sky Striker Ace - Kaina", Matchup.SkyStriker, ThreatRole.Minor, 3),
            [75147529] = new("Sky Striker Ace - Zeke", Matchup.SkyStriker, ThreatRole.BoardThreat, 6),
            [76072561] = new("Sky Striker Ace = Zero", Matchup.SkyStriker, ThreatRole.BoardThreat, 8),
            [98462037] = new("Sky Striker Ace - Azalea", Matchup.SkyStriker, ThreatRole.BoardThreat, 7),
            [56741506] = new("Sky Striker Ace - Azalea Temperance", Matchup.SkyStriker, ThreatRole.BoardThreat, 7),
            [63013339] = new("Sky Striker Ace - Camellia", Matchup.SkyStriker, ThreatRole.BoardThreat, 6),
            [25072579] = new("Prototype Sky Striker Ace - Amatsu", Matchup.SkyStriker, ThreatRole.Protection, 6),

            // ---------------- Exosister ----------------
            [16474916] = new("Exosister Elis", Matchup.Exosister, ThreatRole.Extender, 5),
            [43863925] = new("Exosister Stella", Matchup.Exosister, ThreatRole.Extender, 6),
            [79858629] = new("Exosister Irene", Matchup.Exosister, ThreatRole.Extender, 4),
            [5352328] = new("Exosister Sophia", Matchup.Exosister, ThreatRole.Extender, 4),
            [37343995] = new("Exosister Martha", Matchup.Exosister, ThreatRole.EngineAccess, 7),
            [77913594] = new("Exosister Pax", Matchup.Exosister, ThreatRole.EngineAccess, 7),
            [77891946] = new("Exosister Vadis", Matchup.Exosister, ThreatRole.EngineAccess, 8),
            [52335937] = new("Exosister Betrayal", Matchup.Exosister, ThreatRole.EngineAccess, 7),
            [4408198] = new("Exosister Arment", Matchup.Exosister, ThreatRole.Enabler, 7),
            [197042] = new("Exosister Returnia", Matchup.Exosister, ThreatRole.BoardThreat, 8),
            [30802207] = new("Exosister Carpedivem", Matchup.Exosister, ThreatRole.Protection, 6),
            [78135071] = new("Exosister Kaspitell", Matchup.Exosister, ThreatRole.EngineAccess, 6),
            [42741437] = new("Exosister Mikailis", Matchup.Exosister, ThreatRole.BoardThreat, 8),
            [5530780] = new("Exosister Gibrine", Matchup.Exosister, ThreatRole.Protection, 8),
            [41524885] = new("Exosister Asophiel", Matchup.Exosister, ThreatRole.Protection, 7),
            [77675029] = new("Exosister Karmael", Matchup.Exosister, ThreatRole.Protection, 6),
            [59242457] = new("Exosisters Magnifica", Matchup.Exosister, ThreatRole.BoardThreat, 9),

            // ---------------- Generic hand traps / staples seen against us ----------------
            [43898403] = new("Twin Twisters", Matchup.Unknown, ThreatRole.BoardThreat, 6),
            [14558127] = new("Ash Blossom & Joyous Spring", Matchup.Unknown, ThreatRole.HandTrap, 5),
            [59438930] = new("Ghost Ogre & Snow Rabbit", Matchup.Unknown, ThreatRole.HandTrap, 5),
            [10045474] = new("Infinite Impermanence", Matchup.Unknown, ThreatRole.HandTrap, 5),
            [97268402] = new("Effect Veiler", Matchup.Unknown, ThreatRole.HandTrap, 5),
            [94145021] = new("Droll & Lock Bird", Matchup.Unknown, ThreatRole.HandTrap, 6),
            [27204311] = new("Nibiru, the Primal Being", Matchup.Unknown, ThreatRole.HandTrap, 6),
            [23434538] = new("Maxx \"C\"", Matchup.Unknown, ThreatRole.HandTrap, 6),
            [42141493] = new("Mulcharmy Fuwalos", Matchup.Unknown, ThreatRole.HandTrap, 6),
            [84192580] = new("Mulcharmy Purulia", Matchup.Unknown, ThreatRole.HandTrap, 6),
            [87126721] = new("Mulcharmy Meowls", Matchup.Unknown, ThreatRole.HandTrap, 6),
            [24224830] = new("Called by the Grave", Matchup.Unknown, ThreatRole.Protection, 4),
            [65681983] = new("Crossout Designator", Matchup.Unknown, ThreatRole.HandTrap, 5),
            [24508238] = new("D.D. Crow", Matchup.Unknown, ThreatRole.HandTrap, 4),
            [73642296] = new("Ghost Belle & Haunted Mansion", Matchup.Unknown, ThreatRole.HandTrap, 4),
            [25311006] = new("Triple Tactics Talent", Matchup.Unknown, ThreatRole.HandTrap, 6),
            [24299458] = new("Forbidden Droplet", Matchup.Unknown, ThreatRole.BoardThreat, 7),
            [52038441] = new("Ghost Mourner & Moonlit Chill", Matchup.Unknown, ThreatRole.HandTrap, 4),
            [8267140] = new("Cosmic Cyclone", Matchup.Unknown, ThreatRole.BoardThreat, 7),
            [78135091] = new("Exosister Kaspitell", Matchup.Exosister, ThreatRole.EngineAccess, 6),
            [41524905] = new("Exosister Asophiel", Matchup.Exosister, ThreatRole.Protection, 7),
            [91800273] = new("Dimension Shifter", Matchup.Unknown, ThreatRole.HandTrap, 7),
            [6637331] = new("Bystial Druiswurm", Matchup.Unknown, ThreatRole.HandTrap, 4),
            [33854624] = new("Bystial Magnamhut", Matchup.Unknown, ThreatRole.HandTrap, 4),
            [15693423] = new("Evenly Matched", Matchup.Unknown, ThreatRole.BoardThreat, 9),
            [18144506] = new("Harpie's Feather Duster", Matchup.Unknown, ThreatRole.BoardThreat, 8),
            // Generic search spells seen before Martha. Neither identifies the deck by itself.
            [23153227] = new("Seventh Ascension", Matchup.Unknown, ThreatRole.EngineAccess, 7),
            [7477101] = new("Seventh Tachyon", Matchup.Unknown, ThreatRole.EngineAccess, 8),
            [14532163] = new("Lightning Storm", Matchup.Unknown, ThreatRole.BoardThreat, 8),
            [54693926] = new("Dark Ruler No More", Matchup.Unknown, ThreatRole.BoardThreat, 7),

            // ---------------- Cards of the user's Lunalight / Sky Striker / Exosister lists (Omega backup, 2026-11-14) ----------------
            // ---- Lunalight support ----
            [57103969] = new("Fire Formation - Tenki", Matchup.Lunalight, ThreatRole.EngineAccess, 6),
            // User list "Lunalight Meta" (backup of 2026-11-26): its generic Main and Extra Deck cards.
            [81439173] = new("Foolish Burial", Matchup.Unknown, ThreatRole.EngineAccess, 5),            // sends Kaleido Chick / Black Sheep / Silver Hound
            [65305468] = new("Number F0: Utopic Future", Matchup.Unknown, ThreatRole.BoardThreat, 6),    // not destroyed by battle, no battle damage; detaches instead of being destroyed
            [26973555] = new("Number F0: Utopic Draco Future", Matchup.Unknown, ThreatRole.Protection, 9), // not destroyed by battle or effects; negates our monster effect and takes the monster
            [4063756] = new("Mediclius the Extraordinary Power Patron", Matchup.Unknown, ThreatRole.BoardThreat, 8), // negates our monsters; unaffected / banishes our field when it points to more
            [8809344] = new("Outer Entity Nyarla", Matchup.Unknown, ThreatRole.Minor, 3),

            // ---- Sky Striker list ----
            [20508881] = new("Radiant Typhoon Vision", Matchup.SkyStriker, ThreatRole.EngineAccess, 5),
            [30271097] = new("The Fallen & The Virtuous", Matchup.SkyStriker, ThreatRole.BoardThreat, 7),
            [98829635] = new("Forbidden Crown", Matchup.Unknown, ThreatRole.Protection, 5),
            [70368879] = new("Upstart Goblin", Matchup.Unknown, ThreatRole.Minor, 1),
            [5318639] = new("Mystical Space Typhoon", Matchup.Unknown, ThreatRole.BoardThreat, 5),
            [32807846] = new("Reinforcement of the Army", Matchup.Unknown, ThreatRole.EngineAccess, 4),
            [76666602] = new("The Dragon that Devours the Dogma", Matchup.Unknown, ThreatRole.BoardThreat, 6),
            [78397691] = new("Ecclesia and the Dark Dragon", Matchup.Unknown, ThreatRole.BoardThreat, 6),

            // ---- Exosister list ----
            [16889337] = new("Aratama", Matchup.Exosister, ThreatRole.EngineAccess, 6),
            [67972302] = new("Sakitama", Matchup.Exosister, ThreatRole.Extender, 4),
            [9627299] = new("Ichiki Sayori-Hime", Matchup.Exosister, ThreatRole.Extender, 5),
            [67750322] = new("Skull Meister", Matchup.Unknown, ThreatRole.HandTrap, 4),
            [31834488] = new("Book of Lunar Eclipse", Matchup.Unknown, ThreatRole.BoardThreat, 5),
            [25789292] = new("Forbidden Chalice", Matchup.Unknown, ThreatRole.Protection, 5),

            // ---------------- Labrynth / Ashtra (user list "Labrynth Meta", decoded from the Omega replay of 2026-11-18) ----------------
            [73602965] = new("Arias the Labrynth Butler", Matchup.Labrynth, ThreatRole.Extender, 5),        // quick: SS Labrynth / Set a Normal Trap from the hand
            [1225009] = new("Arianna the Labrynth Servant", Matchup.Labrynth, ThreatRole.EngineAccess, 7),   // summon: search Labrynth
            [81497285] = new("Lady Labrynth of the Silver Castle", Matchup.Labrynth, ThreatRole.BoardThreat, 7), // Sets Normal Traps from the Deck; protected while they control a Set card
            [2347656] = new("Lovely Labrynth of the Silver Castle", Matchup.Labrynth, ThreatRole.BoardThreat, 8), // re-Sets traps, no monster effects in response to them
            [37629703] = new("Labrynth Chandraglier", Matchup.Labrynth, ThreatRole.EngineAccess, 5),
            [74018812] = new("Labrynth Stovie Torbie", Matchup.Labrynth, ThreatRole.EngineAccess, 5),
            [92714517] = new("Big Welcome Labrynth", Matchup.Labrynth, ThreatRole.Extender, 6),             // SS Labrynth, then bounces one of theirs (dodges our negation)
            [2906939] = new("Ashtrashen - Gate to the Worlds Beyond", Matchup.Labrynth, ThreatRole.EngineAccess, 7),
            [38114652] = new("Mikumari the Banisher Ashtra", Matchup.Labrynth, ThreatRole.EngineAccess, 6),
            [38331244] = new("Akasuna the Battle Ashtra", Matchup.Labrynth, ThreatRole.BoardThreat, 6),
            [1710647] = new("Yoa the Plague Ashtra", Matchup.Labrynth, ThreatRole.EngineAccess, 5),
            [91444835] = new("Ashtra's Howl", Matchup.Labrynth, ThreatRole.Enabler, 6),                     // Tuner from a Set Trap: instant Synchro (our Mech Beast Token is material)
            [64455720] = new("Ashtra's Web", Matchup.Labrynth, ThreatRole.Enabler, 6),
            [37839434] = new("Ashtra's Domain", Matchup.Labrynth, ThreatRole.Protection, 6),               // negates a Spell/Trap effect while we control no Set card
            [17020474] = new("Ashtraja Susanoo", Matchup.Labrynth, ThreatRole.BoardThreat, 8),
            [43419178] = new("Ashtraya Mikumari-no-Mikoto", Matchup.Labrynth, ThreatRole.BoardThreat, 7),
            [80101899] = new("Trap Trick", Matchup.Labrynth, ThreatRole.EngineAccess, 5),
            [6351147] = new("Transaction Rollback", Matchup.Labrynth, ThreatRole.Extender, 5),
            [63111591] = new("Crow, the Carrion Cutpurse", Matchup.Labrynth, ThreatRole.Extender, 4),
            [30748475] = new("Destructive Daruma Karma Cannon", Matchup.Unknown, ThreatRole.BoardThreat, 8),
            [63086455] = new("Terrors of the Overroot", Matchup.Unknown, ThreatRole.BoardThreat, 6),
            [49299410] = new("The Black Goat Laughs", Matchup.Unknown, ThreatRole.BoardThreat, 6),
            // User list "Labrynth Genesys" (Omega export, 2026-11-18): cards the Meta list does not run.
            [5380979] = new("Welcome Labrynth", Matchup.Labrynth, ThreatRole.Extender, 6),
            [60990740] = new("Absolute King Back Jack", Matchup.Unknown, ThreatRole.Extender, 4),
            [82956214] = new("Dogmatika Punishment", Matchup.Unknown, ThreatRole.BoardThreat, 7),
            [41373230] = new("Titaniklad the Ash Dragon", Matchup.Unknown, ThreatRole.BoardThreat, 6),
            [48832775] = new("Dinomorphia Kentregina", Matchup.Unknown, ThreatRole.BoardThreat, 6),
            [50954680] = new("Crystal Wing Synchro Dragon", Matchup.Unknown, ThreatRole.Protection, 8),
            [80666118] = new("Scarlight Red Dragon Archfiend", Matchup.Unknown, ThreatRole.BoardThreat, 7),
            [821049] = new("Visas Amritara", Matchup.Unknown, ThreatRole.Extender, 5),
            [25862681] = new("Ancient Fairy Dragon", Matchup.Unknown, ThreatRole.EngineAccess, 5),
            // User list "Lunalight Genesys" (Omega export, 2026-11-18): cards the Meta list does not run.
            [87209160] = new("Tri-Brigade Fraktall", Matchup.Lunalight, ThreatRole.EngineAccess, 5),   // sends a Beast from the Deck (Kaleido Chick, Black Sheep)
            [48444114] = new("Luna Light Perfume", Matchup.Lunalight, ThreatRole.Extender, 5),        // revive a Lunalight; GY: search one
            [58570206] = new("Heavy Polymerization", Matchup.Lunalight, ThreatRole.Enabler, 8),
            [53129443] = new("Dark Hole", Matchup.Unknown, ThreatRole.BoardThreat, 8),
            [69946549] = new("Predaplant Dragostapelia", Matchup.Unknown, ThreatRole.BoardThreat, 7),
            [96381979] = new("Brotherhood of the Fire Fist - Tiger King", Matchup.Unknown, ThreatRole.EngineAccess, 5),
            [46772449] = new("Evilswarm Exciton Knight", Matchup.Unknown, ThreatRole.BoardThreat, 8),
            [6983839] = new("Tornado Dragon", Matchup.Unknown, ThreatRole.BoardThreat, 6),
            // ---------------- White Forest / Azamina (user list "WF Azamina Genesys", read from the Omega save on 2026-11-24) ----------------
            [61980241] = new("Elzette of the White Forest", Matchup.WhiteForest, ThreatRole.EngineAccess, 7), // SS itself + search, for a Spell/Trap
            [25592142] = new("Astellar of the White Forest", Matchup.WhiteForest, ThreatRole.EngineAccess, 8), // SS a LIGHT Spellcaster Tuner from the Deck
            [98385955] = new("Silvy of the White Forest", Matchup.WhiteForest, ThreatRole.EngineAccess, 6), // searches a Spell/Trap; GY: returns a Synchro to revive itself
            [24779554] = new("Rucia of the White Forest", Matchup.WhiteForest, ThreatRole.Extender, 5),
            [38648860] = new("Elzette, Azamina of the White Forest", Matchup.WhiteForest, ThreatRole.Enabler, 7), // Fusion Summon from the field
            [60145298] = new("Diabellze the White Witch", Matchup.WhiteForest, ThreatRole.EngineAccess, 7), // see WhiteForestRules for its protection
            [65033975] = new("Queen Azamina", Matchup.WhiteForest, ThreatRole.Extender, 5),
            [99289828] = new("Tales of the White Forest", Matchup.WhiteForest, ThreatRole.EngineAccess, 6),
            [3496543] = new("Sinful Spoils of the White Forest", Matchup.WhiteForest, ThreatRole.Enabler, 7), // quick Fusion Summon or summon from the hand
            [94845588] = new("The Hallowed Azamina", Matchup.WhiteForest, ThreatRole.Enabler, 8), // Azamina Fusion from the Extra Deck
            [20934683] = new("Azamina Debtors", Matchup.WhiteForest, ThreatRole.Enabler, 8), // the same at Quick-Play speed
            [93723936] = new("Scourge of the White Forest", Matchup.WhiteForest, ThreatRole.BoardThreat, 6), // Tributes a Synchro: negate a face-up card
            [35778533] = new("Beware the White Forest", Matchup.WhiteForest, ThreatRole.BoardThreat, 6), // destroys one of our cards
            [62995268] = new("Woes of the White Forest", Matchup.WhiteForest, ThreatRole.EngineAccess, 8), // SS from the Deck, then Synchro on our turn
            [39491690] = new("Azamina Aphes", Matchup.WhiteForest, ThreatRole.BoardThreat, 8), // bounces several of our cards
            [14307929] = new("Diabell, Queen of the White Forest", Matchup.WhiteForest, ThreatRole.BoardThreat, 8), // answers our activation with a Tuner Synchro
            [41924516] = new("Silvera, Wolf Tamer of the White Forest", Matchup.WhiteForest, ThreatRole.BoardThreat, 8), // turns all our monsters face-down
            [77313225] = new("Rciela, Sinister Soul of the White Forest", Matchup.WhiteForest, ThreatRole.EngineAccess, 7), // search; protects their Synchros
            [5800323] = new("Poplar of the White Forest", Matchup.WhiteForest, ThreatRole.Extender, 6), // Synchro Summons on our turn
            [46174776] = new("Azamina Moa Regina", Matchup.WhiteForest, ThreatRole.BoardThreat, 9), // quick: destroys up to 2 cards
            [9785661] = new("Azamina Sol Erysichthon", Matchup.WhiteForest, ThreatRole.BoardThreat, 8), // sends 1 card to the GY; recurs Azamina / Sinful Spoils
            [85065943] = new("Saint Azamina", Matchup.WhiteForest, ThreatRole.BoardThreat, 9), // untargetable, reflects battle damage, quick SS of an Azamina
            [17749468] = new("Azamina", Matchup.WhiteForest, ThreatRole.BoardThreat, 9), // 4000 ATK, not destroyed by effects, shrinks our monsters
            [72270339] = new("Diabellstar the Black Witch", Matchup.Unknown, ThreatRole.EngineAccess, 7), // Sets a Sinful Spoils from the Deck
            [23151193] = new("Diabellstar Vengeance", Matchup.Unknown, ThreatRole.BoardThreat, 7), // quick: destroys 1 card
            [53765052] = new("Diabellze the Original Sinkeeper", Matchup.Unknown, ThreatRole.Protection, 9), // we must Set Spells/Traps first; destroys when one is Set
            [64998567] = new("Curse of Diabell", Matchup.Unknown, ThreatRole.BoardThreat, 8), // destroys our face-up cards
            [35480699] = new("Book of Eclipse", Matchup.Unknown, ThreatRole.BoardThreat, 6),
            [53329234] = new("Sinful Spoils of Slumber - Morrian", Matchup.Unknown, ThreatRole.BoardThreat, 5),
            [42566602] = new("Coral Dragon", Matchup.Unknown, ThreatRole.BoardThreat, 6),
            [64880894] = new("Stardust Charge Warrior", Matchup.Unknown, ThreatRole.BoardThreat, 5),
            [82044279] = new("Clear Wing Synchro Dragon", Matchup.Unknown, ThreatRole.Protection, 8), // negates and destroys Level 5+ monster effects on the field
            [93854893] = new("Dingirsu, the Orcust of the Evening Star", Matchup.Unknown, ThreatRole.BoardThreat, 8), // sends 1 card to the GY
            // Generic Extra Deck of the Lunalight Genesys list.
            [73580471] = new("Black Rose Dragon", Matchup.Unknown, ThreatRole.BoardThreat, 9),             // Synchro Summoned: destroy every card on the field
            [33698022] = new("Black Rose Moonlight Dragon", Matchup.Unknown, ThreatRole.BoardThreat, 7),   // bounces our Special Summoned monster
            [22850702] = new("Chaos Angel", Matchup.Unknown, ThreatRole.BoardThreat, 7),
            [29301450] = new("S:P Little Knight", Matchup.Unknown, ThreatRole.BoardThreat, 7),
            [44508094] = new("Stardust Dragon", Matchup.Unknown, ThreatRole.Protection, 7),
            [5041348] = new("Draco Berserker of the Tenyi", Matchup.Unknown, ThreatRole.BoardThreat, 6),
            [60465049] = new("Psychic End Punisher", Matchup.Unknown, ThreatRole.BoardThreat, 7),
            [71607202] = new("Muckraker From the Underworld", Matchup.Unknown, ThreatRole.Extender, 4),
            [72444406] = new("Enigmaster Packbit", Matchup.Unknown, ThreatRole.BoardThreat, 6),
            [43202238] = new("Yazi, Evil of the Yang Zing", Matchup.Unknown, ThreatRole.BoardThreat, 6),
            [93039339] = new("Super Starslayer TY-PHON - Sky Crisis", Matchup.Unknown, ThreatRole.BoardThreat, 6),
        };

        /// <summary>
        /// Opponent monsters that cannot be targeted or destroyed by our effects while their controller has a Set
        /// card (Lady Labrynth of the Silver Castle).
        /// </summary>
        public static readonly HashSet<int> ProtectedWhileTheyHaveASet = new() { 81497285 };

        /// <summary>
        /// Our effects cannot target this opponent card: the Lunalight Dancers always, Lady Labrynth while her
        /// controller has a Set card. Every bot's targeting goes through this so the rules stay the same.
        /// </summary>
        public static bool Untargetable(int cardId, bool theyHaveASet) =>
            cardId == WhiteForestRules.SaintAzamina || LunalightUntargetable.Contains(cardId) || theyHaveASet && ProtectedWhileTheyHaveASet.Contains(cardId);

        /// <summary>Our card effects cannot destroy this opponent card (same sources as <see cref="Untargetable"/>, plus both Utopic Futures: Utopic Future detaches a material instead).</summary>
        public static bool IndestructibleByEffects(int cardId, bool theyHaveASet) =>
            LunalightIndestructibleByEffects.Contains(cardId) || cardId is LunalightRules.UtopicFuture or LunalightRules.UtopicDracoFuture || theyHaveASet && ProtectedWhileTheyHaveASet.Contains(cardId);

        /// <summary>Same rule with the protections that depend on their field (<see cref="WhiteForestRules"/>).</summary>
        public static bool IndestructibleByEffects(OmegaBotWrapper.Struct.DynamicCard card, IReadOnlyCollection<OmegaBotWrapper.Struct.DynamicCard> oppMonsters, IEnumerable<OmegaBotWrapper.Struct.DynamicCard> oppSpells) =>
            IndestructibleByEffects(card.ID, HasASet(oppMonsters, oppSpells)) || WhiteForestRules.IndestructibleByEffects(card, oppMonsters);

        /// <summary>The opponent controls a Set card (a face-down Spell/Trap in the Main zones or a face-down monster).</summary>
        public static bool HasASet(IEnumerable<OmegaBotWrapper.Struct.DynamicCard> oppMonsters, IEnumerable<OmegaBotWrapper.Struct.DynamicCard> oppSpells) =>
            oppSpells.Any(card => card.IsFacedown() && card.CurrentCoordinates.Sequence < 5) || oppMonsters.Any(card => card.IsFacedown());

        /// <summary>Their Set Traps that become a Tuner and Synchro Summon at once: a monster we give them is material.</summary>
        public static readonly HashSet<int> SetTrapSynchroTuners = new() { 91444835, 64455720, 37839434 };

        /// <summary>Main-deck Exosister monsters: while one is face-up, moving a card out of a GY lets it Xyz Summon at instant speed.</summary>
        public static readonly HashSet<int> ExosisterMainMonsters = new() { 16474916, 43863925, 79858629, 5352328, 37343995 };

        public static readonly HashSet<int> ExosisterXyz = new() { 41524885, 5530780, 77675029, 78135071, 42741437, 59242457 };

        /// <summary>Lunalight monsters that cannot be destroyed by our card effects.</summary>
        public static readonly HashSet<int> LunalightIndestructibleByEffects = new() { 24550676, 97165977, 54701958 };

        /// <summary>Lunalight monsters that cannot be targeted by our card effects.</summary>
        public static readonly HashSet<int> LunalightUntargetable = new() { 24550676, 88753594, 54701958 };

        /// <summary>Opponent cards that interrupt our search effects for the rest of the turn.</summary>
        public static readonly HashSet<int> SearchLocks = new() { 94145021 };

        /// <summary>Opponent cards that punish every Special Summon we make (cap the combo length).</summary>
        public static readonly HashSet<int> SummonPunishers = new() { 23434538, 84192580, 42141493, 87126721 };

        /// <summary>What each known interruption hits (see <see cref="InterruptionKind"/>).</summary>
        private static readonly Dictionary<int, InterruptionKind> Kinds = new()
        {
            [14558127] = InterruptionKind.DeckAccess,       // Ash Blossom & Joyous Spring
            [65681983] = InterruptionKind.DeckAccess,       // Crossout Designator
            [10045474] = InterruptionKind.MonsterEffect,    // Infinite Impermanence
            [97268402] = InterruptionKind.MonsterEffect,    // Effect Veiler
            [25789292] = InterruptionKind.MonsterEffect,    // Forbidden Chalice (Set)
            [52038441] = InterruptionKind.MonsterEffect,    // Ghost Mourner & Moonlit Chill
            [59438930] = InterruptionKind.FieldActivation,  // Ghost Ogre & Snow Rabbit
            [94145021] = InterruptionKind.SearchLock,       // Droll & Lock Bird
            [23434538] = InterruptionKind.SummonDraw,       // Maxx "C"
            [42141493] = InterruptionKind.SummonDraw,       // Mulcharmy Fuwalos
            [84192580] = InterruptionKind.SummonDraw,       // Mulcharmy Purulia
            [87126721] = InterruptionKind.SummonDraw,       // Mulcharmy Meowls
            [27204311] = InterruptionKind.SummonCount,      // Nibiru, the Primal Being
            [67750322] = InterruptionKind.GyEffect,         // Skull Meister
            [73642296] = InterruptionKind.GyEffect,         // Ghost Belle & Haunted Mansion
            [24508238] = InterruptionKind.GyEffect,         // D.D. Crow
            [91800273] = InterruptionKind.GyEffect,         // Dimension Shifter
            [6637331] = InterruptionKind.GyEffect,          // Bystial Druiswurm
            [33854624] = InterruptionKind.GyEffect,         // Bystial Magnamhut
            [37839434] = InterruptionKind.SpellTrapNegate,  // Ashtra's Domain
        };

        /// <summary>What this card interrupts in our line (None for cards that are not interruptions).</summary>
        public static InterruptionKind KindOf(int cardId) => Kinds.GetValueOrDefault(cardId);

        public static bool TryGet(int cardId, out CardKnowledge knowledge) => Cards.TryGetValue(cardId, out knowledge);

        public static Matchup ArchetypeOf(int cardId) => Cards.TryGetValue(cardId, out var info) ? info.Archetype : Matchup.Unknown;

        public static string NameOf(int cardId)
        {
            if (cardId <= 0)
                return "unknown card";
            if (Cards.TryGetValue(cardId, out var info))
                return info.Name;
            return OwnNames.TryGetValue(cardId, out var name) ? name : $"#{cardId}";
        }

        // Names of our own cards for the log; each bot registers its list (see RegisterNames).
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, string> OwnNames = new();

        /// <summary>Adds names of a bot's own cards so <see cref="NameOf"/> can print them.</summary>
        public static void RegisterNames(IEnumerable<KeyValuePair<int, string>> names)
        {
            foreach (var pair in names)
                OwnNames.TryAdd(pair.Key, pair.Value);
        }
    }
}
