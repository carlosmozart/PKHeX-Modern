// Bank em pasta externa: o que não pode ser lido como exclusão nem substituir uma cópia boa, e quando a sincronização terminou.
// Pedidos da REVISAO-CORRECAO-BANK.md. Cada caso confere os bytes dos dois lados e reabre o app mais de uma vez.
using System.Text.Json.Nodes;
using PKHeX.Core;
using PKHeX.Modern.Services;

static partial class BankFolderCases
{
    private const string B = "b.pk5", C = "c.pk5";

    public static void RunGuards(string dir, Func<string, int, byte[]> make, Action<string, bool, string> check)
    {
        int made = 0; var gate = new object();
        World At(params (string, byte[])[] files) { int id; lock (gate) id = ++made; return new World(Path.Combine(dir, "guardas", id.ToString()), $"content://test/tree/g{id}").Start(files); }
        void Check(string name, bool ok, string detail = "") { lock (gate) check(name, ok, detail); }
        var one = make; var using1 = new object(); make = (n, size) => { lock (using1) return one(n, size); }; // procurar um encontro não é para várias threads
        Action[] parts = [() => Mirror(make, At, Check), () => Damaged(make, At, Check), () => Formats(At, Check), () => Leaving(make, At, Check), () => Index(make, At, Check), () => During(make, At, Check), () => Chaos(dir, make, Check)];
        Parallel.ForEach(parts, new ParallelOptions { MaxDegreeOfParallelism = 4 }, part => { try { part(); } catch (Exception ex) { Check("caso interrompido", false, ex.ToString()); } });
    }

    private delegate World Make(params (string, byte[])[] files);
    private static void Vanish(World w) { if (Directory.Exists(w.Mirror)) Directory.Delete(w.Mirror, true); }
    private static int Writes(World w) => w.Remote.Files.Sum(f => f.Writes);
    private static bool Backed(World w, byte[] data) => w.Backups.Any(b => Same(b, data));
    /// <summary>Exatamente estes arquivos nos dois lados, e mais três sincronizações (duas reabrindo) que não gravam nada.</summary>
    private static bool Stays(World w, params (string Name, byte[] Data)[] files)
    {
        bool Right() => files.All(f => w.Both(f.Data, f.Name)) && w.Remote.Files.Count(f => f.Name.EndsWith(".pk5")) == files.Length && Directory.GetFiles(w.Mirror).Count(f => !ForeignTemp.Is(f)) == files.Length && w.Marks == 0;
        if (!Right()) return false;
        int writes = Writes(w);
        return w.Push() && w.ReopenAndSync() && w.ReopenAndSync() && Right() && Writes(w) == writes;
    }
    private static string Tell(World w) => $"app [{string.Join(", ", Directory.Exists(w.Mirror) ? Directory.GetFiles(w.Mirror).Select(f => $"{Path.GetFileName(f)} {new FileInfo(f).Length}") : [])}], pasta [{string.Join(", ", w.Remote.Files.Select(f => $"{f.Name} {f.Bytes.Length}"))}], marcas {w.Marks}, {w.Log.LastOrDefault()}";

