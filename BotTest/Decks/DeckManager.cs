#pragma warning disable CS8618
namespace BotTest.Decks
{
    /// <summary>
    /// Represents a deck option with an ID and name.
    /// </summary>
    public class DeckOption
    {
        public object Id { get; set; }
        public string Name { get; set; }
    }

    /// <summary>
    /// Enum to identify available Master Duel decks.
    /// </summary>
    public enum MasterDuelDeck
    {
        BlueEyes,
        DarkMagician,
        SwordSoul,
        HandTraps,
        Blitzclique,
        Angelechy,
        AngelechyGenesys,
        BlitzcliqueGenesys,
        PowerPatron,
        ArsMagnaElfnote,
        DarkMagicianGirlsGenesys
    }

    /// <summary>
    /// Enum to identify available Speed Duel decks.
    /// </summary>
    public enum SpeedDuelDeck
    {
        SuperDuck,
        MachineAngelAscension,
        Amazoness
    }

    /// <summary>
    /// Enum to identify available Speed Duel decks.
    /// </summary>
    public enum RushDuelDeck
    {
        SevensRoad,
        CustomRushDeck
    }

    /// <summary>
    /// Manages deck names and hashes, providing access to deck data and options.
    /// </summary>
    public static class DeckManager
    {
        private static readonly Dictionary<MasterDuelDeck, (string DeckName, string DeckHash)> _decks = new()
        {
            {
                MasterDuelDeck.BlueEyes,
                (
                    DeckName: "Blue-Eyes",
                    DeckHash: "s+FfvDKcFYb173OzwHDU1fOMIHyz9xKj+55aBhg2vCPICMPJglws72NnsMIw4/qTLDC8eM9EVhju4ilh3FrGx5jeZ8uSlLWZOTbzHhMM/+2cw7pe+R4DDAd972KGYVP2ZiYY3mR0hhWGG+fGMd+du47hWZ0Cw3bhX4x7xaxZvwidYvDo2Mzwb8JFlrNO4aymFyYwM8U0MU3bVcy42MCH4ZTUfsZbyq+ZXdaysMLwwSJDOL4uNZ8RhpU8ZjLA8BzJx3AMCiMA"
                )
            },
            {
                MasterDuelDeck.DarkMagician,
                (
                    DeckName: "Dark Magician",
                    DeckHash: "M2Pg6L/AlCiRw/AwzIVp1wVGlhU/LzEKqaiygMQnWrEyXNjkyAhiz3Y/zrxhEyPDui9nmDKmngfTETNzmUD6uC48A8vnWUszsMj2MIPYvzYKsTjHpbLc3fSYESQP0vN6QiMrSD2I/eaHHgPIXpDc4ycVDLFnXzDA1IPsAcmB7Nixby5T0EtB1msT/jGtEnRkCv0SwfCQ9T7rTqA4iG95KoHlMZAPYlfNrWE6b17H8gjIB+kFAA=="
                )
            },
            {
                MasterDuelDeck.SwordSoul,
                (
                    DeckName: "SwordSoul",
                    DeckHash: "M2ewnRXLrM0Tx+y54yHzEn8DVhje1JXKCMIr+iaxwjBIHQgvNjJkhOGcDG9mGF6vfI8BhivP3GQFYXteKSYYBtkFwk48M1hB9oFwTnMnIwwrecxkgGEmrUdgfLcmhSlMl481ueUQGHcsV2KszJrAcOSNDwPDUgUWEI5m+seyz2wy0/b9SSxbjD8wgrDphQlg/wAA"
                )
            },
            {
                MasterDuelDeck.HandTraps,
                (
                    DeckName: "HandTraps",
                    DeckHash: "s2Fer3yPAYaVPGbC8XWp+Yww/LdzDisMbzI6A8dyLgFMft9LGWE4v+w9AwxfPFTB+s5tAwsMGy2qZQDhtY+4mGD4gpwRKwh7f0pnguGXZ06wwrDFxmQWGNbklmKG4aDvXXC8wX0THD+MmAvHpuzNTDAcMfkok7B7KgOIvlR8jRWGQX4GAA=="
                )
            },
            {
                MasterDuelDeck.Blitzclique,
                (
                    // Exact YGO Omega export code (TCG list, banlist TCG 19.10.2026). Do not edit.
                    DeckName: "Blitzclique",
                    DeckHash: "M+dPnRPLCMOn/jcxw7DeHwlWGM5v3sqgdJ+dFYY3KN9jgOGg713MMPy3cw5r/AQ7JhhOCrrIDMMP57AxWAS+Z4LhYytvsSh5zGSA4ZdnTrDCsHfwJGYQ/vArjfFFyEsGWS4TBo+OzQx1nc7MHid3s5wpmMR6VPEBy3TFFNbXq7pZN3rOY93ld5NV0OQS6y3l18ynpPYzTvo1heFpYCEjDJuyNzPBsMtaFlYYlnO6xwLDcyQfM8AwKDwA"
                )
            },
            {
                MasterDuelDeck.BlitzcliqueGenesys,
                (
                    // Exact YGO Omega export code. Genesys list (Omega banlist "Genesys", 100-point cap: exactly 100
                    // with Side, 88 Main + Extra): 40 Main / 3 Extra (Toxic Boxfish) / 15 Side. Do not edit.
                    DeckName: "Blitzclique Genesys",
                    DeckHash: "0+bPb97KAMJK99lZYfjU/yZmEE6dE8sIw3p/JFhB+Nn7CgYY7uctYwj63sUMwptOcrKA8Jt+RgYYjp9gxwTCSUEXmWH44Rw2BhB+rH+DkctoPcN79UA4zmnuZARh7+BJzCD84Vca466HL5lgGGaPq8omOL4wbQYDDJe4azO2qNYxwPAcycdwDPIjAA=="
                )
            },
            {
                MasterDuelDeck.Angelechy,
                (
                    // Exact YGO Omega export code (TCG list, banlist TCG 19.10.2026). Do not edit.
                    DeckName: "Angelechy",
                    DeckHash: "M+dfr3yPAYY1uaWYYTjoexcc/+2cw7rJ6AwcC4TxM8JwQPpxBhhOtlNnhWFPq1bmP4xHGPq/s7BqqCkywXBkdTLLyzMnWGHY+1M6EwzLBp9lgeH906yYdec+ZNqo0A7GRxUfsIBwhft/pt/tWqxzeHcygvB2O19mEO5bE8PI+OAzg8ytQ8xxR24xrrWOZZn+4RUDDK99xMUEw/utrjKAsCl7MxMM/7ojwljy9DUYg+wFhQcA"
                )
            },
            {
                MasterDuelDeck.AngelechyGenesys,
                (
                    // Genesys list (Omega banlist "Genesys", 100-point cap: 97 points with Side, 94 Main + Extra).
                    // Built from the user's ydke export: 41 Main / 15 Extra / 15 Side, raw-deflate of
                    // [main+extra count, side count, ids (main, extra, side), cover card]. Do not edit by hand.
                    DeckName: "Angelechy Genesys",
                    DeckHash: "s+BvmTiXBYa7lC+wBn3vYobhTSc5WWA43TEHjo1s3jBpqCmCccK2F3AsEMbPCMPJduqsMOxp1cockH6cAYb3T7NihmHduQ+ZYPjlmROsMDxH8jEDDKtJljGvtY5luXlLkyHuyC1GmVuHmBkffGY4qviABYS32/kyg/BGhXYmEJ7Du5MRhH+3a7FeKr4Gx64qm1hgWHnjJ2YYblGtY4BhryRHJhgGhQkA"
                )
            },
            {
                MasterDuelDeck.PowerPatron,
                (
                    // Exact YGO Omega export code from the user (40 Main / 15 Extra / 15 Side, cover Artmage Graflare). Do not edit.
                    DeckName: "Power Patron Ars Magna Artmage",
                    DeckHash: "M+dv/LaQuUSQn+nM7GxG4cnGLCC8az4XIwzvzZ7LtHzZHIaC6RdYQVhqWRbr/kJNphb5T6x3V25nNmVvZoLhDcr3GGA46HsXMwz/7ZzDyhVewvJOTpCh4qoFU46KAZP21udM+hPbGQWjJ8CxksdMBhiOT89gnZS4kunmqSIWMD47j9FkqyHzVh9tlnNMZ5kVdW8yGh5+w/zRq5E1PDGF+ZVDFMPVCU8ZeZjsGHRnBTKektrPeCH6CQMMbzrJyQLDLmtZWGF4wRQWpt8sFUy6cx/Cce7MkyygcAEA"
                )
            },
            {
                MasterDuelDeck.ArsMagnaElfnote,
                (
                    // Built from the user's ydke export (2026-11-15): 41 Main / 15 Extra / 15 Side, cover Elfnote Lucina.
                    // Raw-deflate of [main+extra count, side count, ids (main, extra, side), cover]. Ash runs the alt-art id 14558128.
                    // Omega's own backup ("Ars Magna Elfnote" in Decks_latest.csv) is an older version of this list. Do not edit by hand.
                    DeckName: "Ars Magna Elfnote",
                    DeckHash: "s+CPrDnPAMOnChKYYZjnmTwr49U9DDBcMP0CKwhLLcti3V+oyQTCLfKfWO+u3M4sPNmYZfmyOQym7M1MMHxdaj4jCG9QvscAw0Hfu5hh+G/nHFau8BKWHBUDpoqrFmCsP7GdUcljJgMIz5F8DMYVC/IZha6GMCTXtDLNnD+LeV2qEatgjD1TZNAthplKzxktud8zNC0UZ7ozo4bh5tl5jFcnPGXkYbJjWClVx3BKaj8jyG0gN246yckCwy5rWVhhGOTGt8s1GWAYZvd2O19mUJgAAA=="
                )
            },
            {
                MasterDuelDeck.DarkMagicianGirlsGenesys,
                (
                    // Built from the user's ydke export (2026-11-17): 40 Main / 9 Extra / 5 Side, cover Dark Magician Girl.
                    // Genesys (Omega banlist 100): exactly 100 points (Souls 2x15, Kuriboh - Multiply! 10, Curtain 2x30). Do not edit by hand.
                    DeckName: "Dark Magician Girls Genesys",
                    DeckHash: "M2R133MRjB+GuTDB8LovZ+B4coU7Kwjf3fSYEYQvRD9h8Dv9hgWE2ZZzM4Hw/mu5DCB8vCWCGYQFptkwgrBM2jcmEBb8WgbGSZHzmEF4wyZGBhDm6L/ApFOxhWHv8nxGEOYxLGEAyQeKO7GA8OMnFQzXJvxjguH+SA5WGJ43bQaDOucBVhD+56/MAMIgM0HmgTDIHwA="
                )
            }
        };

