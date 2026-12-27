using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>Indicadores que nao deu para ler. Ficam fora das comparacoes: zero nao e o mesmo que "nao sei".</summary>
[Flags]
public enum SnapshotGaps { None = 0, PlayTime = 1, Money = 2, Dex = 4, Entities = 8, Badges = 16 }

/// <summary>Resumo de um save num momento: o que a linha do tempo compara.</summary>
public sealed record SaveSnapshot
{
    public DateTime When { get; init; }
    /// <summary>"opened" (aberto no app: mudanças vieram do jogo), "saved" (gravado pelo app) ou "backup" (ponto de partida tirado do backup).</summary>
    public string Kind { get; init; } = "opened";
    public int PlayMinutes { get; init; }
    public long Money { get; init; }
    public int Caught { get; init; }
    public int Pokemon { get; init; }
    /// <summary>Pokemon que o PKHeX nao reconhece (ROM modificada), contados a parte do <see cref="Pokemon"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Unknown { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public SnapshotGaps Gaps { get; init; }
    [JsonIgnore]
    public bool IsComplete => Gaps == SnapshotGaps.None;
    /// <summary>Espécies guardadas (equipe e caixas), sem repetir.</summary>
    public List<int> Species { get; init; } = [];
    /// <summary>Shinies guardados: "espécie:EC" (o EC identifica o Pokémon mesmo se mudar de caixa).</summary>
    public List<string> Shinies { get; init; } = [];
    /// <summary>Insígnias obtidas ("Unova: Bolt").</summary>
    public List<string> Badges { get; init; } = [];
}

/// <summary>Uma linha da linha do tempo: quando e o que mudou desde o resumo anterior.</summary>
public sealed record TimelineEntry(DateTime When, string Kind, IReadOnlyList<string> Changes, IReadOnlyList<ushort> NewShinies);

/// <summary>
/// Linha do tempo do save no Início: guarda um resumo (<see cref="SaveSnapshot"/>) cada vez que o save é aberto ou
/// gravado pelo app e mostra o que mudou entre um e outro (horas de jogo, Pokémon e espécies novas, shinies,
/// insígnias, Pokédex, dinheiro). Sem resumo anterior, o backup mais recente vira o ponto de partida.
/// Os resumos ficam em &lt;dados do app&gt;/timeline, um arquivo por save (pelo caminho), com os 40 mais recentes.
/// </summary>
public static class SaveTimeline
{
    private const int Keep = 40;

    /// <summary>Pasta dos resumos (ao lado dos backups; os testes isolam pelo <see cref="SaveBackup.Folder"/>).</summary>
    public static string Folder => Path.Combine(Path.GetDirectoryName(SaveBackup.Folder) ?? ".", "timeline");

    private sealed record Stored(string Path, List<SaveSnapshot> Snapshots);

    /// <param name="read">Equipe e caixas ja lidas (para nao decifrar o save duas vezes).</param>
    public static SaveSnapshot Capture(SaveFile sav, string kind = "opened", DateTime? when = null, CollectionRead? read = null)
    {
        var gaps = SnapshotGaps.None;
        T Try<T>(SnapshotGaps gap, string stage, Func<T> get, T none)
        {
            try { return get(); }
            catch (Exception ex) { gaps |= gap; CrashLog.Stage(stage, ex); return none; }
        }
        int minutes = Try(SnapshotGaps.PlayTime, "ler tempo de jogo", () => (sav.PlayedHours * 60) + sav.PlayedMinutes, 0);
        long money = Try(SnapshotGaps.Money, "ler dinheiro", () => (long)sav.Money, 0);
        int caught = Try(SnapshotGaps.Dex, "ler Pokédex", () => sav.HasPokeDex ? sav.CaughtCount : 0, 0);
        var species = new SortedSet<int>();
        var shinies = new List<string>();
        int count = 0, unknown = 0;
        read ??= CollectionReader.Read(sav);
        if (!read.IsComplete)
            gaps |= SnapshotGaps.Entities;
        foreach (var e in read.Entities)
        {
            if (CoreAdapter.IsUnknown(e.Pkm)) { unknown++; continue; }
            if (e.Pkm.IsEgg) continue;
            count++;
            species.Add(e.Pkm.Species);
            if (e.Pkm.IsShiny)
                shinies.Add($"{e.Pkm.Species}:{e.Pkm.EncryptionConstant:X8}{e.Pkm.PID:X8}");
        }
        var badges = Try(SnapshotGaps.Badges, "ler insígnias", () =>
        {
            var list = new List<string>();
            foreach (var g in TrainerExtras.GetBadges(sav))
                for (int i = 0; i < g.Names.Count; i++)
                    if (g.Get(i)) list.Add($"{g.Region}: {g.Names[i]}");
            return list;
        }, []);
        return new SaveSnapshot
        {
            When = when ?? DateTime.Now, Kind = kind, PlayMinutes = minutes, Money = money, Caught = caught, Pokemon = count,
            Species = [.. species], Shinies = shinies, Badges = badges, Unknown = unknown, Gaps = gaps,
        };
    }