    // ---- A cópia privada sumiu, foi refeita vazia ou está em parte inacessível
    private static void Mirror(Func<string, int, byte[]> make, Make at, Action<string, bool, string> check)
    {
        byte[] one = make("UM", 220), two = make("DOIS", 136), three = make("TRES", 220), now = make("DEPOIS", 220), outside = make("FORA", 220);
        World Three() => at((A, one), (B, two), (C, three));
        foreach (var (how, act) in new (string, Action<World>)[]
        {
            ("apagada", Vanish), ("movida para outro nome", w => Directory.Move(w.Mirror, w.Mirror + "-reservada")),
            ("apagada e criada de novo, vazia", w => { Vanish(w); Directory.CreateDirectory(w.Mirror); }),
            ("apagada com a pasta de cima", w => Directory.Delete(Path.GetDirectoryName(w.Mirror)!, true)),
        })
            foreach (var reopen in new[] { false, true })
            {
                var w = Three(); act(w); if (reopen) w.Reopen(); w.Log.Clear();
                check($"cópia do app {how}{(reopen ? ", reabrindo" : "")}: a pasta fica intacta e a cópia volta dela", w.Push() && Stays(w, (A, one), (B, two), (C, three)) && Writes(w) == 0 && w.Log.Any(l => l.Contains("foi refeita")), Tell(w));
                w.Set(null, B); w.Set(now, C); check($"cópia refeita ({how}{(reopen ? ", reabrindo" : "")}): apagar e editar no app voltam a valer", w.Push() && Stays(w, (A, one), (C, now)), Tell(w));
            }
        {
            var w = Three(); Vanish(w); w.Set(now, "novo.pk5");
            check("cópia sumida e um Pokémon novo guardado antes de sincronizar: os outros não são apagados", w.Push() && Stays(w, (A, one), (B, two), (C, three), ("novo.pk5", now)), Tell(w));
            var v = Three(); Vanish(v); v.Set(now); // a pessoa gravou por cima de um que já não estava lá
            check("cópia sumida e um Pokémon novo com o nome de um que só está na pasta: ficam os dois", v.Push() && Stays(v, (A, one), (B, two), (C, three), ("a (2).pk5", now)), Tell(v));
            var u = Three(); u.Remote.Get(A)!.DieAfter = 100; u.Set(outside); u.Push(); u.Remote.Get(A)!.DieAfter = null; Vanish(u); u.Set(now);
            check("idem, com a gravação daquele nome cortada antes: ficam a edição do registro e o novo", u.ReopenAndSync() && Stays(u, (A, outside), (B, two), (C, three), ("a (2).pk5", now)), Tell(u));
            var t = Three(); t.Set(now, "novo.pk5"); t.Remote.Add("novo.pk5", outside); t.Remote.Add("novo (2).pk5", make("OUTRO", 220));
            check("o app e a pasta criaram o mesmo nome: ficam os dois no Bank", t.Push() && Stays(t, (A, one), (B, two), (C, three), ("novo.pk5", outside), ("novo (2).pk5", t.Far("novo (2).pk5")!), ("novo (3).pk5", now)), Tell(t));
        }
        foreach (var cut in new[] { 0, 1, 100, 136, 219 }) foreach (var tail in new[] { false, true })
        {
            var w = Three(); var f = w.Remote.Get(A)!; f.KeepTail = tail; f.DieAfter = cut; w.Set(now); w.Push(); f.DieAfter = null; Vanish(w); w.Reopen();
            check($"cópia sumida com uma gravação cortada em {cut}{(tail ? " sem cortar o resto" : "")}: a edição volta do registro e termina", w.Push() && Stays(w, (A, now), (B, two), (C, three)), Tell(w));
            var v = Three(); f = v.Remote.Get(A)!; f.KeepTail = tail; f.DieAfter = cut; v.Set(now); v.Push(); f.DieAfter = null; Vanish(v); f.Bytes = outside;
            check($"idem em {cut}{(tail ? " com resto" : "")}, com mudança de fora: vale a de fora, e a do app vai para os backups", v.ReopenAndSync() && Stays(v, (A, outside), (B, two), (C, three)) && Backed(v, now), Tell(v));
        }
        {
            var w = Three(); w.Remote.Get(A)!.OnDelete = "Refuse"; w.Set(null); w.Push(); w.Remote.Get(A)!.OnDelete = null; Vanish(w);
            check("cópia sumida com uma exclusão que não terminou: na dúvida o Pokémon fica", w.ReopenAndSync() && Stays(w, (A, one), (B, two), (C, three)), Tell(w));
            var v = Three(); v.Remote.Get(A)!.DieAfter = 0; v.Set(now, "novo.pk5"); v.Remote.Step = s => s == "novo.pk5 abrir" ? throw new IOException("caiu") : Task.CompletedTask; v.Push(); v.Remote.Step = null; v.Remote.Get(A)!.DieAfter = null; Vanish(v);
            check("cópia sumida com um Pokémon novo pela metade: ele volta do registro", v.ReopenAndSync() && Stays(v, (A, one), (B, two), (C, three), ("novo.pk5", now)), Tell(v));
        }
        // Refazer com a pasta sem responder: nada é apagado nem dado como pronto
        foreach (var how in new[] { "leitura de um arquivo negada", "sem acesso", "lista vazia sem erro", "listagem recusada" })
        {
            var w = Three(); Vanish(w); w.Reopen(); var proxy = (ProviderProxy)(object)w.Provider;
            void Break(bool on) { if (how[0] == 'l' && how.Contains("negada")) w.Remote.Get(B)!.BrokenRead = on; else if (how == "sem acesso") proxy.Folder = on ? null : w.Remote.Handle; else if (how.Contains("vazia")) w.Remote.Silent = on; else w.Remote.Step = on ? s => s == "listar" ? throw new UnauthorizedAccessException("permissão revogada") : Task.CompletedTask : null; }
            Break(true); w.Log.Clear(); bool no = !w.Push() && !w.ReopenAndSync() && w.Remote.Files.Count == 3 && Writes(w) == 0 && w.Log.Count == 2; Break(false);
            check($"cópia sumida e {how}: avisa, não apaga nada e refaz quando der", no && w.ReopenAndSync() && Stays(w, (A, one), (B, two), (C, three)), Tell(w));
        }
        // A cópia some no meio da sincronização, em cada passo do provedor, com o app editando e apagando
        {
            int n = 0; var bad = new List<string>(); int steps = 0;
            for (int at1 = 0; at1 <= steps; at1++) // 0: só conta os passos
            {
                var w = Three(); w.Set(now); w.Set(null, C); n = 0; int here = at1;
                w.Remote.Step = _ => { if (++n == here) { try { Vanish(w); } catch (IOException) { } } return Task.CompletedTask; };
                w.Push(); steps = Math.Max(steps, n); w.Remote.Step = null;
                if (here == 0) continue; bool ok = (w.ReopenAndSync() || w.Push()) && Same(w.Far(B), two) && Same(w.Local(B), two) && w.Far() is { } far && (Same(far, one) || Same(far, now)) && Same(w.Local(), far) && Same(w.Local(C), w.Far(C)) && (w.Far(C) is null ? Backed(w, three) : Same(w.Far(C), three));
                if (!ok) bad.Add($"passo {here}: {Tell(w)}");
            }
            check($"cópia some em cada um dos {steps} passos da sincronização: nenhum arquivo da pasta se perde", bad.Count == 0 && steps > 10, string.Join(" / ", bad.Take(3)));
        }
        // Presente, e com um arquivo que não abre: falha antes de decidir qualquer coisa sobre ele
        {
            var w = Three(); w.Set(null, B); bool no; using (new FileStream(w.At(A), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) no = !w.Push() && Go(() => w.App.FlushAsync(TimeSpan.FromSeconds(5))) == BankFlush.Failed && w.Remote.Files.Count == 3;
            check("um arquivo da cópia não abre: a sincronização falha sem apagar nada, e termina quando ele abre", no && w.Push() && Stays(w, (A, one), (C, three)), Tell(w));
        }
        // Exclusão de propósito, com a cópia no lugar: continua valendo, até a última, e o conteúdo fica nos backups
        {
            var w = Three(); foreach (var n in new[] { A, B, C }) w.Set(null, n);
            check("apagar todos no app com a cópia no lugar: saem da pasta, com backup de cada um", w.Push() && Stays(w) && new[] { one, two, three }.All(x => Backed(w, x)), Tell(w));
        }
        // Registro de uma versão anterior, sem a marca
        void Old(World w)
        {
            var index = Path.Combine(w.Dir, "privado", "external-banks.json"); var node = JsonNode.Parse(File.ReadAllText(index))!.AsObject();
            foreach (var f in node) foreach (var k in f.Value!.AsObject().Select(x => x.Key).Except(["Id", "Name", "Bookmark", "Files"]).ToArray()) f.Value!.AsObject().Remove(k);
            File.WriteAllText(index, node.ToJsonString()); if (Directory.Exists(w.Mirror)) foreach (var d in Directory.GetDirectories(w.Mirror)) Directory.Delete(d, true);
        }
        {
            var w = Three(); Old(w); w.Set(null, B); check("registro da versão anterior: a exclusão feita antes de atualizar vale", w.ReopenAndSync() && Stays(w, (A, one), (C, three)), Tell(w));
            Old(w); Vanish(w); check("registro da versão anterior e cópia sumida: volta da pasta", w.ReopenAndSync() && Stays(w, (A, one), (C, three)), Tell(w));
        }
    }

    // ---- Arquivo da pasta que não forma um Pokémon, com qualquer tamanho
    private static void Damaged(Func<string, int, byte[]> make, Make at, Action<string, bool, string> check)
    {
        byte[] old = make("ANTES", 220), now = make("DEPOIS", 220), outside = make("FORA", 220), next = make("VIZINHO", 220);
        byte[] Flip(int i) { var x = old.ToArray(); x[i] ^= 0x5A; return x; }
        var junk = new (string Name, byte[] Data)[]
        {
            ("começo novo com resto antigo (7)", [.. outside.AsSpan(0, 7), .. old.AsSpan(7)]), ("começo novo com resto antigo (74)", [.. outside.AsSpan(0, 74), .. old.AsSpan(74)]),
            ("um byte trocado", Flip(60)), ("só zeros", new byte[220]), ("só 0xFF", [.. Enumerable.Repeat((byte)0xFF, 220)]), ("de trás para a frente", [.. old.Reverse()]),
            ("fim em zeros", [.. outside.AsSpan(0, 90), .. new byte[130]]), ("cortado em 100", outside[..100]), ("vazio", []), ("maior que um Pokémon", [.. old, .. old]),
        };
        foreach (var (name, data) in junk)
        {
            var w = at((A, old), (B, next)); w.Remote.Get(A)!.Bytes = data;
            bool kept = !w.Push() && Same(w.Local(), old) && Same(w.Far(), data) && Writes(w) == 0 && w.Log.Last().Contains("incompletos");
            w.Remote.Get(A)!.Bytes = outside; check($"inválido na pasta ({name}): a cópia do app fica, a pasta não é tocada, e o que termina de chegar entra", kept && w.Push() && Stays(w, (A, outside), (B, next)), Tell(w));
            var v = at((A, old), (B, next)); v.Remote.Get(A)!.Bytes = data; v.Push();
            check($"inválido que continua assim na outra abertura ({name}): vai para os backups, e a pasta é refeita", v.ReopenAndSync() && Stays(v, (A, old), (B, next)) && (data.Length == 0 || Backed(v, data)), Tell(v));
            var e = at((A, old), (B, next)); e.Remote.Get(A)!.Bytes = data; e.Set(now);
            check($"inválido com o Pokémon editado no app ({name}): espera, e depois vale a edição", !e.Push() && Same(e.Far(), data) && Same(e.Local(), now) && e.ReopenAndSync() && Stays(e, (A, now), (B, next)) && (data.Length == 0 || Backed(e, data)), Tell(e));
            var d = at((A, old), (B, next)); d.Remote.Get(A)!.Bytes = data; d.Set(null);
            check($"inválido com o Pokémon apagado no app ({name}): não volta para o Bank", !d.Push() && d.Local() is null && Same(d.Far(), data) && d.ReopenAndSync() && Stays(d, (B, next)) && (data.Length == 0 || Backed(d, data)), Tell(d));
            // O arquivo do app se estragou no aparelho: a pasta não recebe o estrago
            var l = at((A, old), (B, next)); l.Set(data);
            check($"cópia do app estragada ({name}): volta da pasta, que não é tocada", l.Push() && Stays(l, (A, old), (B, next)) && Writes(l) == 0 && (data.Length == 0 || Backed(l, data)), Tell(l));
        }
        {
            var w = at((A, old)); w.Patience = TimeSpan.FromSeconds(30); w.Reopen(); w.Remote.Get(A)!.Bytes = junk[0].Data; bool all = true;
            for (int i = 0; i < 5; i++) all &= !w.Push() && Go(() => w.App.FlushAsync(TimeSpan.FromSeconds(5))) == BankFlush.Failed && Writes(w) == 0;
            check("na mesma abertura, tentativas seguidas (inclusive ao sair) não atropelam quem ainda está gravando", all && Same(w.Far(), junk[0].Data) && Same(w.Local(), old), Tell(w));
            w.App.Patience = TimeSpan.Zero; check("passado o tempo de espera, a pasta é refeita sem precisar reabrir", w.Push() && Stays(w, (A, old)), Tell(w));
            var v = at((A, old)); v.Push(); for (int i = 0; i < 3; i++) { v.Remote.Get(A)!.Bytes = [.. outside.AsSpan(0, 20 + 40 * i), .. new byte[200 - 40 * i]]; all &= !v.ReopenAndSync() && Writes(v) == 0; }
            v.Remote.Get(A)!.Bytes = outside; check("gravação de fora que avança entre as aberturas nunca é atropelada", all && v.ReopenAndSync() && Stays(v, (A, outside)), Tell(v));
        }
        // Vários de uma vez, cada um com a sua história
        {
            var w = at((A, old), (B, next), (C, now), ("d.pk5", make("D", 220)), ("e.pk5", make("E", 136)));
            w.Remote.Get(A)!.Bytes = junk[0].Data; w.Remote.Get(B)!.Bytes = outside; w.Remote.Remove(C); w.Set(null, "d.pk5"); var edited = make("E2", 220); w.Set(edited, "e.pk5"); var fresh = make("F", 220); w.Set(fresh, "f.pk5");
            bool first = !w.Push() && Same(w.Local(), old) && w.Both(outside, B) && w.Both(null, C) && w.Both(null, "d.pk5") && w.Both(edited, "e.pk5") && w.Both(fresh, "f.pk5");
            check("vários de uma vez: corrompido, trocado e apagado por fora, apagado, editado e novo no app", first && w.ReopenAndSync() && Stays(w, (A, old), (B, outside), ("e.pk5", edited), ("f.pk5", fresh)) && Backed(w, next) && Backed(w, now), Tell(w));
        }
    }

    // ---- Todos os formatos de arquivo, de caixa e de equipe
    private static void Formats(Make at, Action<string, bool, string> check)
    {
        PKM[] kinds = [new PK1(), new PK2(), new SK2(), new PK3(), new CK3(), new XK3(), new PK4(), new BK4(), new RK4(), new PK5(), new PK6(), new PK7(), new PB7(), new PK8(), new PA8(), new PB8(), new PK9(), new PA9()];
        foreach (var kind in kinds)
        {
            PKM Fill(uint seed) { var pk = kind.Clone(); pk.Species = 25; if (pk is PK5) pk.Version = GameVersion.B; if (pk.Format >= 3) { pk.PID = 0x1234567 * seed; pk.EncryptionConstant = 0x7654321 * seed; } pk.TID16 = (ushort)(1000 * seed); pk.EXP = 3000 * seed; pk.Move1 = 84; pk.IV_ATK = (int)seed; pk.RefreshChecksum(); return pk; }
            byte[] Party(uint seed) => CoreAdapter.GetEntityBytes(Fill(seed)); byte[] Box(uint seed) { var pk = Fill(seed); var x = new byte[pk.SIZE_STORED]; pk.WriteDecryptedDataStored(x); return x; }
            var name = "x." + kind.Extension; byte[] a = Party(1), b = Party(2), box = Box(3); int head = kind is PK3 ? 30 : 8; bool sum = kind.Format >= 3 && kind is not (CK3 or XK3);
            World Start(byte[] data) => at((name, data));
            bool Is(World w, byte[] data) => w.Both(data, name) && w.Marks == 0;
            // De propósito: outra versão, e a mesma troca entre tamanho de equipe e de caixa, nos dois sentidos
            var w = Start(a); bool ok = true; foreach (var x in new[] { b, box, a, Box(1), b }) { var was = w.Local(name)!; w.Remote.Get(name)!.Bytes = x; ok &= w.Push() && Is(w, x) && Backed(w, was); w.Set(was, name); ok &= w.Push() && Is(w, was); w.Set(x, name); ok &= w.ReopenAndSync() && Is(w, x); }
            check($".{kind.Extension}: trocas válidas entre equipe ({a.Length}) e caixa ({box.Length}) valem nos dois sentidos", ok, w.Sizes(name));
            var bad = new List<string>();
            foreach (var (what, junk) in new (string, byte[])[] { ("zeros", new byte[a.Length]), ("cortado", b[..(box.Length / 2)]), ("mistura", [.. b.AsSpan(0, head), .. a.AsSpan(head)]), ("byte trocado", [.. a.Select((x, i) => i == box.Length / 2 ? (byte)(x ^ 0x5A) : x)]) })
            {
                var v = Start(a); v.Remote.Get(name)!.Bytes = junk; bool done = v.Push(); if (Same(junk, a)) continue;
                // Sem checksum não dá para saber que a mistura está errada: ela entra, e a versão do app fica nos backups.
                bool blind = !sum && what is "mistura" or "byte trocado" && !sum;
                bool right = blind ? Backed(v, a) || Same(v.Local(name), a) : !done && Same(v.Local(name), a) && Writes(v) == 0 && v.ReopenAndSync() && Is(v, a) && Backed(v, junk);
                if (!right) bad.Add($"{what}: {v.Sizes(name)}, {v.Log.LastOrDefault()}");
            }
            check($".{kind.Extension}: {(sum ? "corrompido não substitui a cópia do app" : "sem checksum, a versão do app nunca se perde")}", bad.Count == 0, string.Join(" / ", bad));
        }
    }

    // ---- Esperar antes de sair só diz que terminou quando terminou
    private static void Leaving(Func<string, int, byte[]> make, Make at, Action<string, bool, string> check)
    {
        byte[] old = make("ANTES", 220), now = make("DEPOIS", 220), late = make("TARDE", 220); var limit = TimeSpan.FromSeconds(10);
        // Uma sincronização de abertura parada em cada passo; a saída começa a esperar ali, e a pessoa ainda edita.
        foreach (var fail in new[] { false, true }) foreach (var edit in new[] { false, true })
        {
            var bad = new List<string>(); int steps = 1;
            for (int here = 1; here <= steps; here++)
            {
                var w = at((A, old), (B, old)); w.Set(now); w.Reopen(); w.Mirror = w.App.LocalPaths.First(); int n = 0, open = 0, most = 0; var block = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var hit = new TaskCompletionSource();
                w.Remote.Step = async s => { int k = Interlocked.Increment(ref n); if (s == "a.pk5 abrir") most = Math.Max(most, Interlocked.Increment(ref open)); if (s == "a.pk5 gravou tudo") Interlocked.Decrement(ref open); if (k == here) { hit.TrySetResult(); await block.Task; if (fail) { if (s == "a.pk5 abrir" || s.StartsWith("a.pk5 gravou") && s != "a.pk5 gravou tudo") Interlocked.Decrement(ref open); throw new IOException("caiu"); } } };
                var sync = Task.Run(() => w.App.SyncAllAsync(w.Provider)); if (Task.WhenAny(hit.Task, sync).Wait(limit) && !hit.Task.IsCompleted) break;
                var leave = Task.Run(() => w.App.FlushAsync(limit)); var twice = Task.Run(() => w.App.FlushAsync(limit)); Thread.Sleep(5); if (edit) w.Set(late); bool early = leave.IsCompleted; block.SetResult();
                Task.WaitAll(sync, leave, twice); steps = Math.Max(steps, Math.Min(n, 40)); var want = edit ? late : now;
                foreach (var result in new[] { leave.Result, twice.Result }) if (early || result == BankFlush.Done != Same(w.Far(), want) || !fail && result != BankFlush.Done) { bad.Add($"passo {here}: {result}, {Tell(w)}"); break; }
                if (most > 1) bad.Add($"passo {here}: {most} gravações ao mesmo tempo"); if (!Same(w.Local(), want)) bad.Add($"passo {here}: a cópia do app mudou");
            }
            check($"sair com a sincronização da abertura parada em cada um dos {steps} passos{(fail ? ", e ela falha" : "")}{(edit ? ", com uma edição no meio" : "")}: “pronto” só com a pasta em dia", bad.Count == 0 && steps > 8, string.Join(" / ", bad.Take(3)));
        }
        {
            var w = at((A, old)); w.Set(now); w.Reopen(); w.Mirror = w.App.LocalPaths.First(); var f = w.Remote.Get(A)!;
            check("mudança que nunca entrou na fila (o app fechou antes): sair a leva", Go(() => w.App.FlushAsync(limit)) == BankFlush.Done && Stays(w, (A, now)), Tell(w));
            w.Set(old); f.ReadOnly = true; w.Reopen(); check("idem, com a pasta recusando: não diz que está pronto", Go(() => w.App.FlushAsync(limit)) == BankFlush.Failed && Same(w.Local(), old), Tell(w)); f.ReadOnly = false;
            w.Set(null); w.Reopen(); check("idem, com um Pokémon apagado no app", Go(() => w.App.FlushAsync(limit)) == BankFlush.Done && Stays(w), Tell(w));
        }
        foreach (var how in new[] { "ler", "abrir", "listar" })
        {
            var w = at((A, old)); w.Set(now); var never = new TaskCompletionSource(); w.Remote.Step = s => s.EndsWith(how) ? never.Task : Task.CompletedTask; var clock = System.Diagnostics.Stopwatch.StartNew();
            var got = Go(() => w.App.FlushAsync(TimeSpan.FromMilliseconds(300))); var again = Go(() => w.App.FlushAsync(TimeSpan.FromMilliseconds(300)));
            check($"provedor que não responde ao {how}: desiste no prazo, duas vezes, com a cópia intacta", got == BankFlush.TimedOut && again == BankFlush.TimedOut && clock.ElapsedMilliseconds is > 500 and < 4000 && Same(w.Local(), now), $"{got}, {again}, {clock.ElapsedMilliseconds} ms");
            w.Remote.Step = null; never.SetResult(); check($"provedor que volta a responder ({how}): termina", Go(() => w.App.FlushAsync(limit)) == BankFlush.Done && Stays(w, (A, now)), Tell(w));
        }
        {
            var w = at((A, old), (B, old)); w.Remote.Silent = true;
            check("lista vazia sem erro (permissão revogada): nada sai do Bank, na mesma sessão e reabrindo", !w.Push() && !w.ReopenAndSync() && !w.ReopenAndSync() && Same(w.Local(), old) && Same(w.Local(B), old) && w.Log.Last().Contains("apareceu vazia"), Tell(w));
            check("lista vazia sem erro e nada mudado no app: sair não pergunta", Go(() => w.App.FlushAsync(limit)) == BankFlush.Done, Tell(w)); w.Set(now);
            check("lista vazia sem erro com uma mudança no app: não diz que chegou", Go(() => w.App.FlushAsync(limit)) == BankFlush.Failed && Same(w.Local(), now), Tell(w)); w.Set(null, B); w.Push(); w.Remote.Silent = false;
            check("quando o acesso volta, a edição e a exclusão feitas no app chegam", w.ReopenAndSync() && Stays(w, (A, now)), Tell(w));
            var v = at((A, old), (B, now)); v.Remote.Silent = true; v.Reopen(); v.Push(); v.App.Remove(v.Mirror);
            check("remover uma pasta que não foi vista em dia guarda tudo nos backups", !Directory.Exists(v.Mirror) && Backed(v, old) && Backed(v, now), "");
            var x = at((A, old)); x.Remote.Undated = true; x.Set(null); check("provedor que não informa a data da pasta: apagar o último Pokémon termina", x.Push() && Stays(x), Tell(x));
            var y = at((A, old)); y.Remote.Undated = true; y.Remote.Files.Clear(); check("idem, e a pasta apareceu vazia: na dúvida os Pokémon ficam no app, com aviso", !y.Push() && !y.ReopenAndSync() && Same(y.Local(), old) && y.Log.Last().Contains("apareceu vazia"), Tell(y));
            var z = at((A, old)); z.Remote.Undated = true; z.Set(null); z.Remote.Step = s => s == "a.pk5 apagou" ? throw new IOException("caiu") : Task.CompletedTask; z.Push(); z.Remote.Step = null; check("idem, e o app caiu logo depois de apagar o último: a próxima abertura termina", z.ReopenAndSync() && Stays(z), Tell(z));
            var u = at((A, old), (B, now)); u.Remote.Files.Clear(); check("pasta esvaziada de propósito por fora: sai do Bank, com backup", u.Push() && Stays(u) && Backed(u, old) && Backed(u, now), Tell(u));
        }
        {
            var w = at((A, old)); w.Remote.Rename = n => n + ".bin"; w.Set(now, B);
            check("provedor que troca o nome do arquivo novo: é falha, o Pokémon fica no app e não sobra arquivo vazio", !w.Push() && !w.ReopenAndSync() && Same(w.Local(B), now) && w.Remote.Files.Count == 1, Tell(w));
            w.Remote.Rename = null; check("com o nome certo, chega", w.ReopenAndSync() && Stays(w, (A, old), (B, now)), Tell(w));
        }
    }

    // ---- Registro das pastas ausente, ilegível ou antigo
    private static void Index(Func<string, int, byte[]> make, Make at, Action<string, bool, string> check)
    {
        byte[] old = make("ANTES", 220), now = make("DEPOIS", 220), third = make("TERCEIRO", 220);
        foreach (var (how, text) in new (string, string?)[] { ("ausente", null), ("vazio", ""), ("com zeros", new string('\0', 300)), ("cortado", "{\"abc\":{\"Id\":\"abc\",\"Na"), ("nulo", "null"), ("de outro tipo", "[1,2]"), ("com a pasta nula", "{\"abc\":null}"), ("sem os campos", "{\"abc\":{\"Files\":null}}") })
        {
            var w = at((A, old), (B, third)); w.Set(now); var index = Path.Combine(w.Dir, "privado", "external-banks.json");
            if (text is null) File.Delete(index); else File.WriteAllText(index, text);
            var mirror = w.Mirror; w.Reopen(); w.Mirror = mirror; w.Log.Clear(); Go(async () => { await w.App.SyncAllAsync(w.Provider); return 0; });
            bool said = how == "nulo" || w.Log.Any(l => l.Contains("se perdeu")); bool safe = Same(w.Local(), now) && Same(w.Local(B), third) && Same(w.Far(), old) && Same(w.Far(B), third) && Writes(w) == 0;
            check($"registro {how}: o app abre, avisa, e nenhum dos lados muda", said && safe && !w.Push() && (text is null || how == "nulo" || Directory.GetFiles(Path.GetDirectoryName(index)!, "*.invalido").Length == 1), Tell2(w));
            w.App.Remove(mirror); bool stays = Same(w.Local(), now); w.Mirror = Go(() => w.App.AddAsync(w.Provider))!;
            check($"registro {how}: adicionar a pasta de novo junta os dois lados, e a edição do app fica ao lado", stays && Stays(w, (A, old), (B, third), ("a (2).pk5", now)) && Backed(w, now), Tell(w));
        }
        {
            var w = at((A, old), (B, third)); var index = Path.Combine(w.Dir, "privado", "external-banks.json"); var node = JsonNode.Parse(File.ReadAllText(index))!.AsObject(); node["ruim"] = JsonNode.Parse("{\"Id\":\"ruim\",\"Files\":[]}"); File.WriteAllText(index, node.ToJsonString()); w.Set(now);
            check("registro com uma pasta ilegível: as outras continuam sincronizando", w.ReopenAndSync() && Stays(w, (A, now), (B, third)), Tell(w));
        }
        // Registro de um momento anterior, depois de editar, apagar e criar: nenhuma versão some
        foreach (var how in new[] { "edição", "exclusão no app", "exclusão por fora", "Pokémon novo", "mudança de fora", "gravação cortada" })
        {
            var w = at((A, old), (B, third)); var index = Path.Combine(w.Dir, "privado", "external-banks.json"); var before = File.ReadAllBytes(index); byte[]? want = now; var name = A;
            switch (how)
            {
                case "edição": w.Set(now); w.Push(); break;
                case "exclusão no app": w.Set(null); w.Push(); want = null; break;
                case "exclusão por fora": w.Remote.Remove(A); w.Push(); want = null; break;
                case "Pokémon novo": name = C; w.Set(now, C); w.Push(); break;
                case "mudança de fora": w.Remote.Get(A)!.Bytes = now; w.Push(); break;
                case "gravação cortada": w.Set(now); w.Remote.Get(A)!.DieAfter = 100; w.Push(); w.Remote.Get(A)!.DieAfter = null; break;
            }
            File.WriteAllBytes(index, before); bool ok = w.ReopenAndSync() || w.ReopenAndSync();
            check($"registro antigo depois de {how}: nada se perde nem volta", ok && w.Both(want, name) && w.Both(third, B) && w.ReopenAndSync() && w.ReopenAndSync() && w.Both(want, name) && w.Marks == 0, Tell(w));
        }
        static string Tell2(World w) => $"app {w.Local()?.Length}, pasta {w.Far()?.Length}, {string.Join(" | ", w.Log)}";
    }

    // ---- Mudanças dos dois lados no meio da sincronização, em cada passo
    private static void During(Func<string, int, byte[]> make, Make at, Action<string, bool, string> check)
    {
        byte[] old = make("ANTES", 220), now = make("DEPOIS", 220), outside = make("FORA", 220), typed = make("DIGITADO", 220), next = make("VIZINHO", 220);
        foreach (var (what, start) in new (string, Action<World>)[] { ("sem mudança", _ => { }), ("gravar", w => w.Set(now)), ("apagar", w => w.Set(null)), ("receber", w => w.Remote.Get(A)!.Bytes = now), ("reparar", w => { w.Set(now); w.Remote.Get(A)!.DieAfter = 100; w.Push(); w.Remote.Get(A)!.DieAfter = null; }), ("criar", w => { w.Remote.Remove(A); w.Push(); w.Set(now); }) })
            foreach (var (who, change) in new (string, Action<World>)[]
            {
                ("de fora", w => { if (w.Remote.Get(A) is { } f) f.Bytes = outside; else w.Remote.Add(A, outside); }),
                ("de fora, apagando", w => w.Remote.Remove(A)), ("no app", w => { if (Directory.Exists(w.Mirror)) w.Set(typed); }), ("no app, apagando", w => w.Set(null)),
            })
            {
                var bad = new List<string>(); int steps = 0;
                for (int here = 0; here <= steps; here++) // 0: só conta os passos
                {
                    var w = at((A, old), (B, next)); start(w); int n = 0; byte[]? had = null, mine = null; var step = "";
                    w.Remote.Step = s => { if (++n == here) { step = s; had = w.Far(); mine = w.Local(); change(w); } return Task.CompletedTask; };
                    w.Push(); steps = Math.Max(steps, Math.Min(n, 40)); w.Remote.Step = null; if (step == "") continue;
                    // Entre reler e abrir para gravar (ou apagar) não há como o app ver a mudança de fora: o provedor não oferece uma troca condicional.
                    bool blind = who.StartsWith("de fora") && (step.StartsWith("a.pk5 abrir") || step.StartsWith("a.pk5 gravou") || step.StartsWith("a.pk5 apag") || step is "criar" or "criou");
                    bool settled = (w.ReopenAndSync() || w.ReopenAndSync()) && Same(w.Local(), w.Far()) && w.Both(next, B) && w.Marks == 0; var got = w.Local();
                    bool Known(byte[]? x) => x is null || Same(got, x) || Backed(w, x);
                    bool safe = blind || who switch { "de fora" => Known(outside), "de fora, apagando" => got is null || Same(got, old) || Same(got, now), "no app" => Known(typed), _ => got is null || Same(got, old) || Same(got, now) };
                    // Nada estragado, e a versão que a pessoa deixou no app só some se outra tomou o lugar, com backup
                    bool whole = got is null || new[] { old, now, outside, typed }.Any(x => Same(x, got)); if (who == "no app" && !Same(got, typed) && !Backed(w, typed)) safe = false;
                    if (!settled || !safe || !whole) bad.Add($"passo {here} “{step}”: {Tell(w)}");
                }
                check($"{what}, com mudança {who} em cada um dos {steps} passos: nada se perde nem se mistura", bad.Count == 0 && steps >= 3, $"{bad.Count}: {string.Join(" / ", bad.Take(3))}");
            }
    }

    // ---- Tudo junto, ao acaso: cópia que some, lista vazia, corrompidos do mesmo tamanho, registro antigo, cortes e mudanças de fora
    private static void Chaos(string dir, Func<string, int, byte[]> make, Action<string, bool, string> check)
    {
        byte[][] pool = [.. Enumerable.Range(0, 6).Select(i => make("Q" + i, i % 2 == 0 ? 220 : 136))]; string[] names = [A, B, C]; const int runs = 400;
        var errors = new System.Collections.Concurrent.ConcurrentBag<string>(); int heals = 0;
        Parallel.For(0, runs, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 2, 6) }, seed =>
        {
            var r = new Random(7000 + seed); var story = new List<string>(); var w = new World(Path.Combine(dir, "caos", seed.ToString()), $"content://test/tree/k{seed}").Start((A, pool[0]), (B, pool[1]), (C, pool[2]));
            // Tudo o que já existiu desde a última vez em dia. Uma versão da pasta só pode sair dela pela mão de alguém (editou ou apagou aquele nome).
            var ever = names.ToDictionary(n => n, n => new List<byte[]> { w.Far(n)! }); var touched = new HashSet<string>(); var typed = new List<(string Name, byte[] Data)>(); var spoiled = new Dictionary<string, byte[]>();
            void Fail(string why) => errors.Add($"semente {seed}: {why} | {string.Join(", ", story)} | {Tell(w)}");
            bool Heal()
            {
                w.Remote.Silent = false; w.Remote.Step = null; foreach (var f in w.Remote.Files) { f.DieAfter = null; f.ReadOnly = false; f.OnDelete = null; f.KeepTail = false; f.BrokenRead = false; } Interlocked.Increment(ref heals);
                if (!w.Push() && !w.Push()) { Fail("a pasta sadia não sincronizou"); return false; }
                foreach (var n in names)
                {
                    var got = w.Local(n); if (!Same(got, w.Far(n))) { Fail($"{n} diferente nos dois lados"); return false; }
                    if (got is null && ever[n].Count > 0 && !touched.Contains(n)) { Fail($"{n} sumiu sem ninguém apagar"); return false; }
                    if (got is not null && !ever[n].Any(x => Same(x, got))) { Fail($"{n} tem {got.Length} bytes que ninguém gravou"); return false; }
                    foreach (var x in ever[n]) if (!Same(x, got) && !touched.Contains(n)) { Fail($"{n} trocou de versão sozinho"); return false; }
                }
                // O que a pessoa gravou no app está nos dois lados, nos backups, ou foi trocado por ela mesma depois
                foreach (var (n, x) in typed) if (!Directory.GetFiles(w.Mirror).Any(f => Same(File.ReadAllBytes(f), x)) && !Backed(w, x)) { Fail($"{n}: a edição do app sumiu sem backup"); return false; }
                if (w.Marks != 0) { Fail("marca esquecida"); return false; }
                touched.Clear(); typed.Clear(); spoiled.Clear(); foreach (var n in names) ever[n] = w.Local(n) is { } x ? [x] : []; return true;
            }
            for (int step = 0; step < 12; step++)
            {
                var n = names[r.Next(3)];
                switch (r.Next(12))
                {
                    case 0 or 1: { var x = pool[r.Next(6)]; typed.RemoveAll(t => t.Name == n); w.Set(x, n); ever[n].Add(x); touched.Add(n); typed.Add((n, x)); story.Add("edita " + n); break; }
                    case 2: typed.RemoveAll(t => t.Name == n); if (Directory.Exists(w.Mirror)) File.Delete(w.At(n)); touched.Add(n); story.Add("apaga " + n); break;
                    case 3: { var x = pool[r.Next(6)]; if (w.Remote.Get(n) is { } f) f.Bytes = x; else w.Remote.Add(n, x); ever[n].Add(x); touched.Add(n); story.Add("muda por fora " + n); break; }
                    case 4: { if (w.Remote.Get(n) is { Bytes.Length: > 100 } f && pool.Any(x => Same(x, f.Bytes))) { var x = f.Bytes.ToArray(); x[r.Next(8, 130)] ^= 0x11; if (w.Local(n) is not null) { f.Bytes = x; spoiled[n] = x; } } story.Add("estraga por fora " + n); break; }
                    case 5: // o que não tinha ido, e não estava no registro, vai junto; e de um arquivo estragado por fora não sobra outra versão
                        Vanish(w); typed.Clear(); story.Add("some a cópia"); foreach (var (k, x) in spoiled) if (Same(w.Far(k), x)) { ever[k].Add(x); touched.Add(k); }
                        break;
                    case 6: w.Remote.Silent = true; w.Push(); w.Remote.Silent = false; story.Add("lista vazia"); break;
                    case 7: foreach (var f in w.Remote.Files) { f.KeepTail = r.Next(2) == 0; f.DieAfter = r.Next(5) switch { 0 => 0, 1 => 136, _ => r.Next(136) }; } w.Push(); foreach (var f in w.Remote.Files) f.DieAfter = null; story.Add("corta"); break;
                    case 8: w.Reopen(); story.Add("reabre"); break;
                    case 9: w.Remote.Remove(n); touched.Add(n); story.Add("apaga por fora " + n); break;
                    case 10: { int left = r.Next(1, 20); w.Remote.Step = _ => --left == 0 ? throw new IOException("caiu") : Task.CompletedTask; w.Push(); w.Remote.Step = null; story.Add("cai no meio"); break; }
                    case 11: story.Add("sincroniza"); if (!Heal()) return; break;
                }
            }
            story.Add("fim"); if (!Heal()) return; int writes = Writes(w);
            if (!w.ReopenAndSync() || !w.ReopenAndSync() || Writes(w) != writes) Fail("sincronizar de novo mudou alguma coisa");
        });
        check($"{runs} sequências sorteadas com cópia que some, lista vazia e corrompidos: nada se perde, se mistura ou volta sozinho", errors.IsEmpty && heals > runs, $"{errors.Count} erradas em {heals}; {string.Join(" || ", errors.OrderBy(x => x.Length).Take(3))}");
    }
}
