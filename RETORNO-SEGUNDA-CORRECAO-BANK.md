# Retorno da segunda correção do Bank em pasta externa

Resposta à `REVISAO-CORRECAO-BANK.md`. Worktree `avalonia-12`, alterações locais sobre `a8c496e48`. Nada foi commitado, enviado ou publicado.

## Resumo

Os três problemas foram reproduzidos com os testes do Codex, sem alteração, e corrigidos. A revisão preventiva achou outros defeitos no mesmo fluxo, também corrigidos. O mais grave apagava o Pokémon da pasta externa ao reabrir o app depois de uma queda.

A regra que passou a valer: **apagar ou substituir exige prova.** Sem ela, os dados ficam onde estão e o app avisa.

| | Código revisado | Código corrigido |
|---|---|---|
| Os três testes do Codex | 3 falhas | passam |
| Reabrir depois de uma queda (teste novo) | falha: a pasta perde o Pokémon | passa |
| Proteções novas (`guardas`) | 158 falhas em 204 | 225 de 225 |
| Processo morto e sequências (`bank`) | 2 falhas | 231 de 231 |

A falha do prazo do teste, descrita adiante, não está contada. As mesmas verificações rodaram contra uma cópia do código que o Codex revisou. Nem todas as 158 falhas são perda de dados: algumas cobram só o backup e os avisos, que antes não existiam. O total da coluna do meio é menor porque parte dos cenários gera menos passos no código antigo. Registros em `evidencias/bank2-codigo-antigo-*.log` e `evidencias/bank2-depois-*.log` (fora do Git).

## Causas e soluções

### 1. Cópia privada ausente apagava a pasta externa

**Causa.** A sincronização criava a pasta privada antes de olhar se ela existia. Vazia, ela parecia dizer que a pessoa tinha apagado todos os Pokémon no app.

**Solução.** A cópia privada tem uma marca, `.pkhex-copia/marca.txt`. Se a marca falta, a cópia sumiu ou foi recriada:

- os arquivos ausentes saem do registro e voltam da pasta, e nada é apagado nela;
- uma gravação que estava pendente volta do registro (`Attempts`);
- o registro é gravado antes da marca, e uma queda no meio refaz tudo de novo.

Falta de acesso também não é mais exclusão. No Avalonia 12.2.2, `GetItemsAsync` devolve uma lista **vazia e sem erro** quando a permissão foi revogada. Agora a lista vazia só vale se a pasta informar a própria data. Além disso, um arquivo só é dado como apagado por fora se faltar em duas listagens.

### 2. Arquivo corrompido com o mesmo tamanho substituía a cópia íntegra

**Causa.** Sem gravação pendente, `IsIncomplete` só comparava tamanhos.

**Solução.** `IsReadable` exige tamanho de caixa ou de equipe, checksum certo e espécie existente. Um arquivo só de zeros tem checksum certo, por isso a espécie também conta.

- Um arquivo externo inválido nunca entra no lugar de um válido.
- Ele só é refeito se continuar igual na abertura seguinte do app ou depois de 30 segundos. Assim, outro app que ainda esteja copiando tem tempo de terminar.
- Antes de refazer, o conteúdo suspeito vai para os backups.
- Uma mudança externa válida continua valendo, de caixa ou de equipe.

### 3. Falso sucesso ao sair

**Causa.** `FlushAsync` lia `NeedsRepair` antes de esperar o semáforo e respondia com o estado antigo.

**Solução.** A decisão é tomada com o semáforo na mão, comparando a cópia com a última sincronização. Se faltar algo, o semáforo é solto, a pasta é sincronizada e tudo é conferido de novo, até o prazo. `Done` só sai quando não resta nada; senão, sai `Failed` ou `TimedOut`, e a tela avisa.

## Outros defeitos achados na revisão preventiva

| Defeito | Correção |
|---|---|
| Na abertura, a sincronização podia rodar antes da recuperação do Bank. Um Pokémon guardado no cofre parecia apagado e **saía da pasta externa** | `MainViewModel.RecoverBank` roda antes da sincronização |
| Arquivo mudado por fora entre a leitura e a gravação era coberto ou apagado | O arquivo é relido antes de cobrir ou apagar; se mudou, a sincronização recomeça (até 3 vezes) |
| `CreateFileAsync` trunca um arquivo que já exista com o nome | O app confere o nome na pasta antes de criar |
| Provedor que troca o nome do arquivo novo fazia o Pokémon sumir na sincronização seguinte | Conta como falha, com aviso |
| Provedor que aceita a exclusão sem apagar | A pasta é relida depois de apagar |
| Dois Pokémon diferentes com o mesmo nome, um de cada lado: um deles saía do Bank | Ficam os dois; o do app vira “nome (2)” |
| Registro ilegível era descartado | Vai para o lado como `.invalido`, as pastas legíveis continuam e o app avisa |
| A versão do app trocada ou apagada por uma mudança externa nem sempre tinha backup | Sempre tem |

Nesta rodada também apareceu um defeito **criado por mim**: a proteção dos nomes repetidos duplicava o Pokémon se o app morresse enquanto refazia a cópia. Os testes de processo morto o pegaram. O registro agora anota o que está chegando da pasta antes de gravar (`Arriving`).

## Operações destrutivas

| Operação | Prova exigida |
|---|---|
| Apagar na pasta | Marca presente, arquivo estava na última sincronização, conteúdo relido igual. Vai antes para os backups |
| Cobrir na pasta | Conteúdo relido igual, tentativa anotada antes |
| Apagar no app | Pasta responde, nome ausente em duas listagens, arquivo sem mudança no app. Vai antes para os backups |
| Cobrir no app | Conteúdo externo válido. Troca atômica, com backup |
| Remover a pasta do Bank | O que não foi visto em dia nesta abertura vai antes para os backups |

