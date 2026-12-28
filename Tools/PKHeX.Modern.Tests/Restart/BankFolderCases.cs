// Bank em pasta externa: gravação interrompida, reparo, conflito e reabertura do app.
// Cada caso confere os bytes dos dois lados. Nas interrupções de verdade, outro processo sincroniza e é morto no meio.
using System.Diagnostics;
using System.Reflection;
using Avalonia.Platform.Storage;
using PKHeX.Core;
using PKHeX.Modern.Services;

static partial class BankFolderCases
{
    public const string ChildArg = "--bank-child";
    private const string A = "a.pk5", Uri = "content://test/tree/disco";

    /// <summary>Uma pasta do provedor com a cópia do app. Tudo fora da thread da interface: a sincronização não depende dela.</summary>
    private sealed class World
    {
        public readonly string Dir; public readonly FakeFolder Remote; public readonly IStorageProvider Provider; public readonly List<string> Log = [];
        public MobileBankFolders App;
        public string Mirror = "";
        public World(string dir, string uri)
        {
            Dir = dir; Remote = new FakeFolder(uri, "Pasta");
            Provider = DispatchProxy.Create<IStorageProvider, ProviderProxy>(); ((ProviderProxy)(object)Provider).Folder = Remote.Handle;
            App = Open();
        }
        private MobileBankFolders Open() => new(Path.Combine(Dir, "privado"), t => { lock (Log) Log.Add(t); }) { Provider = () => Provider, Patience = Patience };
        /// <summary>Quanto um arquivo suspeito precisa ficar igual na mesma abertura do app (os casos que conferem a espera usam o padrão).</summary>
        public TimeSpan Patience = TimeSpan.Zero;
        /// <summary>O app fecha e abre de novo: só o que está no disco continua.</summary>
        public void Reopen() { App = Open(); Mirror = App.LocalPaths.FirstOrDefault() ?? Mirror; }
        public World Start(params (string Name, byte[] Data)[] files) { foreach (var (n, d) in files) Remote.Add(n, d); Mirror = Go(() => App.AddAsync(Provider))!; return this; }
        public bool Push() => Go(() => App.PushAsync(Mirror, Provider));
        public bool ReopenAndSync() { Reopen(); return Push(); }
        public byte[]? Local(string n = A) => File.Exists(At(n)) ? File.ReadAllBytes(At(n)) : null;
        public byte[]? Far(string n = A) => Remote.Get(n)?.Bytes;
        public void Set(byte[]? data, string n = A) { Directory.CreateDirectory(Mirror); if (data is null) File.Delete(At(n)); else File.WriteAllBytes(At(n), data); }
        public string At(string n) => Path.Combine(Mirror, n);
        /// <summary>Os dois lados com exatamente este conteúdo (nulo = sem o arquivo).</summary>
        public bool Both(byte[]? data, string n = A) => Same(Local(n), data) && Same(Far(n), data);
        public IEnumerable<byte[]> Backups => Directory.Exists(BackupRoot) ? Directory.GetFiles(BackupRoot, "*", SearchOption.AllDirectories).Select(File.ReadAllBytes) : [];
        private string BackupRoot => Path.Combine(Path.GetDirectoryName(SaveBackup.Folder)!, "external-bank-conflicts", Path.GetFileName(Path.GetDirectoryName(Mirror)!));
        public string Sizes(string n = A) => $"app {Local(n)?.Length.ToString() ?? "-"}, pasta {Far(n)?.Length.ToString() ?? "-"}";
        public int Marks => System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir, "privado", "external-banks.json"))).RootElement.EnumerateObject().Sum(f => f.Value.TryGetProperty("Writing", out var w) ? w.EnumerateObject().Count() : 0);

        public void SaveTo(string dir)
        {
            Directory.CreateDirectory(dir);
            foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
            foreach (var f in Remote.Files.ToArray()) File.WriteAllBytes(Path.Combine(dir, f.Name), f.Bytes);
        }
        public static World Load(string dir, string? uri = null)
        {
            var w = new World(dir, uri ?? Uri); w.Mirror = w.App.LocalPaths.First();
            foreach (var f in Directory.GetFiles(Path.Combine(dir, "pasta"))) w.Remote.Add(Path.GetFileName(f), File.ReadAllBytes(f));
            return w;
        }
    }

    private static T Go<T>(Func<Task<T>> run) { var t = Task.Run(run); return t.Wait(TimeSpan.FromSeconds(30)) ? t.Result : throw new TimeoutException(); }
    private static bool Same(byte[]? a, byte[]? b) => a is null || b is null ? a is null && b is null : a.AsSpan().SequenceEqual(b);
    private static void Copy(string from, string to)
    {
        foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories)) { var t = Path.Combine(to, Path.GetRelativePath(from, f)); Directory.CreateDirectory(Path.GetDirectoryName(t)!); File.Copy(f, t, true); }
        Directory.CreateDirectory(Path.Combine(to, "pasta"));
    }

    /// <summary>Sincroniza uma vez sobre uma pasta que fica no disco e, no passo pedido, morre sem fechar nada.</summary>
    public static async Task<int> ChildAsync(string[] args)
    {
        var dir = args[1]; int at = int.Parse(args[2]), n = 0;
        SaveBackup.Folder = Path.Combine(dir, "app", "backups");
        var w = World.Load(dir);
        // Também morre entre os passos no aparelho: registro das pastas, temporários e a troca de cada arquivo.
        SafeFile.Checkpoint = what => w.Remote.Step!("no aparelho: " + what);
        w.Remote.Step = what =>
        {
            w.SaveTo(Path.Combine(dir, "pasta"));
            if (++n == at) { File.WriteAllText(Path.Combine(dir, "passo.txt"), what); Process.GetCurrentProcess().Kill(); Thread.Sleep(Timeout.Infinite); }
            return Task.CompletedTask;
        };
        var ok = await w.App.PushAsync(w.Mirror, w.Provider);
        w.SaveTo(Path.Combine(dir, "pasta"));
        Console.WriteLine($"{(ok ? "fim" : "falhou")} {n}");
        return 0;
    }

    private static string RunChild(string dir, int at)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath!, [ChildArg, dir, at.ToString()]) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(info)!; var text = p.StandardOutput.ReadToEnd(); p.WaitForExit();
        return text.Trim();
    }

    public static void Run(string dir, Func<string, int, byte[]> make, Action<string, bool, string> check)
    {
        byte[] old = make("ANTES", 220), now = make("DEPOIS", 220), third = make("TERCEIRO", 220), outside = make("FORA", 220);
        int made = 0; var gate = new object();
        World Fresh(params (string, byte[])[] files) { int id; lock (gate) id = ++made; return new World(Path.Combine(dir, "casos", id.ToString()), $"content://test/tree/caso{id}").Start(files.Length == 0 ? [(A, old)] : files); }
        void Check(string name, bool ok, string detail = "") { lock (gate) check(name, ok, detail); }
        // Uma gravação que para em cut bytes. Sem cortar o arquivo ao abrir (KeepTail), o resto do conteúdo anterior fica.
        World Cut(int cut, bool tail = false, byte[]? data = null)
        {
            var w = Fresh(); var f = w.Remote.Get(A)!; f.KeepTail = tail; f.DieAfter = cut; w.Set(data ?? now);
            if (w.Push()) Check($"cenário: corte em {cut}", false, "a gravação deveria falhar"); f.DieAfter = null; return w;
        }
        // Duas sincronizações depois da recuperação não mudam nem gravam mais nada.
        bool Settled(World w, byte[]? data, string n = A)
        {
            if (!w.Both(data, n) || w.Marks != 0) return false;
            int writes = w.Remote.Files.Sum(f => f.Writes);
            return w.Push() && w.ReopenAndSync() && w.Both(data, n) && w.Marks == 0 && w.Remote.Files.Sum(f => f.Writes) == writes;
        }

        // 136 bytes de um .pk5 de 220 ainda são um Pokémon válido (o formato de caixa): só o que foi anotado diz que é um pedaço.
        var many = new ParallelOptions { MaxDegreeOfParallelism = 6 };
        Parallel.ForEach([(0, false), (1, false), (100, false), (136, false), (219, false), (1, true), (100, true), (136, true), (180, true)], many, ((int, bool) one) =>
        {
            var (cut, tail) = one; var name = $"corte em {cut}{(tail ? " sem cortar o resto" : "")}";
            foreach (var reopen in new[] { false, true })
            {
                var how = reopen ? "reabrindo" : "na mesma sessão";
                bool Sync(World w) => reopen ? w.ReopenAndSync() : w.Push();
                var a = Cut(cut, tail); Check($"{name}, {how}: a mudança chega inteira", Sync(a) && Settled(a, now), a.Sizes());
                var b = Cut(cut, tail); b.Set(old); Check($"{name}, {how}: desfazer repara a pasta", Sync(b) && Settled(b, old), b.Sizes());
                b.Set(now); Check($"{name}, {how}: refazer depois do reparo", Sync(b) && Settled(b, now), b.Sizes());
                var c = Cut(cut, tail); c.Set(old); c.Set(now); Check($"{name}, {how}: desfazer e refazer antes de sincronizar", Sync(c) && Settled(c, now), c.Sizes());
                var d = Cut(cut, tail); d.Set(null); Check($"{name}, {how}: Pokémon apagado no app não volta", Sync(d) && Settled(d, null), d.Sizes());
                var e = Cut(cut, tail); e.Set(null); e.Set(old); Check($"{name}, {how}: desfazer a exclusão", Sync(e) && Settled(e, old), e.Sizes());
                var g = Cut(cut, tail); g.Remote.Get(A)!.Bytes = outside; Check($"{name}, {how}: mudança de fora vale, e a do app vai para os backups", Sync(g) && Settled(g, outside) && g.Backups.Any(x => Same(x, now)), g.Sizes());
                var h = Cut(cut, tail); h.Set(old); h.Remote.Get(A)!.Bytes = outside; Check($"{name}, {how}: mudança de fora depois de desfazer", Sync(h) && Settled(h, outside) && h.Backups.Any(x => Same(x, old)), h.Sizes());
                var i = Cut(cut, tail); i.Set(null); i.Remote.Get(A)!.Bytes = outside; Check($"{name}, {how}: mudança de fora depois de apagar no app", Sync(i) && Settled(i, outside), i.Sizes());
                var j = Cut(cut, tail); j.Set(old); j.Remote.Remove(A); Check($"{name}, {how}: o provedor perdeu o arquivo, a cópia do app fica", Sync(j) && Settled(j, old), j.Sizes());
            }
        });

        // Interrompida de novo durante o reparo, com qualquer combinação de cortes, e mais uma vez
        int bad = 0, broke = 0; var first = "";
        int[] cuts = [0, 1, 100, 136, 219];
        Parallel.ForEach(from one in cuts from two in cuts from three in new[] { 0, 136 } from tail in new[] { false, true } select (one, two, three, tail), many, x =>
        {
            var (one, two, three, tail) = x;
            var w = Cut(one, tail); w.Set(old); var f = w.Remote.Get(A)!;
            // Falha e continua marcado enquanto a pasta não tiver a cópia inteira (sem cortar o arquivo, ela às vezes já tem).
            bool Again(int cut) { f.DieAfter = cut; bool broken = !Same(w.Far(), old), done = w.ReopenAndSync(); if (broken) Interlocked.Increment(ref broke); return done == !broken && w.Marks == (broken ? 1 : 0) && Same(w.Local(), old); }
            bool right = Again(two) && Again(three); f.DieAfter = null;
            if (!(right && w.ReopenAndSync() && Settled(w, old))) lock (gate) { bad++; if (first == "") first = $"{one}/{two}/{three}{(tail ? " com resto" : "")}: {w.Sizes()}, marcas {w.Marks}"; }
        });
        Check("interrompida outra vez durante o reparo (100 combinações): a cópia fica, a falha aparece e a pasta se recupera", bad == 0 && broke >= 150, $"{bad} erradas, {broke} reparos cortados; {first}");

        // Provedor que recusa ou some
        foreach (var how in new[] { "somente leitura", "leitura negada", "sem acesso" })
        {
            var w = Cut(100); w.Set(old); var f = w.Remote.Get(A)!; var proxy = (ProviderProxy)(object)w.Provider;
            void Break(bool on) { if (how == "somente leitura") f.ReadOnly = on; else if (how == "leitura negada") f.BrokenRead = on; else proxy.Folder = on ? null : w.Remote.Handle; }
            Break(true); w.Reopen(); w.Log.Clear();
            bool refused = !w.Push() && !w.Push() && w.Log.Count == 2 && Same(w.Local(), old) && w.Marks == 1;
            Check($"{how}: falha avisada, cópia do app intacta e reparo ainda anotado", refused, w.Sizes());
            var flush = Go(() => w.App.FlushAsync(TimeSpan.FromSeconds(10)));
            Check($"{how}: esperar antes de sair não diz que está em dia", flush == BankFlush.Failed, flush.ToString());
            Break(false); flush = Go(() => w.App.FlushAsync(TimeSpan.FromSeconds(10)));
            Check($"{how}: nova tentativa repara", flush == BankFlush.Done && Settled(w, old), $"{flush}, {w.Sizes()}");
        }
        foreach (var how in new[] { "Refuse", "Ignore" })
        {
            var w = Cut(100); w.Set(null); var f = w.Remote.Get(A)!; f.OnDelete = how;
            Check($"exclusão não feita pelo provedor ({how}): não diz que deu certo, e nada volta para o Bank", !w.Push() && !w.ReopenAndSync() && w.Local() is null, w.Sizes());
            f.OnDelete = null; Check($"exclusão não feita ({how}): a próxima tentativa apaga", w.ReopenAndSync() && Settled(w, null), w.Sizes());
            var v = Fresh(); v.Set(null); v.Remote.Get(A)!.OnDelete = how; bool no = !v.Push() && !v.ReopenAndSync() && v.Local() is null; v.Remote.Get(A)!.OnDelete = null;
            Check($"exclusão de um arquivo inteiro não feita ({how}): idem", no && v.ReopenAndSync() && Settled(v, null), v.Sizes());
        }

        // Pokémon novo que não terminou de chegar, e vizinhos que não têm nada com isso
        {
            var w = Fresh((A, old), ("b.pk5", third)); w.Set(now, "c.pk5"); int n = 0;
            w.Remote.Step = what => ++n > 0 && what == "c.pk5 abrir" ? throw new IOException("caiu") : Task.CompletedTask;
            bool failed = !w.Push(); w.Remote.Step = null;
            Check("Pokémon novo interrompido ao criar: o arquivo vazio não entra no Bank", failed && w.Far("c.pk5") is { Length: 0 } && w.ReopenAndSync() && Settled(w, now, "c.pk5") && w.Both(old) && w.Both(third, "b.pk5") && w.Remote.Files.Count == 3 && Directory.GetFiles(w.Mirror).Length == 3);
        }
        // Remover a pasta da lista apaga a cópia do app: o que não chegou inteiro na pasta precisa sobreviver
        {
            var w = Cut(100); w.Set(old); var mirror = w.Mirror; w.App.Remove(mirror);
            Check("remover a pasta com um reparo pendente guarda a cópia boa nos backups", !Directory.Exists(mirror) && w.Backups.Any(x => Same(x, old)));
            var v = Fresh((A, old), ("b.pk5", third)); v.Set(now, "b.pk5"); v.App.Remove(v.Mirror);
            Check("remover a pasta guarda só o que não chegou lá", v.Backups.Count() == 1 && Same(v.Backups.Single(), now), $"{v.Backups.Count()}");
        }
        // Dois conflitos do mesmo arquivo no mesmo segundo não gravam um backup por cima do outro
        {
            var w = Fresh(); w.Set(now); w.Remote.Get(A)!.Bytes = outside; w.Push(); w.Set(third); w.Remote.Get(A)!.Bytes = old; w.Push();
            Check("dois conflitos seguidos guardam as duas versões do app", w.Backups.Any(x => Same(x, now)) && w.Backups.Any(x => Same(x, third)), $"{w.Backups.Count()} backups");
        }
        // Arquivo incompleto que não é nosso (outro app copiando): espera uma vez, não substitui a cópia do app e nada se perde
        foreach (var cut in new[] { 0, 1, 100 })
        {
            var w = Fresh(); w.Remote.Get(A)!.Bytes = outside[..cut];
            Check($"incompleto por fora em {cut}: a cópia do app fica e a sincronização não diz que terminou", !w.Push() && Same(w.Local(), old) && w.Remote.Get(A)!.Writes == 0, w.Sizes());
            w.Remote.Get(A)!.Bytes = outside; Check($"incompleto por fora em {cut}: quando termina, a mudança entra", w.ReopenAndSync() && Settled(w, outside), w.Sizes());
            var v = Fresh(); v.Remote.Get(A)!.Bytes = outside[..cut]; v.Push();
            Check($"incompleto por fora em {cut} que continua assim: a pasta recebe a cópia do app", v.ReopenAndSync() && Settled(v, old) && (cut == 0 || v.Backups.Any(x => Same(x, outside[..cut]))), v.Sizes());
        }
        // Marca de uma versão de teste anterior, sem o conteúdo da tentativa
        {
            var w = Cut(100); w.Set(old); var index = Path.Combine(w.Dir, "privado", "external-banks.json");
            var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(index))!.AsObject(); foreach (var f in node) foreach (var k in f.Value!.AsObject().Select(x => x.Key).Except(["Id", "Name", "Bookmark", "Files", "Writing"]).ToArray()) f.Value!.AsObject().Remove(k);
            File.WriteAllText(index, node.ToJsonString()); Check("marca no formato anterior: repara do mesmo jeito", w.ReopenAndSync() && Settled(w, old), w.Sizes());
        }

        Parallel.Invoke(() => Killed(dir, old, now, outside, Check), () => Shuffled(dir, make, Check));
    }

    /// <summary>O processo morre de verdade em cada passo do provedor; outra abertura continua do que ficou no disco.</summary>
    private static void Killed(string dir, byte[] old, byte[] now, byte[] outside, Action<string, bool, string> check)
    {
        string Prepare(string name, byte[]? local, byte[]? cutAt100 = null)
        {
            var home = Path.Combine(dir, "mortes", name); Directory.CreateDirectory(home);
            var w = new World(home, Uri).Start((A, old));
            if (cutAt100 is not null) { w.Set(cutAt100); w.Remote.Get(A)!.DieAfter = 100; w.Push(); }
            w.Set(local); w.SaveTo(Path.Combine(home, "pasta")); return home;
        }
        string Lose(string home) { foreach (var d in Directory.GetDirectories(Path.Combine(home, "privado", "external-banks"))) Directory.Delete(d, true); return home; }
        string Outside(string home) { File.WriteAllBytes(Path.Combine(home, "pasta", A), outside); return home; }
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 2, 8) };
        foreach (var (name, home, target) in new (string, string, byte[]?)[]
        {
            ("gravar", Prepare("gravar", now), now), ("reparar", Prepare("reparar", old, now), old), ("apagar", Prepare("apagar", null), null), ("apagar o pedaço", Prepare("pedaco", null, now), null),
            ("refazer a cópia que sumiu", Lose(Prepare("sumiu", old)), old), ("refazer a cópia que sumiu com uma gravação cortada", Lose(Prepare("sumiu2", now, now)), now), ("receber", Outside(Prepare("receber", old)), outside),
        })
        {
            string Clone(string to) { var t = home + "-" + to; Copy(home, t); return t; }
            var whole = RunChild(Clone("inteiro"), 0); int steps = whole.StartsWith("fim ") ? int.Parse(whole[4..]) : 0;
            var errors = new System.Collections.Concurrent.ConcurrentBag<string>(); int died = 0;
            Parallel.For(1, steps + 1, parallel, at =>
            {
                var killed = Clone(at.ToString()); RunChild(killed, at); var mark = Path.Combine(killed, "passo.txt");
                if (!File.Exists(mark)) { errors.Add($"passo {at}: não morreu"); return; }
                Interlocked.Increment(ref died); var step = File.ReadAllText(mark);
                // O que a pessoa faz ao voltar, e o que tem de sobrar dos dois lados
                foreach (var (what, local, far, expect) in new (string, byte[]?, byte[]?, byte[]?)[] { ("abrir", target, null, target), ("desfazer", old, null, old), ("refazer", now, null, now), ("apagar", null, null, null), ("mudar por fora", target, outside, outside) }.Where(x => x.Item1 is "abrir" or "mudar por fora" || name is not ("receber" or "refazer a cópia que sumiu" or "refazer a cópia que sumiu com uma gravação cortada")))
                {
                    var back = killed + "-" + what; Copy(killed, back); var w = World.Load(back);
                    if (what != "abrir") w.Set(local);
                    if (far is not null) { w.Remote.Remove(A); w.Remote.Add(A, far); }
                    bool ok = w.Push() && w.Both(expect) && w.ReopenAndSync() && w.ReopenAndSync() && w.Both(expect) && w.Marks == 0 && w.Remote.Files.Count == (expect is null ? 0 : 1);
                    if (!ok) errors.Add($"morto em “{step}” e depois {what}: {w.Sizes()}");
                }
            });
            check($"processo morto em cada um dos {steps} passos de {name}: abrir, desfazer, refazer, apagar e mudar por fora", steps > 2 && died == steps && errors.IsEmpty, $"{whole}; {errors.Count} erros; {string.Join(" / ", errors.Order().Take(6))}");
        }
    }

    /// <summary>
    /// Sequências sorteadas de edições, desfazer, exclusões, cortes, recusas, travamentos e reaberturas. Sem mudança de fora, a
    /// cópia do app é sempre o que a pessoa deixou nela; com mudança de fora, vale uma das duas e a outra está nos backups.
    /// </summary>
    private static void Shuffled(string dir, Func<string, int, byte[]> make, Action<string, bool, string> check)
    {
        byte[][] pool = [.. Enumerable.Range(0, 5).Select(i => make("P" + i, 220)), .. Enumerable.Range(0, 5).Select(i => make("P" + i, 136))];
        string[] names = [A, "b.pk5", "c.pk5"];
        foreach (var external in new[] { false, true })
        {
            const int runs = 400; var errors = new System.Collections.Concurrent.ConcurrentBag<string>(); int syncs = 0;
            Parallel.For(0, runs, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 2, 8) }, seed =>
            {
                var r = new Random(seed * 2 + (external ? 1 : 0)); var story = new List<string>();
                var w = new World(Path.Combine(dir, "sorteio", $"{external}-{seed}"), $"content://test/tree/s{external}{seed}").Start((A, pool[0]), ("b.pk5", pool[1]));
                var mine = new Dictionary<string, byte[]?> { [A] = pool[0], ["b.pk5"] = pool[1], ["c.pk5"] = null }; // o que a pessoa deixou no app
                var good = new Dictionary<string, byte[]?>(mine); // iguais nos dois lados na última sincronização inteira
                var arrived = names.ToDictionary(n => n, _ => new List<byte[]?>()); // o que estava na pasta quando alguém trocou ou apagou lá
                void Outside(string n) => arrived[n].Add(w.Far(n));
                var others = names.ToDictionary(n => n, _ => new List<byte[]?>()); // mudanças de fora desde então
                void Fail(string why) => errors.Add($"semente {seed}: {why} | {string.Join(", ", story)}");
                bool Heal()
                {
                    foreach (var f in w.Remote.Files) { f.DieAfter = null; f.ReadOnly = false; f.OnDelete = null; }
                    w.Remote.Step = null; Interlocked.Increment(ref syncs);
                    if (!w.Push() && !w.Push()) { Fail("a pasta sadia não sincronizou: " + w.Log.LastOrDefault()); return false; } // um arquivo incompleto de fora espera uma vez
                    foreach (var n in names)
                    {
                        var got = w.Local(n);
                        if (!Same(got, w.Far(n))) { Fail($"{n} diferente nos dois lados: {w.Sizes(n)}"); return false; }
                        if (got is not null && !pool.Any(p => Same(p, got))) { Fail($"{n} é um pedaço de {got.Length} bytes"); return false; }
                        if (Same(got, mine[n])) { }
                        else if (!others[n].Any(o => Same(o, got))) { Fail($"{n} não é o que ficou no app nem o de fora"); return false; }
                        else if (mine[n] is { } lost && !Same(lost, good[n]) && !arrived[n].Any(x => Same(lost, x)) && !w.Backups.Any(b => Same(b, lost))) { Fail($"{n}: a versão do app sumiu sem backup"); return false; }
                        mine[n] = good[n] = got; others[n].Clear(); arrived[n].Clear();
                    }
                    if (w.Marks != 0) { Fail("marca esquecida"); return false; }
                    return true;
                }
                for (int step = 0; step < 14; step++)
                {
                    var n = names[r.Next(3)];
                    switch (r.Next(external ? 12 : 9))
                    {
                        case 0 or 1: mine[n] = pool[r.Next(pool.Length)]; w.Set(mine[n], n); story.Add("edita " + n); break;
                        case 2: mine[n] = good[n]; w.Set(mine[n], n); story.Add("desfaz " + n); break;
                        case 3: mine[n] = null; w.Set(null, n); story.Add("apaga " + n); break;
                        case 4: w.Reopen(); story.Add("reabre"); break;
                        case 5: story.Add("sincroniza"); if (!Heal()) return; break;
                        case 6 or 7: // o provedor corta ou recusa
                        {
                            foreach (var f in w.Remote.Files) { f.KeepTail = r.Next(4) == 0; if (r.Next(3) == 0) f.ReadOnly = true; else f.DieAfter = r.Next(5) switch { 0 => 0, 1 => 1, 2 => 136, _ => r.Next(136) }; if (r.Next(3) == 0) f.OnDelete = r.Next(2) == 0 ? "Refuse" : "Ignore"; }
                            story.Add("falha"); w.Push(); foreach (var f in w.Remote.Files) { f.DieAfter = null; f.ReadOnly = false; f.OnDelete = null; f.KeepTail = false; }
                            break;
                        }
                        case 8: // o app para num passo qualquer e não volta (nem para fechar)
                        {
                            int left = r.Next(1, 25); var stuck = new TaskCompletionSource(); var hit = new TaskCompletionSource(); w.Remote.Step = _ => { if (--left > 0) return Task.CompletedTask; hit.TrySetResult(); return stuck.Task; };
                            var app = w.App; var mirror = w.Mirror; Task.WhenAny(Task.Run(() => app.PushAsync(mirror, w.Provider)), hit.Task).Wait(); w.Remote.Step = null; w.Reopen(); story.Add("morre"); break;
                        }
                        case 9 or 10: { Outside(n); var x = pool[r.Next(pool.Length)]; if (w.Remote.Get(n) is { } f) f.Bytes = x; else w.Remote.Add(n, x); others[n].Add(x); story.Add("muda por fora " + n); break; }
                        case 11: Outside(n); w.Remote.Remove(n); others[n].Add(null); story.Add("apaga por fora " + n); break;
                    }
                    if (!external) foreach (var k in names) if (!Same(w.Local(k), mine[k])) { Fail($"{k} mudou no app sozinho: {w.Sizes(k)}"); return; }
                }
                story.Add("fim"); if (!Heal()) return;
                int writes = w.Remote.Files.Sum(f => f.Writes);
                if (!w.ReopenAndSync() || !w.ReopenAndSync() || names.Any(k => !w.Both(mine[k], k)) || w.Remote.Files.Sum(f => f.Writes) != writes) Fail("sincronizar de novo mudou alguma coisa");
            });
            check($"{runs} sequências sorteadas {(external ? "com" : "sem")} mudança de fora: nada some, se repete ou volta", errors.IsEmpty && syncs > runs, $"{errors.Count} erradas em {syncs} sincronizações; {string.Join(" || ", errors.OrderBy(x => x.Length).Take(3))}");
        }
    }
}