        private static readonly Dictionary<SpeedDuelDeck, (string DeckName, string DeckHash)> _SDdecks = new()
        {
            {
                SpeedDuelDeck.SuperDuck,
                (
                    DeckName: "Super Duck",
                    DeckHash: "k2UrsbZkv3n/IqNv3AGG901iDPwskxlBGCTm93YHKwyfiuEB453hP5l7NziypLn/ZgSpB6lb8F+Vpf//EgYQNtHfxgwyC4S7p4sz3NnQzQLCc67HMhRaazKZFMaDzQDpB9lzePJNMAbpA9kDAA=="
                )
            },
            {
                SpeedDuelDeck.MachineAngelAscension,
                (
                    DeckName: "Machine Angel Ascension",
                    DeckHash: "k2IrsLZkLxBNZQRhKe18ZhDeuL+MFYT7mmexwLBSgjkDDM8P8QPjL7XRrDD8Xj2Q4a9XEhMIP+Sax9g9XZzhzoZulqMJcxhMCuNZD0++ySh6ZgMTDMtqJzODMMh+AA=="
                )
            }
            ,
            {
                SpeedDuelDeck.Amazoness,
                (
                    DeckName: "Amazoness",
                    DeckHash: "k2F7rx7IsGz2F0YQblGtY1iT9hmOG35wssKwb0sWMwzv2/CDBYbbeG6wgjCb1EcGEP5SG8162tqSvXu6OMOdDd0sc67HMjx/+4PJpDCe1dvmJDPIDhD2+17KCMIbpH4z+8YdANsFAA=="
                )
            }
        };

