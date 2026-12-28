# Retorno da correção do Bank em pasta externa

Relatório para o Codex avaliar, de 27/12/2026. Responde à `REVISAO-ANDROID-a8c496e48.md`. **Nada foi commitado nem enviado:** as mudanças estão na worktree `.worktrees/avalonia-12`, sobre o próprio `a8c496e48` (a branch local `avalonia-12` avançou até ele por fast-forward). Para revisar: `git diff` e os arquivos novos de `git status`. Não houve tag, release nem workflow.

## Resumo

- O cenário do relatório foi reproduzido e corrigido. O teste do Codex entrou na suíte `Restart` sem mudanças.
- Os testes ampliados acharam **outras perdas de dados na mesma sincronização**, também corrigidas (tabela abaixo).
- Com os mesmos testes finais, o código antigo falha em **124** verificações e o novo em **nenhuma** (290 de 290).
- As 89 suítes passam no Windows, três delas (`Restart`, `SaveSafety` e `Touch`) só na repetição isolada, com o motivo em Resultados. Android Debug e desktop Release compilam sem erros nem avisos.
- **Não foi validado em emulador nem em celular:** este PC não tem imagem do Android instalada.

## Causa exata

Em `SyncAsync` (`MobileBankFolders.cs`), depois de uma gravação cortada, a pasta tem um pedaço, `Files` tem o hash da última sincronização e `Writing` tem o hash do que ia ser gravado. Quando a pessoa desfaz a mudança:

1. No passo 1, `IsHalfWritten` reconhece o pedaço e só dá `continue`. Nada registra que o arquivo precisa ser refeito.
2. No passo 2, o hash do app é igual ao de `Files`, e o arquivo é pulado como "sem mudança".
3. `Writing.Clear()` apaga a marca de todos os arquivos, e a sincronização devolve `true`.
4. Na abertura seguinte não há marca. O pedaço tem hash diferente do de `Files`, o app está igual a `Files`, e isso é exatamente o desenho de "mudou por fora". O pedaço substitui a cópia íntegra, sem backup.

## Evidência antes da correção

Teste do Codex, código sem alteração (`evidencias/bank-antes.log`): 71 verificações certas e estas duas falhas.

```text
FAIL desfazer repara a pasta
FAIL reabrir conserva os dois arquivos
```

Testes finais contra o código antigo (`evidencias/bank-antes-ampliado.log`): 177 certas e 124 falhas. Exemplos:

```text
FAIL somente leitura: esperar antes de sair não diz que está em dia | Done
FAIL remover a pasta com um reparo pendente guarda a cópia boa nos backups
FAIL processo morto em cada um dos 9 passos de gravar | morto em "a.pk5 gravou 136" e depois desfazer: app 136, pasta 136
FAIL processo morto em cada um dos 4 passos de apagar | morto em "a.pk5 apagou" e depois desfazer: app -, pasta -
```

A pasta `evidencias/` fica fora do Git.

## Outros defeitos encontrados no mesmo fluxo

| Situação | O que acontecia | Agora |
|---|---|---|
| Corte em 136 bytes de um `.pk5` de 220 | O pedaço ainda é um Pokémon válido (formato de caixa) e passava por mudança externa; também ressuscitava um Pokémon apagado | Reconhecido pelos bytes da tentativa |
| Provedor que não corta o arquivo ao abrir | Começo novo com resto antigo podia ter checksum válido e entrar como mudança externa | Idem |
| App morre depois de apagar na pasta, e a pessoa desfaz a exclusão | Era lido como "apagado por fora", e o Pokémon sumia dos dois lados | A exclusão também é anotada antes |
| O arquivo pela metade some da pasta | A cópia boa do app era apagada | A cópia fica e vai de novo |
| Provedor aceita a exclusão e não apaga | Dizia que deu certo, e o Pokémon voltava | A pasta é relida; se o arquivo continua lá, é falha |
| Remover a pasta da lista com algo pendente | A única cópia íntegra era apagada | O que não chegou à pasta vai antes para os backups, com aviso |
| Falha na sincronização da abertura | `FlushAsync` respondia `Done`, porque nada estava na fila | O reparo pendente entra na fila |
| Dois conflitos do mesmo arquivo no mesmo segundo | O segundo backup gravava por cima do primeiro | Nomes distintos, sem repetir conteúdo igual |

## Solução

Tudo em `Services/MobileBankFolders.cs`, mais três linhas em `MobileBankFolders.Queue.cs`.

- **Reparo obrigatório:** um arquivo pela metade entra na lista `repair` e é regravado (ou apagado, se a pessoa apagou o Pokémon) mesmo com o hash igual ao último sincronizado.
- **Prova de autoria:** `Folder.Attempts` guarda o conteúdo anterior e o novo de cada gravação, no mesmo registro da marca. É pedaço nosso o começo do conteúdo novo, sozinho ou seguido do resto do anterior. Um Pokémon válido que não bate com isso é mudança externa legítima.
- **Marca por arquivo:** `Writing.Clear()` saiu. A marca só sai em `Settle`, chamado quando o arquivo foi visto inteiro na pasta, foi gravado e relido, foi resolvido como conflito ou saiu dos dois lados.
- **Sucesso só sem pendência:** `SyncAsync` devolve `true` apenas quando não resta marca. Com provedor indisponível ou somente leitura, a cópia, a marca e a tentativa seguinte ficam preservadas.
- **Conflitos:** a regra continua a mesma (vale a pasta, e a versão do app vai para os backups). Com uma gravação interrompida no meio, a versão do app vai para os backups mesmo que já tenha sido desfeita.
- **Conteúdo duvidoso:** o que está na pasta e não é comprovadamente nosso, ou ainda é um Pokémon legível, vai para os backups antes de ser coberto ou apagado.
- **Incompleto sem marca** (outro app copiando, ou sobra da 0.5.11): não substitui a cópia do app e não é coberto de imediato. A sincronização avisa e devolve `false`; se o arquivo continuar igual na seguinte, é refeito.
- **Formato do registro:** os campos novos são opcionais. O índice da versão de teste anterior abre e se recupera (há teste).

