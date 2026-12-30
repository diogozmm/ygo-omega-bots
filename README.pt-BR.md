# Bots de duelo para YGO Omega

[English](README.md)

Jogue contra bots personalizados em salas locais do YGO Omega. Abra o painel no navegador, selecione um deck e conecte o bot à vaga **AI_Custom** da sala. Os decks padrão já vêm com o projeto.

- [Instalar pela release](#instalar-pela-release)
- [Requisitos para compilar](#requisitos-para-compilar)
- [Rodar a partir do código](#rodar-a-partir-do-código)
- [Começar um duelo](#começar-um-duelo)
- [Pedir um novo bot](#pedir-um-novo-bot)
- [Gerenciador de decklists](#gerenciador-de-decklists)
- [Solução de problemas](#solução-de-problemas)

## Instalar pela release

Instale e atualize o [YGO Omega desktop](https://github.com/duelists-unite/omega-releases/releases/latest). Depois, abra as [releases dos bots](https://github.com/diogozmm/ygo-omega-bots/releases/latest) e baixe o ZIP da sua plataforma na seção **Assets**. Cada pacote inclui o runtime do .NET 10. Para jogar, você só precisa do Omega, do ZIP dos bots e de um navegador.

| Sistema | ZIP |
| --- | --- |
| Windows 64 bits (Intel ou AMD) | `ygo-omega-bots-win-x64.zip` |
| macOS com Apple Silicon (chips M) | `ygo-omega-bots-osx-arm64.zip` |
| macOS com processador Intel | `ygo-omega-bots-osx-x64.zip` |
| Linux 64 bits (Intel ou AMD, distribuição com glibc) | `ygo-omega-bots-linux-x64.zip` |

No Windows, confirme a arquitetura em **Configurações → Sistema → Sobre**. No Mac, veja **Sobre Este Mac**. No Linux, `uname -m` deve mostrar `x86_64`. As bibliotecas de sistema do .NET e os requisitos gráficos do Omega continuam valendo. [Requisitos do .NET no Linux](https://learn.microsoft.com/dotnet/core/install/linux) · [Instalação do Omega](https://www.duelistsunite.org/wiki/omega-install-guide)

1. Extraia o ZIP inteiro. Abra um terminal na pasta extraída, ao lado de `wwwroot` e de `OmegaLauncher`.
2. No Windows, rode no PowerShell:

   ```powershell
   .\OmegaLauncher.exe
   ```

   No macOS ou Linux, rode no Terminal:

   ```sh
   chmod +x ./OmegaLauncher ./BotTest
   ./OmegaLauncher
   ```

3. Quando o terminal mostrar `Now listening on: http://localhost:58966`, abra o [painel local](http://localhost:58966) e siga [Começar um duelo](#começar-um-duelo). Mantenha o terminal aberto enquanto joga. Pressione **Ctrl+C** para encerrar.

O ZIP do macOS não é notarizado. Se o macOS bloquear a abertura, confirme a origem do ZIP e consulte as [instruções da Apple para abrir um app de desenvolvedor não identificado](https://support.apple.com/guide/mac-help/open-a-mac-app-from-an-unknown-developer-mh40616/mac).

### Atualizações automáticas

Abra o **OmegaLauncher** sempre que for jogar. Ele consulta a última release estável no GitHub, baixa o ZIP da sua plataforma e confere o SHA-256 antes de instalar. Se o GitHub estiver indisponível ou o download falhar na verificação, o launcher abre a versão instalada. A atualização ocorre antes de abrir o painel. Decklists salvas e ajustes de pontos Genesys ficam na pasta de dados do usuário.

Para confirmar a atualização, confira a versão da IA no painel depois de reabrir o launcher. Se houver um duelo em andamento, termine a partida antes de fechar o painel e encerrar o launcher. Abrir o BotTest diretamente pula a consulta de atualizações.

Se você usa a v0.1.0, baixe e extraia a release atual uma vez para obter o launcher.

## Requisitos para compilar

- **YGO Omega desktop** instalado e atualizado. Abra o jogo pelo menos uma vez para concluir a atualização. [Downloads oficiais](https://github.com/duelists-unite/omega-releases/releases/latest)
- **SDK do .NET 10 LTS** para compilar e rodar a partir do código. O SDK inclui o runtime do ASP.NET Core. [Download do SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
- **Navegador**, terminal e acesso ao NuGet na primeira compilação. O Git é necessário se você baixar por clonagem. O ZIP do código também funciona.
- Rode o Omega e o painel no **mesmo computador**. O painel atende em `http://localhost:58966` e o wrapper usa a API do jogo em `http://127.0.0.1:19999`. Os comandos mantêm o painel acessível somente no próprio computador.

| Sistema | O que instalar |
| --- | --- |
| Windows | YGO Omega para Windows e SDK .NET 10 para a arquitetura do computador. Use o PowerShell. [Instalação do .NET no Windows](https://learn.microsoft.com/dotnet/core/install/windows) |
| macOS | YGO Omega para macOS e SDK .NET 10 Arm64 para Apple Silicon ou x64 para Intel. Use o Terminal. [Instalação do .NET no macOS](https://learn.microsoft.com/dotnet/core/install/macos) |
| Linux | YGO Omega desktop para Linux x64, SDK .NET 10 e as dependências da sua distribuição, como as bibliotecas de sistema do .NET e os drivers gráficos exigidos pelo jogo. Use um terminal da própria sessão Linux. [Instalação do .NET no Linux](https://learn.microsoft.com/dotnet/core/install/linux) · [Instalação do Omega](https://www.duelistsunite.org/wiki/omega-install-guide) |

O procedimento abaixo é para Windows, macOS e Linux desktop. Android e iOS ficam fora deste guia.

## Rodar a partir do código

Na página do repositório no GitHub, escolha **Code → Download ZIP** e extraia o arquivo. Se preferir Git, copie a URL HTTPS no mesmo menu e passe-a ao comando `git clone`. Abra o terminal na pasta que contém `OmegaBotWrapper.sln` e `BotTest/`.

Rode `dotnet --list-sdks` e `dotnet --list-runtimes`. Com o SDK 10 instalado, a saída deve incluir um SDK `10.0.x` e os runtimes `Microsoft.AspNetCore.App 10.0.x` e `Microsoft.NETCore.App 10.0.x`.

### Windows (PowerShell)

```powershell
dotnet run --project BotTest/BotTest.csproj --no-launch-profile -- --urls http://localhost:58966
```

### macOS e Linux (Terminal)

```sh
dotnet run --project BotTest/BotTest.csproj --no-launch-profile -- --urls http://localhost:58966
```

Quando aparecer `Now listening on: http://localhost:58966`, abra o [painel local](http://localhost:58966). Mantenha o terminal aberto durante o duelo. Para encerrar o painel, pressione **Ctrl+C** no terminal.

## Começar um duelo

1. No painel, escolha o formato e o deck. Clique em **Save Selection**.
2. No YGO Omega, crie uma sala local com regras compatíveis com o deck. Para variantes Genesys, use as regras Genesys correspondentes.
3. Na tela da sala (**Room Screen**), selecione **AI_Custom** na lista de bots e clique em **Add Bot**. A vaga pode aparecer como **KurAI**. Clique em **Ready up** no Omega.
4. Volte ao painel e clique em **Start Duel**. A conexão bem-sucedida aparece como **Dueling** no painel. Jogue a partida no Omega.
5. Após o duelo, o painel mostra **Finished**. Use **Request Rematch** ou volte para **Room Screen**, adicione o bot novamente e repita o processo.

O guia da comunidade usa outra versão do painel. Os nomes dos botões deste README correspondem a este projeto. [Guia de bots personalizados da Duelists Unite](https://forum.duelistsunite.org/t/guide-to-creating-new-bots-for-ygo-omega/22573)

### Decks incluídos

| Formato no painel | Decks |
| --- | --- |
| Master Duel | Angelechy, Angelechy Genesys, Blitzclique, Blitzclique Genesys, Power Patron, Ars Magna Elfnote, Dark Magician Girls Genesys, Dark Magician, Blue-Eyes, Swordsoul e Hand Traps |
| Speed Duel | Super Duck, Machine Angel Ascension e Amazoness |
| Rush Duel | Sevens Road e Custom Rush Deck |

A cobertura de efeitos varia por deck. O catálogo do painel é definido em [DeckCatalog.cs](BotTest/Web/DeckCatalog.cs).

## Pedir um novo bot

Aceito pedidos de novos bots. Abra uma issue no GitHub e diga qual deck ou arquétipo você quer enfrentar e em qual formato. Se tiver uma decklist, inclua o código YDKE, o código Omega ou um link. Você também pode indicar combos ou interações que gostaria de ver. [Abrir um pedido de bot](https://github.com/diogozmm/ygo-omega-bots/issues/new?template=bot-request.md)

## Gerenciador de decklists

No [painel local](http://localhost:58966), escolha o bot e abra **Gerenciar decklists**.
Edite Main, Extra e Side ou cole um código em **Importar / exportar**. Dê um nome à lista,
clique em **Salvar versão** e depois em **Usar no próximo duelo**. Para voltar atrás, selecione
uma versão anterior ou **Original do bot** e ative-a. A versão usada em um duelo fica definida
no momento da partida ou revanche. Uma edição posterior não altera essa partida.

A aba **Pontos** consulta a [lista Genesys da Konami](https://www.yugioh-card.com/en/genesys/)
ao clicar em **Atualizar pela Konami**. O cálculo usa as três seções e o teto de 100.
Clique nos pontos por cópia para ajustar divergências do Omega. O asterisco marca valores locais,
compartilhados pelos decks Genesys. **Restaurar** remove o ajuste. O painel mantém a última tabela
válida se não conseguir atualizar. A banlist e demais regras da sala continuam sob controle do Omega.

O aviso de cobertura compara as cartas com os identificadores declarados pelo bot, incluindo artes
alternativas. A presença do identificador não garante suporte a todos os efeitos. Incluir uma carta
não cria novas regras de IA. O catálogo usa nomes em inglês e códigos do
[YGOPRODeck](https://ygoprodeck.com/api-guide/) e referências de artes do
[BabelCDB](https://github.com/ProjectIgnis/BabelCDB). Para Rush, use IDs do Omega e prefira YDKE
para preservar a separação do Extra. O código Omega junta Main e Extra.

Versões e ajustes ficam em `OmegaBot/Decklists` sob o diretório local de dados do usuário
(`Environment.SpecialFolder.LocalApplicationData`). A variável de ambiente `DeckLibraryPath`
permite escolher outra pasta. As listas incluídas com o projeto ficam intactas.

## Solução de problemas

| Sintoma | O que conferir |
| --- | --- |
| `dotnet` não foi encontrado ou aparece `No SDKs were found` | Instale o **SDK** da arquitetura correta e abra um terminal novo. Confirme com `dotnet --list-sdks`. |
| A execução a partir do código pede `Microsoft.AspNetCore.App 10.0` ou `Microsoft.NETCore.App 10.0` | Confira os runtimes com `dotnet --list-runtimes` e instale o SDK 10 da arquitetura correta, ou use o ZIP autocontido em **Assets**. |
| Falha ao restaurar pacotes | Confira a conexão com o NuGet e rode `dotnet restore BotTest/BotTest.csproj` na raiz do projeto. |
| O navegador não abre o painel | Confira no terminal se a aplicação está rodando e use o endereço HTTP exibido. Se houver conflito na porta 58966, troque a porta em `--urls` e abra o endereço correspondente. A porta da API do jogo continua sendo 19999. |
| **Connection failed** ou **No bot slot is available** | Confirme que existe uma vaga nova de **AI_Custom** na sala local. Clique em **Ready up** antes de **Start Duel**. Confira também a configuração da porta da API no Omega, se disponível. Este wrapper espera 19999. |
| O Omega rejeitou o deck | Compare o formato, a banlist e as regras da sala com a lista ativa. Se você editou o deck, teste com **Original do bot**. |
| O bot está conectado, mas faz uma jogada inesperada | Consulte **Recent Events** no painel. Ao relatar o problema, informe o sistema, a versão do Omega, o deck, a variante e descreva o estado do duelo. |

## Desenvolvimento

- `BotTest/` contém o painel, as decklists e a lógica dos bots.
- `OmegaBotWrapper/` integra com a API local do jogo e valida as respostas.
- `Tests/` contém os cenários de regressão. Consulte [CLAUDE.md](CLAUDE.md) para o fluxo de desenvolvimento e os casos conhecidos da API.

## Créditos

Este projeto deriva do [DuelBotWrapper da Duelists Unite](https://gitlab.com/duelists-unite/duelbotwrapper). Kunogi criou a API de bots personalizados do Omega. BBeretta criou templates e ações de bots. O projeto também reaproveita ideias de fluxo e de bots do [WindBot](https://github.com/IceYGO/windbot).

## Planejamento e verificação dos cinco bots avançados

Angelechy, Elfnote, Dark Magician Girls e Power Patron simulam uma interrupção e voltam a planejar a partir do estado resultante. A segunda resposta só pode atingir uma ação da nova sequência. Blitzclique compara a ordem das ações disponíveis e recalcula a decisão na próxima consulta do Omega.

O modelo considera até duas categorias distintas entre as cartas ocultas, sem reposição. Se houver mais de duas, considera as duas primeiras categorias distintas de uma compra simulada. A chance inicial de o adversário guardar a resposta é uma hipótese de 35%, com peso de quatro observações. Respostas públicas na primeira oportunidade reduzem essa estimativa. Respostas depois de outras jogadas compatíveis no turno a aumentam. A estimativa é reiniciada a cada duelo. O log `[ROBUST]` mostra a estimativa em `hold`, as respostas adiadas em `held` e a recuperação após a primeira interrupção.

Na Battle Phase adversária, os cinco bots estimam o dano dos ataques restantes com base nas cartas visíveis. Blitzclique e Blitzclique Genesys podem usar Breakaway mesmo sem uma corrente adversária. Ao devolver Emi à mão, o bot compara o dano após a primeira remoção com o cenário em que Emi também resolve. Ele volta a conferir os alvos antes de escolher a segunda carta.

No registro de decisões, `[DEFEND]` indica uma resposta para reduzir o dano e `[EVADE]` indica que o bot tentou retirar um alvo do campo. Cada entrada `[DECLINED]` corresponde a uma opção recusada em uma consulta do Omega. A mesma carta pode aparecer várias vezes no mesmo turno.

Angelechy e Angelechy Genesys usam `[RISK]` para comparar o dano dos monstros visíveis com um cenário que inclui até dois atacantes adicionais de 1.800 ATK, conforme as zonas disponíveis e o tamanho da mão adversária. A estimativa ajuda a decidir se vale baixar um defensor. `[SEARCH]` indica quando uma busca pode dar uma compra ao adversário ou virar uma compra. `[REMOVAL]` registra uma tentativa de banimento frustrada para que outro monstro possa escolher um alvo diferente.

Os testes incluem situações reconstruídas de duelos locais. Eles verificam decisões específicas e não exigem o Omega aberto.

```sh
for projeto in Tests/*Scenarios; do
  dotnet run --project "$projeto" || exit 1
done
python3 -B Tools/test_duel_stats.py
```

Para consultar os resultados e as decisões registradas, use Python 3.10 ou superior.

```sh
python3 Tools/duel_stats.py
python3 Tools/duel_stats.py --json
```

Use `--logs` e `--replays` para substituir as pastas padrão do macOS. O relatório cruza horários dos logs com os replays Client, aceita até 120 segundos após a última decisão e confere a ordem e o número de turnos. A vitória exige uma mensagem final de resultado. Partidas sem correspondência única ou sem resultado ficam como incertas. Os totais incluem versões anteriores dos bots. O JSON contém as ativações públicas e contagens por categoria de log. Os testes com arquivos originais são opcionais quando os replays não estão instalados.
