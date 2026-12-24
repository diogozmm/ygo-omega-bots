# DuelBotWrapper — padrão para bots de YGO Omega

Bots `AI_CUSTOM` para o YGO Omega: o painel `BotTest` (ASP.NET, porta 58966) escolhe um deck e controla o bot pela API local do Omega (`OmegaBotWrapper`). Cada deck tem um "brain" em `BotTest/Game/AI/Bots/<Formato>/<Deck>/`.

## Rodar
- Build: `dotnet build BotTest/BotTest.csproj`
- Painel: `cd BotTest && DOTNET_ROLL_FORWARD=Major dotnet bin/Debug/net9.0/BotTest.dll --urls http://localhost:58966`. Rode-o numa aba de Terminal: processos em segundo plano da sessão podem ser encerrados.
- Cenários offline: `DOTNET_ROLL_FORWARD=Major dotnet run --project Tests/<Deck>Scenarios`

## Checklist de um bot novo (qualidade mínima)
Referências: planejador → `BotTest/Game/AI/Bots/MasterDuel/Angelechy/`; pontuação → `BotTest/Game/AI/Bots/MasterDuel/Blitzclique/`.

1. **Lista e registro**
   - `<Deck>Variant` com as cópias exatas da lista (todo cálculo do Deck lê dali).
   - Entrada em `BotTest/Decks/DeckManager.cs` com o código de exportação exato do Omega, e em `BotTest/Web/DeckCatalog.cs`.
   - Confira o hash com `BotTest.Decks.DeckHash.Decode`. Artes alternativas vêm com outro id (ex.: Ash 14558128 → 14558127); compare pelo original.
   - Formato Genesys: some os pontos pela banlist 100 do DB do Omega (`flagtype 11: flag = id<<16 | pontos`, teto 100). Se passar do teto, pergunte ao usuário antes de mexer na lista.
2. **Observação do oponente** (só informação pública), chamada em todo `BeginDecisionAsync`:
   - `BotTest/Game/AI/Brains/InterruptionTracker.cs`: toda ativação do oponente no nosso turno → log `[INTERRUPTED]` e trava de buscas (`[LOCK]`).
     - Chame `ExpectSearch` antes de mandar uma jogada que busca no Deck.
     - Chame `NoteAddToHandPrompt` num prompt ATOHAND.
     - Chame `ExpectOpponentRemoval` quando nós destruímos ou banimos sets dele.
   - `BotTest/Game/AI/Opponent/OpponentModel.cs`: chance de cada tipo de interrupção que ele ainda tem.
     - Alimente com `Observe(matchup, mão, sets, ids públicos, eventos do tracker)`.
     - Os perfis ficam em `OpponentProfiles.cs`. Recontar pelo backup `Backup/Decks_latest.csv` do Omega quando as listas do usuário mudarem.
   - Cartas novas do oponente: `BotTest/Game/AI/Opponent/OpponentKnowledge.cs` (papel + `InterruptionKind`).
3. **Decisão no nosso turno**
   - **Deck de combo**, onde a ordem muda o resultado: planejador com simulador próprio (DFS sobre um `Sim`, avaliar cada nó como ponto de parada, replanejar a cada prompt).
     - Etiquete os passos com `BotTest/Game/AI/Planning/StepTags.cs` (busca/invocação/envio do Deck, efeito no campo/GY, `Engine`).
     - Implemente `IRobustPlanningAdapter` e escolha a primeira jogada com `RobustLineSelector`.
     - Use `OpponentModel.NotePlay` nas ações executadas. O modelo compara respostas imediatas e guardadas e simula até duas categorias distintas. O adaptador devolve a rota de recuperação para a segunda resposta. Log `[ROBUST]`.
     - Mantenha a escolha robusta abaixo de ~1,5 s: candidatas por primeira jogada e replanejamento com orçamento pequeno.
   - **Deck de jogadas independentes:** pontuação por ação, consultando o `OpponentModel` onde a mão/interrupções dele importam.
     - Dê a cada ação um perfil (`StepTags` + perda se parada + se só é legal agora) e ordene com `BotTest/Game/AI/Planning/RobustScoring.cs`. Ele joga a isca primeiro e, contra Droll, a busca mais valiosa primeiro.
     - Chame `_tracker.ExpectSearch` quando a ação escolhida tiver `DeckSearch`.
     - Referência: `ActionProfile` em `Blitzclique/BlitzcliqueBotBrain.Idle.cs`.