Também mudaram a Ajuda, os quatro CHANGELOG, os três dicionários (dois avisos novos e duas causas de erro) e o `CONTINUAR.md`.

## Testes de regressão

Em `Tools/PKHeX.Modern.Tests/Restart/BankFolderCases.cs` (novo), com o provedor simulado de `Android/Fakes.cs` ampliado. As comparações são byte a byte nos dois lados, seguidas de duas sincronizações que não podem gravar nada.

| Pedido | Cobertura |
|---|---|
| Cortes em 0, 1 e 100 bytes | Mais 136, 180 e 219, com e sem truncar o arquivo, na mesma sessão e reabrindo |
| Desfazer e refazer | Antes e depois do reparo; também desfazer uma exclusão |
| Interrupção durante o reparo | 100 combinações de três cortes seguidos |
| Provedor indisponível ou somente leitura | Escrita recusada, leitura negada, sem acesso, exclusão recusada ou ignorada |
| Mudança externa legítima | Depois do corte, depois de desfazer e depois de apagar no app; confere os backups |
| Encerramento em cada etapa | Processo separado, morto com `Kill` em cada passo do provedor, ao gravar, reparar, apagar e apagar um pedaço; depois de cada morte, cinco continuações |
| Sincronizações consecutivas | Duas depois de cada recuperação, sem gravação nova |
| Exclusão com gravação pendente | Em todos os cortes; o Pokémon não volta |

Além disso, 800 sequências sorteadas, com semente fixa, misturam edições, desfazer, exclusões, cortes, recusas, travamentos, reaberturas e mudanças de fora. Sem mudança de fora, o app tem sempre exatamente o que a pessoa deixou. Com ela, vale uma das duas versões, e a outra está nos backups ou já tinha chegado à pasta.

Para repetir: `run-tests.ps1 Restart`. O executável aceita `bank` ou `resto` depois da pasta, para rodar só uma metade.

## Resultados

Windows, Release, código final. Registros em `evidencias/quatro/` e `evidencias/suites/`.

| Suíte | Primeira rodada | Sozinha |
|---|---|---|
| `Restart` | 289 de 290 | 290 de 290 |
| `BankSafety` | 174 de 174 | não precisou |
| `SaveSafety` | 68 de 69 | 69 de 69 |
| `Android` | 71 de 71 | não precisou |
| Outras 85, com a `SpriteParity` | 84 de 85 (`Touch` quebrou) | `Touch`: 5 de 5 |

As três falhas da primeira rodada não se repetiram, e **nenhum teste existente foi afrouxado**:

- `Restart`, "save no meio da gravação": prazo de 300 ms no teste, com o computador ocupado por uma compilação que eu fazia ao mesmo tempo.
- `SaveSafety`: o teste não conseguiu ler `05 FEAROW.PK4.tmp`, em uso por outro processo. O app não cria esse nome; `BankStorage.cs:321` já o trata como cópia passageira de outro programa.
- `Touch`: espera fixa de 350 ms pela lista de espécies, com quatro suítes em paralelo.

Compilações: Android Debug e desktop Release, 0 erros e 0 avisos. Nenhum arquivo do upstream, workflow ou save foi alterado.

## Limitações e riscos

- **Sem emulador nem celular.** Tudo foi verificado com provedor simulado. Falta ver a sincronização com o DocumentsUI e com um provedor de nuvem.
- **Linux e macOS** não rodaram com estas mudanças.
- **Queda de energia** não foi testada: o índice é trocado de forma atômica, mas sem forçar a gravação no disco. A morte do processo foi testada.
- **Na dúvida, o Pokémon fica.** Se alguém apagar por fora um arquivo com gravação ou exclusão pendente, o app o recria na pasta.
- **Arquivo incompleto de outro app:** se duas sincronizações acontecerem durante a mesma cópia externa e o conteúdo não mudar entre elas, o app regrava a versão dele. O pedaço vai para os backups, e o arquivo de origem do outro app não é tocado.
- **Um arquivo que recusa a gravação segura os seguintes** da mesma pasta até a próxima tentativa. Já era assim. Nada se perde, e a falha é avisada.
- **Fora do escopo, não alterado:** se a pasta da cópia privada sumir do aparelho com o índice intacto, a sincronização entende que tudo foi apagado no app e apaga os arquivos da pasta externa. Nenhum caminho do app leva a isso, mas a defesa é simples (tratar a cópia ausente como primeira sincronização) e eu a recomendo.

## Pontos para revisão independente

1. `IsPiece`: a regra "começo do novo + resto do anterior" e o caso em que o conteúdo da pasta é igual ao anterior.
2. Os lugares que chamam `Settle`: há algum em que o arquivo ainda possa estar pela metade?
3. A ordem anotar, tocar na pasta e registrar, tanto na gravação quanto na exclusão.
4. `Incomplete`: esperar uma sincronização é o equilíbrio certo entre reparar e respeitar outro app?
5. `FlushAsync` com reparo pendente: o app pergunta ao sair enquanto a pasta não responder.
6. `Remove`: se o backup falhar, a pasta sai da lista e a cópia privada fica no disco, sem aviso na tela.
7. No aparelho: cortar a gravação de verdade, desfazer, reabrir duas vezes e comparar os bytes.
