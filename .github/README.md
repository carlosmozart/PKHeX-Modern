<!-- Pagina principal do repositorio (o GitHub mostra .github/README.md antes do README.md da raiz, que e o do PKHeX original e fica intocado para os merges). -->

# PKHeX Modern

**Uma interface moderna para o [PKHeX](https://github.com/kwsch/PKHeX), o editor de saves de Pokémon, para Windows, Linux, macOS e Android.**

Feita em Avalonia, com tema escuro e claro, temas inspirados nos jogos e interface em português, inglês, espanhol ou chinês simplificado. Por baixo continua o `PKHeX.Core` original, sem alterações: as regras de save, legalidade e encontros são as mesmas do PKHeX, e as atualizações do PKHeX oficial entram por merge.

[![Última versão](https://img.shields.io/github/v/release/carlosmozart/PKHeX-Modern?label=vers%C3%A3o&sort=semver)](https://github.com/carlosmozart/PKHeX-Modern/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/carlosmozart/PKHeX-Modern/total?label=downloads)](https://github.com/carlosmozart/PKHeX-Modern/releases)

[![Site do projeto](https://img.shields.io/badge/site-allgenwiki.com%2Fpkhex-e5484d)](https://allgenwiki.com/pkhex/)

🌐 **Conheça o site do projeto: [allgenwiki.com/pkhex](https://allgenwiki.com/pkhex/)**. Ele mostra cada função com uma captura e tem o download que já marca o pacote do seu sistema, em português, inglês, espanhol e chinês.

![Início](/PKHeX.Modern/docs/home.png)

## Download

O PKHeX original é só para Windows. O PKHeX Modern roda nos quatro sistemas, sem precisar instalar o .NET:

| Sistema | Pacote |
|---|---|
| Windows 10/11 (64 bits) | `PKHeX.Modern-win-x64.zip` |
| Linux x64 (também Steam Deck) | `PKHeX.Modern-linux-x64.zip` |
| macOS 14+ com Apple Silicon (M1, M2...) | `PKHeX.Modern-osx-arm64.zip` |
| macOS 14+ com Intel | `PKHeX.Modern-osx-x64.zip` |
| Android 6+ | `PKHeX.Modern-Android.apk` |

**[⬇ Baixar a versão mais recente](https://github.com/carlosmozart/PKHeX-Modern/releases/latest)**. Depois de instalado, o app avisa quando sai versão nova e se atualiza sozinho, inclusive no Android. Como instalar em cada sistema: [README completo](/PKHeX.Modern/README.md#download).

## Destaques

- **Modo legal**: o editor só oferece opções legais (golpes, bolas, habilidades, formas), desfaz mudanças que deixariam o Pokémon ilegal e legaliza Pokémon de fora ao trazer para o save.
- **Caixas, equipe e editor lado a lado**, com arrastar e soltar, desfazer/refazer, busca global (Ctrl+F) e verificação de legalidade do save inteiro.
- **Save Manager**: todos os saves da pasta com o selo de cada jogo, saves dentro de .zip (JKSV), backups automáticos antes de salvar e restauração, com **comparar o backup com o save atual** (Pokémon, shinies, insígnias, Pokédex, horas e dinheiro) antes de restaurar.
- **Bank local** em bancos e caixas, pastas de `.pk*` como banco e um segundo save aberto para trocar Pokémon entre jogos, com conversão de geração.
- **Pokédex centralizada** juntando todos os saves e o bank, com living dex, shiny dex, formas e gêneros, um **planejador de Living Dex** que organiza as caixas do save com prévia e um único desfazer, e **completar a Pokédex do save** (vistas, capturadas, formas, gêneros e idiomas) em um clique. Cada espécie também pode ser marcada ou desmarcada sozinha, e os cartões mostram de relance o que foi visto (colorido), capturado (Pokébola) e guardado (caixa).
- **Pesquisa em todos os saves e no bank**, com **auditoria de duplicados** (cópias idênticas, backups e anexados) e **Edição em lote** (inclusive legalizar vários de uma vez).
- **Banco de encontros e eventos** para gerar Pokémon legais a partir de encontros reais e Mystery Gifts, com **Ver todos** para listar tudo o que aparece no jogo do save, filtrado por local.
- **Página Jogo**: flags e valores de evento com nome, recordes, atalhos de eventos (lendários de novo, itens, títulos), Hall da Fama editável, Battle Frontier, Pokétch e Pokéwalker, medalhas do Pokéathlon, base secreta e atalhos de **liberar tudo** (O-Powers, Super Training, Zygarde Cells, Underground).
- **Treinador completo**: nome, TID/SID, dinheiro e tempo de jogo, mais insígnias de cada região, gênero, moedas do Game Corner, BP e datas da aventura.
- **Caçada shiny**: contador com as chances reais de cada método do jogo (Masuda, Poké Radar, pesca em corrente, SOS, surtos e sanduíche...), encontros para 50/90/99%, onde o alvo aparece com aviso de shiny lock e dos golpes que estragam a caçada, e o "Achei!" lido do save.
- **Análise de tipos da equipe**: uma tabela com quanto cada tipo de golpe tira de cada Pokémon da equipe, os pontos fracos em vermelho e a cobertura dos golpes contra cada tipo, seguindo a geração do jogo (Gen 1 sem Dark, Steel e Fairy).
- **Desafios e coleção**: **relatório de Nuzlocke** (primeiro encontro de cada rota, repetidos, vivos e mortos, pronto para copiar), **modo Hardcore** que desliga a edição e deixa só mover Pokémon (para desafios e RetroAchievements) e **fábrica de ovos**, que gera ovos legais de todas as espécies que faltam no save em menos de um segundo.
- **Evolução assistida**: uma lista com todas as evoluções da espécie no jogo (nível, item, troca, felicidade, beleza, golpe, local...), com o requisito, prévia e sem precisar de um segundo jogo.
- **Equipe Showdown e relatório CSV**: cole ou copie a equipe ou a caixa inteira no formato Showdown e exporte o save ou o bank para planilha.
- **Temas inspirados nos jogos** (PSS de X/Y, Pixel de GBA, Z-A, Pokédex de ORAS, Pokédex clássica de Kanto e Natal), oito cores de destaque e tamanho dos sprites ajustável.
- **Set do Showdown → Pokémon legal**, offline: cole um set (ou uma equipe) e receba Pokémon legais do seu jogo, mantendo IVs, habilidade, natureza, EVs, golpes e Tera Type sempre que possível.
- **Android** com a mesma interface do desktop, em paisagem: acha sozinho os saves do RetroArch, DraStic, melonDS, Dolphin, Azahar/Citra, Eden e outros emuladores, além de saves e pastas pelo seletor do sistema, gravando de volta no arquivo original.

![Caixas e editor](/PKHeX.Modern/docs/boxes.png)

| Golpes com busca | Pokédex centralizada |
|---|---|
| ![Golpes](/PKHeX.Modern/docs/moves.png) | ![Pokédex](/PKHeX.Modern/docs/pokedex.png) |
| **Save Manager** | **Tema Pixel (GBA)** |
| ![Save Manager](/PKHeX.Modern/docs/savemanager.png) | ![Tema Pixel](/PKHeX.Modern/docs/theme_pixel.png) |
| **Tema ORAS (Pokédex)** | **Tema Kanto no modo claro** |
| ![Tema ORAS](/PKHeX.Modern/docs/theme_oras.png) | ![Tema Kanto](/PKHeX.Modern/docs/theme_kanto_light.png) |
| **Tema Natal (neve)** | **Treinador com insígnias** |
| ![Tema Natal](/PKHeX.Modern/docs/theme_natal.png) | ![Treinador](/PKHeX.Modern/docs/trainer.png) |
| **Banco de encontros** | **Tema Z-A (Lumiose)** |
| ![Encontros](/PKHeX.Modern/docs/encounters.png) | ![Tema Z-A](/PKHeX.Modern/docs/theme_za.png) |
| **Set do Showdown legalizado** | **Saves dos emuladores (Android)** |
| ![Set do Showdown](/PKHeX.Modern/docs/showdown.png) | ![Saves dos emuladores](/PKHeX.Modern/docs/emulators.png) |
| **Relatório de Nuzlocke** | **Fábrica de ovos** |
| ![Nuzlocke](/PKHeX.Modern/docs/nuzlocke.png) | ![Fábrica de ovos](/PKHeX.Modern/docs/eggs.png) |
| **Caçada shiny** | **Análise de tipos da equipe** |
| ![Caçada shiny](/PKHeX.Modern/docs/shinyhunt.png) | ![Análise de tipos](/PKHeX.Modern/docs/types.png) |

**No Android**, com a mesma interface:

![PKHeX Modern no Android](/PKHeX.Modern/docs/android.png)

Mais capturas, a lista completa de funções, como compilar e a arquitetura estão no **[README completo do PKHeX Modern](/PKHeX.Modern/README.md)**. As novidades de cada versão estão nas [Releases](https://github.com/carlosmozart/PKHeX-Modern/releases).

> **Faça backup dos seus saves antes de editar.** O app já guarda uma cópia antes de salvar por cima, mas um backup seu nunca é demais.

## Site do projeto

[![PKHeX Modern: o site do projeto](/PKHeX.Modern/docs/social.png)](https://allgenwiki.com/pkhex/)

O **[site do PKHeX Modern](https://allgenwiki.com/pkhex/)** apresenta o app numa página só, fácil de compartilhar:

- a **Pokédex de funções**, com uma entrada para cada função e a captura da tela correspondente;
- as capturas dos temas inspirados nos jogos e do app no celular;
- o **download de cada sistema**, que já marca o pacote do seu computador ou celular;
- a página inteira em português, inglês, espanhol e chinês simplificado.

Se o PKHeX Modern te ajudou, mandar o link do site para um amigo ou postar nas redes é a melhor forma de ajudar o projeto a crescer.

O site fica no **[All Gen Wiki](https://allgenwiki.com/)**, o outro projeto do autor: uma wiki Pokémon que sabe qual jogo você está jogando. Escolha o seu e veja a Pokédex, os mapas, os treinadores, os TMs e o roteiro daquele jogo, de Red/Blue a Legends: Z-A. As descrições em português de golpes, habilidades e itens do PKHeX Modern vêm de lá.

## Problemas, dúvidas e ideias

- **Encontrou um erro ou uma tradução errada?** [Abra uma issue](https://github.com/carlosmozart/PKHeX-Modern/issues/new/choose). Há modelos para erros e para correções de tradução. Anexe o diagnóstico do app (Ajuda › Sobre › 📋), que traz a versão, o sistema e o idioma sem dados pessoais.
- **Dúvidas, sugestões ou algo para mostrar?** Use as [Discussions](https://github.com/carlosmozart/PKHeX-Modern/discussions).
- Pode escrever em português, inglês, espanhol ou chinês. O app também tem os dois botões em Ajuda › Sobre.

## Apoie o projeto

O PKHeX Modern é gratuito e de código aberto. Se ele te ajudou, você pode [pagar um café](https://buymeacoffee.com/carlosmozart) para o autor. É opcional: o app continua gratuito e completo.

## English

**PKHeX Modern** is a modern UI for the [PKHeX](https://github.com/kwsch/PKHeX) Pokémon save editor, running on **Windows, Linux, macOS and Android** (the original PKHeX is Windows-only). It is built on top of the unmodified `PKHeX.Core`, so save handling and legality checks are the same as PKHeX. Features include a legal mode, drag and drop between boxes and party, a save manager, a local bank, a combined Pokédex, encounter and event databases (with every encounter of the save's game, filtered by location), event flag editors, an editable Hall of Fame, Battle Frontier, Pokéathlon and secret base editors, trainer badges, one-click Pokédex completion, a Nuzlocke report, a Hardcore mode (move only, for challenges and RetroAchievements), an egg factory, a shiny hunt counter with real odds per method, a party type analysis (weaknesses, resistances and move coverage), backup comparison before restoring, game-inspired themes, legal Pokémon from pasted Showdown sets, automatic emulator save detection on Android and automatic updates. The interface is available in Portuguese, English, Spanish and Simplified Chinese (🌐 at the bottom of the sidebar). [Download the latest release](https://github.com/carlosmozart/PKHeX-Modern/releases/latest) or visit the [project site](https://allgenwiki.com/pkhex/).

**Project site:** [allgenwiki.com/pkhex](https://allgenwiki.com/pkhex/) shows every feature with a screenshot, the themes and the Android app, and a download button that highlights the package for your system, in English, Portuguese, Spanish and Simplified Chinese. If PKHeX Modern helped you, sharing the site with a friend is the best way to help the project grow. It lives on [All Gen Wiki](https://allgenwiki.com/), the author's other project: a Pokémon wiki that knows which game you're playing.

**Bugs, translation fixes and ideas:** [open an issue](https://github.com/carlosmozart/PKHeX-Modern/issues/new/choose) (attach the app's diagnostics from Help › About › 📋) or start a [discussion](https://github.com/carlosmozart/PKHeX-Modern/discussions). Portuguese, English, Spanish or Chinese are all fine.

**Support the project:** PKHeX Modern is free. If it helped you, you can [buy me a coffee](https://buymeacoffee.com/carlosmozart). It's optional: the app stays free and complete.

**macOS:** the app is free and not notarized by Apple. The first time, open it once, then go to **System Settings › Privacy & Security** and click **Open Anyway**. If macOS says the app “is damaged and can't be opened”, run `xattr -dr com.apple.quarantine "/Applications/PKHeX Modern.app"` in Terminal and open it again.

## Créditos

- **[PKHeX](https://github.com/kwsch/PKHeX)**, de Kaphotics e colaboradores: o `PKHeX.Core`, os sprites e toda a base de regras. O README original do PKHeX está [na raiz do repositório](/README.md).
- [AllGenWiki](https://allgenwiki.com/): descrições e locais de itens.
- Licença: [GPLv3](/LICENSE), a mesma do PKHeX.
