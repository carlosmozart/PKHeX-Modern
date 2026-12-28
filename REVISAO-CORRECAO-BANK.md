# Revisão independente da correção do Bank

Worktree avalonia-12, alterações locais sobre a8c496e48. Testes no Windows com arquivos PK5 sintéticos e provedor simulado. Os números de linha se referem à cópia revisada.

## O caso original passou

Repeti o teste independente que havia falhado na versão anterior. Após interromper a gravação em 100 de 220 bytes e restaurar os bytes originais no app, FlushAsync reparou a pasta. Na abertura seguinte, os dois arquivos tinham 220 bytes e a cópia local conferia byte a byte com a original. O conjunto repair em MobileBankFolders.cs impede que a comparação com o hash anterior pule essa escrita.

## P1 — Ausência da pasta privada pode apagar a pasta externa

MobileBankFolders.cs, linhas 271 e 369–376. O Claude já apontou o risco. Reproduzi com Setup() da suíte Restart. Depois de sincronizar um arquivo, movi apenas o diretório privado sintético para outro nome, preservando o índice. SyncAllAsync recriou o diretório vazio e apagou o único arquivo do provedor. Não identifiquei uma ação normal da interface que provoque o desaparecimento da pasta.

Verificar a existência da cópia antes de criar o diretório. Quando o índice existe e a pasta sumiu, impedir exclusões remotas e reconstruir a cópia a partir da pasta externa. Se houver operações pendentes ou leitura incompleta, preservar os dados e sinalizar conflito. Distinguir esse caso de uma exclusão intencional com a pasta presente. Testar uma segunda abertura e a integridade de vários arquivos.

## P1 — Arquivo externo inválido com o mesmo tamanho substitui a cópia íntegra

MobileBankFolders.cs, linhas 236–237, 302 e 323. Sem marcador Writing, IsIncomplete exige tamanhos diferentes. Simulei uma escrita externa que manteve a cauda antiga. Os primeiros 7 bytes vieram de newBytes e os restantes de pkBytes. O resultado tinha 220 bytes e checksum inválido. A sincronização copiou esses bytes sobre a única cópia local válida, sem gerar backup de conflito. Esse cenário é diferente da interrupção de uma escrita feita pelo próprio app, que conta com Attempts.

Se a cópia local é válida e a externa não, proteger a local mesmo com tamanhos iguais. Preservar o conteúdo externo antes de reparar. Testar também uma gravação externa que termina entre leituras, com Pokémon válido, e arquivos com diferenças legítimas entre formatos de caixa e equipe.

## P2 — Saída pode informar sucesso com reparação pendente

MobileBankFolders.Queue.cs, linhas 91 e 105–108. FlushAsync verifica NeedsRepair antes de esperar o semáforo. Uma sincronização de abertura que ainda estava lendo pode criar um marcador durante essa espera. Ao obter o semáforo, FlushAsync devolve Done com base no estado anterior. O marcador permanece para a próxima abertura. Neste caso comprovei o falso sucesso, não perda definitiva.

Revalidar a fila, envios em curso e NeedsRepair após a espera, respeitando o prazo total. Com reparação pendente, tentar novamente ou devolver Failed ou TimedOut. Não aguardar uma nova sincronização segurando o mesmo semáforo.

## Reprodução dos três casos adicionais

Inserir em um teste isolado no bloco de Bank externo de Restart/Program.cs, depois da criação de newBytes. Reusar Setup, Wait e Await. O primeiro caso move apenas uma pasta criada pelo próprio teste.

~~~csharp
var h = Setup();
Directory.Move(h.Mirror, h.Mirror + "-reservada");
Wait(h.Folders.SyncAllAsync(h.Provider));
Check("pasta privada ausente preserva a externa", h.Remote.Get("a.pk5")?.Bytes.SequenceEqual(pkBytes) == true);

var t = Setup();
var tf = t.Remote.Get("a.pk5")!;
tf.Bytes = [.. newBytes.AsSpan(0, 7), .. pkBytes.AsSpan(7)];
Check("cenário com checksum inválido", EntityFormat.GetFromBytes(tf.Bytes.ToArray()) is not { ChecksumValid: true });
Wait(t.Folders.SyncAllAsync(t.Provider));
Check("preserva a cópia válida", File.ReadAllBytes(Path.Combine(t.Mirror, "a.pk5")).SequenceEqual(pkBytes));

var u = Setup();
var uf = u.Remote.Get("a.pk5")!;
File.WriteAllBytes(Path.Combine(u.Mirror, "a.pk5"), newBytes);
var block = new TaskCompletionSource();
var started = new TaskCompletionSource();
u.Remote.Step = stage => {
    if (!stage.EndsWith("ler")) return Task.CompletedTask;
    started.TrySetResult();
    return block.Task;
};
uf.DieAfter = 100;
var sync = u.Folders.SyncAllAsync(u.Provider);
Wait(started.Task);
var flush = u.Folders.FlushAsync(TimeSpan.FromSeconds(10));
block.SetResult();
Wait(sync);
Check("saída não declara sucesso com arquivo parcial", Await(flush) != BankFlush.Done || uf.Bytes.SequenceEqual(newBytes));
~~~

Resultados da execução instrumentada:

~~~text
first result=False bytes=100 original=220
flush=Done remote=220 local=220
restart remote=220 local=220 original intact=True
cut=7
mixed size=220 valid=False different=True
mixed copied=True
missing mirror: remote files=0
overlap flush=Done remote=100
~~~