4. **Log de decisões** em `~/Library/Logs/<Deck>/duel-*.log`, com a explicação de cada jogada: `[PLAN]`, `[ROBUST]`, `[PLAY]`, `[STOP]`, `[INTERRUPTED]`, `[RESPOND]`, `[SELECT]`.
5. **Cenários offline** em `Tests/<Deck>Scenarios` (veja `Tests/AngelechyScenarios`):
   - registro e hash;
   - aberturas principais e mão que só chega a uma engine;
   - replanejamento depois de negação;
   - Droll;
   - hand trap provável muda a abertura, e mão vazia não muda;
   - matchup específico.
6. **Teste ao vivo no Omega** antes de dizer que está pronto:
   - Pelo menos um duelo até o fim natural, com interrupções nossas no turno do bot.
   - Procure `MSG_RETRY` em `~/Library/Logs/Duelists Unite/YGO Omega/Player.log`: resposta inválida faz o Omega render o bot.

## Teste ao vivo (passo a passo)
- **Ordem que funciona:**
  1. `POST /api/selection {"format":"MasterDuel","deckId":"<Id>"}`;
  2. no Omega: sala (Room Screen) → dropdown do bot `AI_Custom` → `Add Bot` (o bot aparece como "KurAI") → `Ready up`;
  3. só então `POST /api/duel/start`. Chamado antes de o bot estar na sala, ele falha na hora com "No bot slot is available" (não espera);
  4. `GET /api/state` mostra `Dueling` até o fim e depois `Finished`.
- **Omega:**
  - Para desistir, use a bandeira no canto inferior direito.
  - Para outro duelo, use `Room Screen`, adicione o bot de novo e repita os passos 2 e 3.
- **Listas do usuário:** as mais recentes ficam em `Files/Exports/Decks-*.csv` do Omega; `Files/Backup/Decks_latest.csv` pode estar dias atrasado.
- **Controle:** o Omega ignora cliques em segundo plano, então é preciso controle de tela cheia. Libere ao terminar.

## Quirks da API do Omega (já tratados no wrapper; não regredir)
- **Entradas de ativação velhas:** o Omega às vezes anexa a uma carta entradas velhas ou de outra carta. `BotResponseValidator.SanitizeIdleCmd` remove essas entradas e recusa índices não oferecidos.
- **Atacantes velhos:** depois de um ataque, o `BattleCmd` pode repetir o monstro que já atacou (mesmo id, zona e ATK, `Attacked=false`) com o índice de outro atacante. `BotResponseValidator.RepairStaleAttackers` reescreve a entrada com o atacante que sumiu da lista e mantém o índice.
- **`SelectUnselectCard`:** aceita UM índice por prompt.
- **Rótulos velhos em prompt do Deck:** quando um efeito pede uma segunda carta do Deck (Curtain, Bond), o Omega pode repetir as cartas de um prompt anterior; o índice respondido vale para a lista legal (Traps, Spells, monstros; id decrescente). `DeckPromptOrder.Repair` corrige; hoje só o bot de DMG usa.
- **Zonas:** a escolha de zona (`SelectPlace`/`SelectDisfield`) é ignorada; o Omega coloca do centro para fora (2,1,3,0,4).
- **Dicas trocadas:** alguns alvos chegam com a dica FACEUP em vez de TARGET (ex.: Snake-Eyes Doomed Dragon).
- **Cartas viradas:** cartas face-down do oponente vêm com id 0 no resumo do campo; sonde a zona.
- **Negação:** monstro negado por Impermanence pode não vir marcado como `Disabled`; rastreie o alvo do negador.
- **`LastChainPlayer`:** não serve como prova de ativação do oponente; aponta para ele também quando ele resolve uma carta NOSSA que está no campo dele.
