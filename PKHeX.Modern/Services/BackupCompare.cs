using System;
using System.Collections.Generic;
using System.Linq;
using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>
/// "Comparar" de um backup no Save Manager: o que o save atual tem a mais (e se perde ao restaurar) e o que só o
/// backup tem (e volta ao restaurar). Usa as diferenças dos indicadores (<see cref="SaveDelta"/>: horas de jogo,
/// shinies, espécies, Pokémon, insígnias, Pokédex e dinheiro) e lista os Pokémon que só um dos dois tem.
/// </summary>
public static class BackupCompare
{
    /// <summary>Quantos nomes de Pokémon entram em cada lista antes do "e mais N".</summary>
    public const int MaxNames = 12;

    public sealed record Result(IReadOnlyList<string> OnlyCurrent, IReadOnlyList<string> OnlyBackup)
    {
        /// <summary>Tudo o que a comparação usa foi lido. Sem isso, as listas trazem só o que é seguro afirmar.</summary>
        public bool BackupRead { get; init; } = true;
        public bool CurrentRead { get; init; } = true;
        public bool IsConclusive => BackupRead && CurrentRead;
        /// <summary>Nenhuma diferença nos indicadores acompanhados (os arquivos ainda podem ter outras diferenças).</summary>
        public bool Same => IsConclusive && OnlyCurrent.Count == 0 && OnlyBackup.Count == 0;
    }

    public static Result Compare(SaveFile backup, SaveFile current)
    {
        var before = CollectionReader.Read(backup); var after = CollectionReader.Read(current);
        var a = SaveTimeline.Capture(backup, "backup", read: before);
        var b = SaveTimeline.Capture(current, read: after);
        // Cada lado so com o que tem a mais: o que o outro tem a menos e o espelho. No lado do backup, especies e
        // shinies ja aparecem na lista de Pokemon (com ★), que diz melhor o que volta.
        var onlyCurrent = SaveDelta.Between(a, b).Where(c => c.Amount > 0).Select(SaveDelta.Text).ToList();
        var onlyBackup = SaveDelta.Between(b, a).Where(c => c.Amount > 0 && c.Kind is not (SaveChangeKind.Species or SaveChangeKind.Shiny)).Select(SaveDelta.Text).ToList();
        if (before.IsComplete && after.IsComplete)
        {
            var old = before.Entities.Select(e => e.Pkm).ToList(); var now = after.Entities.Select(e => e.Pkm).ToList();
            var match = EntityMatch.Match(old, now);
            AddPokemon(onlyCurrent, [.. now.Where((_, i) => !match.Right[i])], "Pokémon que o backup não tem: {0}");
            AddPokemon(onlyBackup, [.. old.Where((_, i) => !match.Left[i])], "Pokémon que só o backup tem: {0}");
        }
        return new Result(onlyCurrent, onlyBackup) { BackupRead = a.IsComplete, CurrentRead = b.IsComplete };
    }

    /// <summary>
    /// Compara os arquivos como estao gravados. Restaurar troca o arquivo inteiro, entao um .zip com varios saves compara
    /// cada um deles, com o nome da entrada na frente. Null quando um dos dois nao tem nenhum save legivel.
    /// </summary>
    public static Result? CompareFiles(string backupPath, string currentPath)
    {
        var before = ZipSaves.ReadFile(backupPath); var after = ZipSaves.ReadFile(ZipSaves.FileOf(currentPath));
        if (before.Count == 0 || after.Count == 0)
            return null;
        if (before.Count == 1 && after.Count == 1)
            return Compare(before[0].Sav, after[0].Sav);
        List<string> onlyCurrent = [], onlyBackup = [];
        bool backupRead = true, currentRead = true;
        foreach (var entry in before.Select(e => e.Entry).Union(after.Select(e => e.Entry), StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var old = before.FirstOrDefault(e => e.Entry == entry).Sav; var now = after.FirstOrDefault(e => e.Entry == entry).Sav;
            if (old is null) { onlyCurrent.Add(string.Format(Loc.T("O save “{0}” do arquivo"), entry)); continue; }
            if (now is null) { onlyBackup.Add(string.Format(Loc.T("O save “{0}” do arquivo"), entry)); continue; }
            var one = Compare(old, now);
            onlyCurrent.AddRange(one.OnlyCurrent.Select(l => $"{entry}: {l}")); onlyBackup.AddRange(one.OnlyBackup.Select(l => $"{entry}: {l}"));
            backupRead &= one.BackupRead; currentRead &= one.CurrentRead;
        }
        return new Result(onlyCurrent, onlyBackup) { BackupRead = backupRead, CurrentRead = currentRead };
    }

    private static void AddPokemon(List<string> lines, List<PKM> list, string pattern)
    {
        if (list.Count == 0)
            return;
        var names = list.Take(MaxNames).Select(Describe).ToList();
        var text = string.Join(", ", names) + (list.Count > MaxNames ? " " + Loc.T($"e mais {list.Count - MaxNames}") : "");
        lines.Add(string.Format(Loc.T(pattern), text));
    }

    private static string Describe(PKM pk)
    {
        if (CoreAdapter.IsUnknown(pk))
            return Loc.T("Desconhecido");
        var name = CoreAdapter.GetSpeciesName(pk.Species);
        if (pk.IsEgg)
            return Loc.T($"Ovo de {name}");
        return (pk.IsShiny ? "★ " : "") + name + " " + Loc.T($"Nv. {pk.CurrentLevel}");
    }
}