    /// <summary>
    /// Registra o save aberto ou gravado e devolve a linha do tempo (mais nova primeiro). Um resumo igual ao anterior
    /// não entra de novo (abrir duas vezes sem jogar não cria linha), e uma leitura incompleta não vira progresso.
    /// </summary>
    public static IReadOnlyList<TimelineEntry> Record(string path, SaveFile sav, string kind = "opened")
    {
        var list = Load(path);
        if (list.Count == 0 && SeedFromBackup(path) is { } seed)
            list.Add(seed);
        var now = Capture(sav, kind);
        if (now.IsComplete && (list.Count == 0 || !Same(list[^1], now)))
        {
            list.Add(now);
            if (list.Count > Keep)
                list.RemoveRange(0, list.Count - Keep);
            Save(path, list);
        }
        return Build(list);
    }

    /// <summary>Linha do tempo já registrada, sem registrar nada.</summary>
    public static IReadOnlyList<TimelineEntry> Get(string path) => Build(Load(path));

    /// <summary>Quantos resumos este save tem (1 = só o primeiro, ainda sem comparação).</summary>
    public static int Count(string path) => Load(path).Count;

    private static IReadOnlyList<TimelineEntry> Build(List<SaveSnapshot> list)
    {
        var entries = new List<TimelineEntry>();
        for (int i = list.Count - 1; i >= 1; i--)
        {
            var (changes, shinies) = Diff(list[i - 1], list[i]);
            if (changes.Count > 0)
                entries.Add(new TimelineEntry(list[i].When, list[i].Kind, changes, shinies));
        }
        return entries;
    }

    /// <summary>O que mudou de <paramref name="a"/> para <paramref name="b"/>, em frases curtas.</summary>
    public static (List<string> Changes, List<ushort> NewShinies) Diff(SaveSnapshot a, SaveSnapshot b)
    {
        var changes = new List<string>();
        int played = b.PlayMinutes - a.PlayMinutes;
        if (played > 0)
            changes.Add(played >= 60 ? $"+{played / 60}h{played % 60:00} de jogo" : $"+{played} min de jogo");
        var newShinies = b.Shinies.Except(a.Shinies).Select(s => ushort.Parse(s[..s.IndexOf(':')])).ToList();
        foreach (var sp in newShinies)
            changes.Add($"★ Shiny novo: {Name(sp)}");
        var newSpecies = b.Species.Except(a.Species).ToList();
        if (newSpecies.Count > 0)
            changes.Add(newSpecies.Count <= 4
                ? $"Espécies novas: {string.Join(", ", newSpecies.Select(Name))}"
                : $"{newSpecies.Count} espécies novas: {string.Join(", ", newSpecies.Take(3).Select(Name))}…");
        int pokemon = b.Pokemon - a.Pokemon;
        if (pokemon != 0)
            changes.Add(pokemon > 0 ? $"+{pokemon} Pokémon guardados" : $"{pokemon} Pokémon guardados");
        var badges = b.Badges.Except(a.Badges).Select(x => x[(x.IndexOf(": ", StringComparison.Ordinal) + 2)..]).ToList();
        if (badges.Count > 0)
            changes.Add(badges.Count == 1 ? $"Insígnia nova: {badges[0]}" : $"Insígnias novas: {string.Join(", ", badges)}");
        int caught = b.Caught - a.Caught;
        if (caught > 0)
            changes.Add($"Pokédex +{caught} ({b.Caught} capturados)");
        long money = b.Money - a.Money;
        if (money != 0 && Math.Abs(money) >= 1000)
            changes.Add(money > 0 ? $"+${money:N0}" : $"−${-money:N0}");
        return (changes, newShinies);
    }

    private static string Name(int species) => CoreAdapter.GetSpeciesName(species);

    private static bool Same(SaveSnapshot a, SaveSnapshot b) => a.PlayMinutes == b.PlayMinutes && a.Money == b.Money && a.Caught == b.Caught
        && a.Pokemon == b.Pokemon && a.Species.SequenceEqual(b.Species) && a.Shinies.Order().SequenceEqual(b.Shinies.Order()) && a.Badges.SequenceEqual(b.Badges);

    /// <summary>Primeiro resumo a partir do backup mais recente deste save (assim a primeira abertura já compara).</summary>
    private static SaveSnapshot? SeedFromBackup(string path)
    {
        try
        {
            var file = Path.GetFullPath(ZipSaves.FileOf(path));
            var backup = SaveBackup.List().FirstOrDefault(b => b.Source is { } s && string.Equals(Path.GetFullPath(s), file, StringComparison.OrdinalIgnoreCase));
            if (backup is null)
                return null;
            // Backup de um .zip: o mesmo save de dentro dele, e nao o primeiro que aparecer.
            var source = ZipSaves.IsZipPath(path, out _, out var entry) ? ZipSaves.Combine(backup.Path, entry) : backup.Path;
            return CoreAdapter.LoadSave(source) is { } old && Capture(old, "backup", backup.Created) is { IsComplete: true } seed ? seed : null;
        }
        catch
        {
            return null;
        }
    }

    private static string FileFor(string path)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant())))[..16];
        return Path.Combine(Folder, hash + ".json");
    }

    private static List<SaveSnapshot> Load(string path)
    {
        try
        {
            var file = FileFor(path);
            if (!File.Exists(file)) return [];
            return JsonSerializer.Deserialize<Stored>(File.ReadAllText(file))?.Snapshots ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static void Save(string path, List<SaveSnapshot> list)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            SafeFile.WriteText(FileFor(path), JsonSerializer.Serialize(new Stored(path, list)));
        }
        catch
        {
            // a linha do tempo não é crítica
        }
    }
}