        private static readonly Dictionary<RushDuelDeck, (string DeckName, string DeckHash)> _RDdecks = new()
        {
            {
                RushDuelDeck.SevensRoad,
                (
                    DeckName: "Sevens Road",
                    DeckHash: "s2KY+0STHYZ1V2jAcaaLJhwbAfkgvJVbC46fbNeA44uPEFj3uBYcb9ytwa65AoEtz0Ow8TJNOL4ENAuGw45D8FluBDYF6oPhjUD+eiS8CQm/0EPgpVYI7H0cgkHqAQ=="
                )
            },
            {
                RushDuelDeck.CustomRushDeck,
                (
                    DeckName: "Custom Rush Deck",
                    DeckHash: "M2S4wKnJHvxOC46fXUBgPwdtOO6cogXHG2IROPAVAq+LReAiYQS+slQbjhW9tOBYe5Y2HGshYXUkbO6BwL+3a8BxTKEWHIP8AAA="
                )
            }
        };

        /// <summary>
        /// Gets the deck name for the specified Master Duel deck ID.
        /// </summary>
        /// <param name="deckId">The deck ID.</param>
        /// <returns>The deck name.</returns>
        /// <exception cref="KeyNotFoundException">Thrown if the deck ID is not found.</exception>
        public static string GetDeckName(MasterDuelDeck deckId)
        {
            return _decks[deckId].DeckName;
        }

