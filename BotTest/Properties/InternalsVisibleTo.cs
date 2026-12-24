using System.Runtime.CompilerServices;

// Offline planner scenarios (Tests/AngelechyScenarios) read the internal Angelechy planner model.
[assembly: InternalsVisibleTo("AngelechyScenarios")]

// Offline scenarios for the Blitzclique brain (Tests/BlitzcliqueScenarios) read its action profiles.
[assembly: InternalsVisibleTo("BlitzcliqueScenarios")]

// Offline planner scenarios for the Ars Magna Elfnote brain (Tests/ElfnoteScenarios).
[assembly: InternalsVisibleTo("ElfnoteScenarios")]

// Offline scenarios for the Dark Magician Girls Genesys brain (Tests/DarkMagicianGirlsScenarios).
[assembly: InternalsVisibleTo("DarkMagicianGirlsScenarios")]
[assembly: InternalsVisibleTo("PowerPatronScenarios")]
