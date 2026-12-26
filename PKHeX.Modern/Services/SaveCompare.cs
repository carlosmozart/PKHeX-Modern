using System.Collections.Generic;
using System.Linq;
using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>Uma linha da tabela: o mesmo dado nos dois saves.</summary>
public sealed record SaveCompareRow(string Field, string Left, string Right)
{
    public bool Differs => Left != Right;
}

/// <summary>Um Pokemon que so um dos saves tem, e onde ele esta.</summary>
public sealed record SaveCompareEntry(PKM Pkm, string Where);

public sealed record SaveCompareResult(IReadOnlyList<SaveCompareRow> Rows, IReadOnlyList<SaveCompareEntry> OnlyLeft, IReadOnlyList<SaveCompareEntry> OnlyRight, int Both);

/// <summary>
/// Comparacao de dois saves quaisquer (pagina Saves, ⚖): progresso lado a lado e os Pokemon que so um deles tem.
/// O mesmo Pokemon e reconhecido como na comparacao de backups (<see cref="BackupCompare.Key"/>), mesmo que tenha
/// evoluido, subido de nivel ou mudado de caixa.
/// </summary>
public static class SaveCompare
{
    /// <summary>Quantos nomes de especies entram na linha antes do "…".</summary>
    private const int MaxNames = 8;

    public static SaveCompareResult Compare(SaveFile left, SaveFile right)
    {
        var a = SaveTimeline.Capture(left); var b = SaveTimeline.Capture(right);
        var pa = Read(left); var pb = Read(right);
        var onlyLeft = Missing(pa, pb); var onlyRight = Missing(pb, pa);
        List<SaveCompareRow> rows =
        [
            new("Tempo de jogo", Time(a), Time(b)),
            new("Dinheiro", $"${a.Money:N0}", $"${b.Money:N0}"),
            new("Insígnias", Badges(a), Badges(b)),
            new("Pokédex", Dex(left, a), Dex(right, b)),
            new("Pokémon guardados", $"{a.Pokemon:N0}", $"{b.Pokemon:N0}"),
            new("Shinies", $"{a.Shinies.Count:N0}", $"{b.Shinies.Count:N0}"),
            new("Espécies guardadas", $"{a.Species.Count:N0}", $"{b.Species.Count:N0}"),
            new("Espécies que o outro não tem", Names(a.Species.Except(b.Species)), Names(b.Species.Except(a.Species))),
        ];
        return new SaveCompareResult(rows, onlyLeft, onlyRight, pa.Count - onlyLeft.Count);
    }

    private static string Time(SaveSnapshot s) => $"{s.PlayMinutes / 60}h {s.PlayMinutes % 60:00}m";
    private static string Badges(SaveSnapshot s) => s.Badges.Count.ToString();
    private static string Dex(SaveFile sav, SaveSnapshot s) => sav.HasPokeDex ? $"{s.Caught}/{sav.MaxSpeciesID}" : "—";

    private static string Names(IEnumerable<int> species)
    {
        var list = species.ToList();
        if (list.Count == 0)
            return "—";
        var names = string.Join(", ", list.Take(MaxNames).Select(s => (uint)s < (uint)CoreAdapter.SpeciesNames.Count ? CoreAdapter.SpeciesNames[s] : $"#{s}"));
        return $"{list.Count}: {names}{(list.Count > MaxNames ? "…" : "")}";
    }

    private static List<SaveCompareEntry> Read(SaveFile sav)
    {
        try
        {
            return [.. EntitySearch.ReadAll(sav).Select(e => new SaveCompareEntry(e.Pkm,
                (e.Box < 0 ? Loc.T("Equipe") : CoreAdapter.GetBoxName(sav, e.Box)) + $" · {e.Slot + 1}"))];
        }
        catch
        {
            return []; // caixas ilegiveis: a tabela ainda vale
        }
    }

    /// <summary>Os que faltam no outro save: shinies primeiro, depois pelo numero da Pokedex (copias iguais contam uma a uma).</summary>
    private static List<SaveCompareEntry> Missing(List<SaveCompareEntry> from, List<SaveCompareEntry> other)
    {
        var left = other.GroupBy(e => BackupCompare.Key(e.Pkm)).ToDictionary(g => g.Key, g => g.Count());
        var missing = new List<SaveCompareEntry>();
        foreach (var e in from)
        {
            var key = BackupCompare.Key(e.Pkm);
            if (left.TryGetValue(key, out var n) && n > 0) left[key] = n - 1;
            else missing.Add(e);
        }
        return [.. missing.OrderByDescending(e => e.Pkm.IsShiny).ThenBy(e => e.Pkm.IsEgg).ThenBy(e => e.Pkm.Species).ThenByDescending(e => e.Pkm.CurrentLevel)];
    }
}