## Testes

Os três testes do Codex estão em `Restart/Program.cs`, sem mudança. Os novos ficam em `Restart/BankFolderGuards.cs` e em `Restart/BankFolderCases.cs`:

- cópia ausente, vazia, parcial e com arquivo inacessível; registro ausente, inválido e desatualizado;
- arquivo corrompido com o mesmo tamanho, em 18 formatos, de caixa e de equipe;
- mudança externa em cada passo da sincronização; exclusões dos dois lados;
- provedor lento, mudo, sem data, somente leitura, que troca nomes ou não apaga;
- processo morto de verdade em cada passo de ler, gravar, apagar, reparar, receber e refazer a cópia, seguido de abrir, desfazer, refazer, apagar ou mudar por fora, com duas reaberturas;
- 1.200 sequências sorteadas com semente fixa, com três Pokémon na mesma pasta.

A comparação é byte a byte, nos dois lados e nos backups.

**Um teste existente mudou.** Em `Android/Program.cs`, o teste de conflito usava 220 bytes invertidos como “mudança externa” e esperava que eles substituíssem o Pokémon do app. Isso é o próprio defeito 2. Agora ele usa um Pokémon válido e confere o mesmo conflito.

**Um prazo de teste mudou.** “Save no meio da gravação” dava 300 ms à tela e falhou três vezes com o computador ocupado. Com um atraso proposital de 400 ms nesse ponto, a falha se repete sempre: a causa é o prazo do teste, e não o app. O prazo passou para 2 segundos; o que o teste confere é o mesmo.

## Resultados

Windows, Release, código final.

| Suíte | Primeira rodada | Repetição sozinha |
|---|---|---|
| `Restart` | 534 de 534 (`bank` 231, `guardas` 225, `resto` 78) | não precisou |
| `BankSafety` | 174 de 174 | não precisou |
| `Android` | 71 de 71 | não precisou |
| `SaveSafety` | 4 falhas | 69 de 69 |
| Outras 85, com a `SpriteParity` | 84 de 85 (`Touch` quebrou) | `Touch`: passou nas 2 repetições conferidas |

`Restart` rodou uma parte por vez. As três partes repetem algumas verificações iniciais, por isso a soma conta algumas mais de uma vez.

O que foi investigado:

- **`SaveSafety`:** quatro processos filhos terminaram sem mensagem alguma. Eu tinha posto um limite de 280 segundos no comando, e ele venceu durante a suíte. Sem o limite, ela levou 338 segundos e passou inteira.
- **`Touch`:** o teste espera 350 ms fixos pela lista de espécies (`Touch/Program.cs:110`) e quebrou com quatro suítes em paralelo, como na rodada anterior. Não mudei esse teste.
- **`Restart`, durante o trabalho:** as falhas de duplicação eram reais e levaram à correção do `Arriving`, descrita acima.

Compilações: desktop Release e Android Debug, 0 erros e 0 avisos. `git diff --check` limpo. Nenhum projeto do upstream, workflow ou save foi alterado. Ajuda, quatro CHANGELOGs, três dicionários (3.248 chaves iguais, na mesma ordem) e `CONTINUAR.md` estão atualizados; a fonte chinesa cobre os textos novos.

Para repetir: `run-tests.ps1 Restart`. O executável aceita `bank`, `guardas` ou `resto` depois da pasta.

## Limitações e riscos

- **Sem emulador nem celular.** O provedor é simulado. Falta ver a sincronização no DocumentsUI e num provedor de nuvem. Linux, macOS e queda de energia também não foram testados.
- **Os backups não têm tela no Android.** Eles ficam na área privada do app (`external-bank-conflicts`), e hoje nada na interface os abre. É a principal pendência: os dados existem, mas a pessoa não chega a eles sozinha.
- **Formatos sem checksum** (Gen 1/2, Colosseum e XD): uma corrupção que mantenha o tamanho e uma espécie válida não é percebida. A versão anterior fica nos backups. O mesmo vale para os bytes finais dos arquivos de equipe, que o checksum não cobre.
- **Janela mínima entre reler e gravar.** O Android não oferece troca condicional; outro app pode gravar nesse instante.
- **Pasta esvaziada de propósito num provedor que não informa a data:** os Pokémon ficam no app, com aviso, até a pasta ser removida do Bank.
- **Se a cópia privada sumir,** uma edição que ainda não tinha começado a ir para a pasta se perde com ela, e uma exclusão pendente é desfeita.
- **Arquivos que faltam um a um, com a marca presente,** contam como exclusão feita no app. O conteúdo vai antes para os backups.
- **Um arquivo que recusa a gravação** segura os seguintes da mesma pasta até a próxima tentativa, com aviso. Já era assim.
- **Os backups não são podados.**

## Pontos para revisão independente

1. `PrepareMirror`: a decisão `lost` e a ordem registro, marca.
2. `Arriving` e a regra de `other`: há caso em que um Pokémon se duplica, ou em que dois diferentes viram um?
3. `ListAsync`: a data da pasta é prova suficiente de que ela respondeu?
4. `IsSettled`: 30 segundos, ou a abertura seguinte, bastam para respeitar outro app?
5. `FlushAsync`: o laço com prazo e a soltura do semáforo entre as tentativas.
6. `RecoverBank` antes da sincronização, na abertura do Android.
7. A troca do teste de conflito em `Android/Program.cs`.