        /// <summary>
        /// Gets the deck hash for the specified Master Duel deck ID.
        /// </summary>
        /// <param name="deckId">The deck ID.</param>
        /// <returns>The deck hash.</returns>
        /// <exception cref="KeyNotFoundException">Thrown if the deck ID is not found.</exception>
        public static string GetDeckHash(MasterDuelDeck deckId)
        {
            return _decks[deckId].DeckHash;
        }

        /// <summary>
        /// Gets a list of available Master Duel deck options for selection.
        /// </summary>
        /// <returns>A list of DeckOption objects containing DeckId and DeckName.</returns>
        public static IEnumerable<DeckOption> GetMasterDuelDeckOptions()
        {
            return _decks.Select(d => new DeckOption { Id = d.Key, Name = d.Value.DeckName });
        }

        /// <summary>
        /// Gets the deck name for the specified Speed Duel deck ID.
        /// </summary>
        /// <param name="deckId">The deck ID.</param>
        /// <returns>The deck name.</returns>
        /// <exception cref="KeyNotFoundException">Thrown if the deck ID is not found.</exception>
        public static string GetDeckName(SpeedDuelDeck deckId)
        {
            return _SDdecks[deckId].DeckName;
        }

        /// <summary>
        /// Gets the deck hash for the specified Speed Duel deck ID.
        /// </summary>
        /// <param name="deckId">The deck ID.</param>
        /// <returns>The deck hash.</returns>
        /// <exception cref="KeyNotFoundException">Thrown if the deck ID is not found.</exception>
        public static string GetDeckHash(SpeedDuelDeck deckId)
        {
            return _SDdecks[deckId].DeckHash;
        }

        /// <summary>
        /// Gets a list of available Speed Duel deck options for selection.
        /// </summary>
        /// <returns>A list of DeckOption objects containing DeckId and DeckName.</returns>
        public static IEnumerable<DeckOption> GetSpeedDuelDeckOptions()
        {
            return _SDdecks.Select(d => new DeckOption { Id = d.Key, Name = d.Value.DeckName });
        }

        /// <summary>
        /// Gets the deck name for the specified Rush Duel deck ID.
        /// </summary>
        /// <param name="deckId">The deck ID.</param>
        /// <returns>The deck name.</returns>
        /// <exception cref="KeyNotFoundException">Thrown if the deck ID is not found.</exception>
        public static string GetDeckName(RushDuelDeck deckId)
        {
            return _RDdecks[deckId].DeckName;
        }

        /// <summary>
        /// Gets the deck hash for the specified Rush Duel deck ID.
        /// </summary>
        /// <param name="deckId">The deck ID.</param>
        /// <returns>The deck hash.</returns>
        /// <exception cref="KeyNotFoundException">Thrown if the deck ID is not found.</exception>
        public static string GetDeckHash(RushDuelDeck deckId)
        {
            return _RDdecks[deckId].DeckHash;
        }

        /// <summary>
        /// Gets a list of available Rush Duel deck options for selection.
        /// </summary>
        /// <returns>A list of DeckOption objects containing DeckId and DeckName.</returns>
        public static IEnumerable<DeckOption> GetRushDuelDeckOptions()
        {
            return _RDdecks.Select(d => new DeckOption { Id = d.Key, Name = d.Value.DeckName });
        }
    }
}
