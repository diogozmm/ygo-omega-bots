# YGO Omega Duel Bots

[Português (Brasil)](README.pt-BR.md)

Play against custom bots in local YGO Omega rooms. Pick a deck in the browser dashboard and connect the bot to an **AI_Custom** slot. The project includes ready-to-play decklists.

- [Install from a release](#install-from-a-release)
- [Start a duel](#start-a-duel)
- [Request a new bot](#request-a-new-bot)
- [Manage decklists](#manage-decklists)
- [Run from source](#run-from-source)
- [Troubleshooting](#troubleshooting)

## Install from a release

Install and update the desktop version of YGO Omega. Run the game once to finish its initial update. Then download the ZIP for your platform from **Assets** on the latest bot release. Each ZIP includes the .NET 10 runtime, so you can run it with the game and a web browser. [YGO Omega downloads](https://github.com/duelists-unite/omega-releases/releases/latest) · [Latest bot release](https://github.com/diogozmm/ygo-omega-bots/releases/latest)

| Platform | ZIP |
| --- | --- |
| Windows x64 (Intel or AMD) | `ygo-omega-bots-win-x64.zip` |
| macOS Apple Silicon (M-series) | `ygo-omega-bots-osx-arm64.zip` |
| macOS Intel | `ygo-omega-bots-osx-x64.zip` |
| Linux x64 (Intel or AMD, glibc distribution) | `ygo-omega-bots-linux-x64.zip` |

Check **Settings → System → About** on Windows or **About This Mac** on macOS to identify your architecture. On Linux, `uname -m` should show `x86_64`. Linux also requires the .NET system libraries for your distribution and the graphics drivers required by YGO Omega. [Linux .NET requirements](https://learn.microsoft.com/dotnet/core/install/linux) · [YGO Omega installation guide](https://www.duelistsunite.org/wiki/omega-install-guide)

1. Extract the entire ZIP. Open a terminal in the extracted folder that contains `OmegaLauncher` and `wwwroot`.
2. On **Windows**, run this in PowerShell.

   ```powershell
   .\OmegaLauncher.exe
   ```

   On **macOS or Linux**, run this in Terminal.

   ```sh
   chmod +x ./OmegaLauncher ./BotTest
   ./OmegaLauncher
   ```

3. Once the terminal shows `Now listening on: http://localhost:58966`, open the dashboard. Keep the terminal running while you play. Press **Ctrl+C** to shut it down. [Open the local dashboard](http://localhost:58966)

The macOS ZIP is distributed without Apple notarization. If macOS blocks the executable, verify that you downloaded it from the official project release and follow Apple's instructions. [Apple's guide to opening an app from an unknown developer](https://support.apple.com/guide/mac-help/open-a-mac-app-from-an-unknown-developer-mh40616/mac)

### Automatic updates

Open **OmegaLauncher** each time you play. It checks the latest stable GitHub release at startup, downloads the ZIP for your platform, and verifies its SHA-256 before installing it. If GitHub is unreachable or the download fails verification, the launcher opens the installed version. An update runs before the dashboard starts. Saved decklists and Genesys point overrides stay in your local user data.

Check the AI version in the dashboard after restarting the launcher to confirm the update. Finish any active duel before closing the dashboard and quitting the launcher. Running BotTest directly skips the update check.

If you have v0.1.0, download and extract the current release once to get the launcher.

## Start a duel

1. Choose a format and deck in the dashboard, then click **Save Selection**.
2. Create a local room in YGO Omega with rules that match the deck. Use the appropriate Genesys rules for Genesys variants.
3. On the **Room Screen**, select **AI_Custom**, then click **Add Bot**. The bot may appear as **KurAI**. Click **Ready up** in Omega.
4. Return to the dashboard and click **Start Duel**. The status changes to **Dueling** when the bot connects. Play the duel in Omega.
5. After the duel, the dashboard shows **Finished**. Click **Request Rematch**, or return to **Room Screen**, add the bot again, and repeat.

Run the game and dashboard on the same computer. The dashboard listens on `localhost:58966` by default and the wrapper connects to the game's local API on `127.0.0.1:19999`.

### Included decks

| Dashboard format | Decks |
| --- | --- |
| Master Duel | Angelechy, Angelechy Genesys, Blitzclique, Blitzclique Genesys, Power Patron, Ars Magna Elfnote, Dark Magician Girls Genesys, Dark Magician, Blue-Eyes, Swordsoul, and Hand Traps |
| Speed Duel | Super Duck, Machine Angel Ascension, and Amazoness |
| Rush Duel | Sevens Road and Custom Rush Deck |

Card effect coverage varies by deck. [Dashboard deck catalog](BotTest/Web/DeckCatalog.cs)

## Reading defensive decisions

During the opponent’s Battle Phase, the five advanced bots estimate damage from the remaining visible attackers. Blitzclique and Blitzclique Genesys can use Breakaway even when the opponent has not started a chain. When returning Emi to the hand, the bot compares damage after the first removal with the outcome if Emi also resolves. It checks the available targets again before choosing the second card.

In a decision log, `[DEFEND]` marks an attempt to reduce damage and `[EVADE]` marks an attempt to move a targeted card out of harm’s way. Each `[DECLINED]` entry records one option skipped at one Omega prompt. The same card can appear several times in a turn.

Angelechy and Angelechy Genesys use `[RISK]` to compare damage from visible monsters with a scenario that adds up to two 1,800 ATK attackers, depending on available zones and hand size. This estimate helps decide whether to set a blocker. `[SEARCH]` explains when a search may give the opponent a draw or become a draw itself. `[REMOVAL]` records a failed banish attempt so another monster can choose a different target.

## Request a new bot

I accept requests for new bots. Open a GitHub issue with the deck or archetype you want to play against and the format you play. If you have a decklist, include a YDKE code, an Omega code, or a link. You can also mention any combos or interactions you'd like the bot to handle. [Request a new bot](https://github.com/diogozmm/ygo-omega-bots/issues/new?template=bot-request.md)

## Manage decklists

1. Select a bot and open **Gerenciar decklists** (Manage decklists).
2. Edit the Main, Extra, or Side Deck, or paste a deck code under **Importar / exportar** (Import / export).
3. Name the list and click **Salvar versão** (Save version), then **Usar no próximo duelo** (Use in the next duel).
4. To restore the default list, select **Original do bot** (Bot original) and activate it. Changes apply when the next duel or rematch starts.

For Genesys lists, **Pontos** (Points) calculates the total across all three deck sections against a 100-point limit. **Atualizar pela Konami** (Refresh from Konami) fetches the official list. Click a card's per-copy points to set a local override and **Restaurar** (Restore) to remove it. Asterisks mark overrides shared across Genesys decks. The dashboard keeps the last successful points table if an update fails. YGO Omega enforces the room's banlist and rules. [Konami Genesys list](https://www.yugioh-card.com/en/genesys/)

The coverage check compares the list with the card IDs declared by the bot, including alternate artwork. Custom decks still use the selected bot's existing rules. For Rush Duel, use Omega card IDs and prefer YDKE to keep the Extra Deck separate.

Deck versions and point overrides are stored in `OmegaBot/Decklists` under the current user's local application data directory. Set the `DeckLibraryPath` environment variable to use another folder.

## Run from source

Install the **.NET 10 SDK** for your platform. The SDK includes ASP.NET Core. The first build needs NuGet access. Download and extract the source using **Code → Download ZIP**, or clone the repository. [SDK download](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)

```sh
git clone https://github.com/diogozmm/ygo-omega-bots.git
cd ygo-omega-bots
```

From the folder containing `OmegaBotWrapper.sln`, run the following in PowerShell on Windows or Terminal on macOS and Linux.

```sh
dotnet run --project BotTest/BotTest.csproj --no-launch-profile -- --urls http://localhost:58966
```

Wait for the listening message, then open the dashboard. [Open the local dashboard](http://localhost:58966)

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| `dotnet` is missing or reports `No SDKs were found` | For source builds, install the .NET 10 SDK for your architecture, reopen your terminal, and run `dotnet --list-sdks`. For a release ZIP, use the bundled executable. |
| Source build fails to restore packages | Check your NuGet connection and run `dotnet restore BotTest/BotTest.csproj` from the repository root. |
| The browser cannot open the dashboard | Check that the terminal is still running and use the HTTP address it prints. If port 58966 is in use, change the port in `--urls` and open the matching address. The game API still uses port 19999. |
| **Connection failed** or **No bot slot is available** | Add a fresh **AI_Custom** slot in a local room. Click **Ready up** before using **Start Duel**. If the game exposes an API port setting, check that it is set to 19999. |
| Omega rejects the deck | Check the room format, banlist, and rules against the active decklist. If you edited the list, try **Original do bot**. |
| The bot makes an unexpected play | Check **Recent Events** in the dashboard. When reporting an issue, include your OS, Omega version, deck variant, and the game state. |

## Development

- `BotTest/` contains the dashboard, decklists, and bot logic.
- `OmegaBotWrapper/` connects to the local Omega API and validates bot responses.
- `Tests/` contains offline regression scenarios. Run one with `dotnet run --project Tests/BlitzcliqueScenarios`.
- `Tools/duel_stats.py` summarizes duel logs and replays with Python 3.10 or later.

See the development notes and the Portuguese README for detailed planner behavior and diagnostics. [Development notes](CLAUDE.md) · [Planner and test details](README.pt-BR.md#planejamento-e-verificação-dos-cinco-bots-avançados)

To build release ZIPs, run `python3 Tools/package_release.py 0.2.0` with the version you plan to tag. Use `--output` for a fresh destination. Upload the four ZIPs to the matching stable GitHub release.

## Credits

This project derives from Duelists Unite's DuelBotWrapper. Kunogi created the Omega custom bot API, BBeretta created bot templates and actions, and WindBot contributed design ideas for bot behavior and control flow. [DuelBotWrapper](https://gitlab.com/duelists-unite/duelbotwrapper) · [WindBot](https://github.com/IceYGO/windbot)
