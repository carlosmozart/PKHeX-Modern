using System.Collections.Generic;
using System.Linq;
using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>Uma linha da tabela: o mesmo dado nos dois saves (null = nao deu para ler naquele lado).</summary>
public sealed record SaveCompareRow(string Field, string? Left, string? Right)
{
    /// <summary>So ha diferenca quando os dois lados foram lidos.</summary>
    public bool Differs => Left is not null && Right is not null && Left != Right;
}

/// <summary>Um Pokemon que so um dos saves tem, e onde ele esta.</summary>
public sealed record SaveCompareEntry(PKM Pkm, string Where);

/// <summary>
/// <paramref name="Both"/> e as listas so valem com <see cref="IsConclusive"/>: se um lado nao foi lido por inteiro, elas
/// ficam vazias em vez de dizer que os Pokemon sumiram.
/// </summary>
public sealed record SaveCompareResult(IReadOnlyList<SaveCompareRow> Rows, IReadOnlyList<SaveCompareEntry> OnlyLeft, IReadOnlyList<SaveCompareEntry> OnlyRight, int Both)
{
    public ReadState LeftState { get; init; }
    public ReadState RightState { get; init; }
    public bool IsConclusive => LeftState == ReadState.Complete && RightState == ReadState.Complete;
    /// <summary>Pokemon lidos em cada lado: <see cref="Both"/> + exclusivos.</summary>
    public int TotalLeft { get; init; }
    public int TotalRight { get; init; }
    /// <summary>Os dois sao da Gen 1 ou 2, que nao guardam EC nem PID: o reconhecimento e uma aproximacao.</summary>
    public bool IsApproximate { get; init; }
}

/// <summary>
/// Comparacao de dois saves quaisquer (pagina Saves, ⚖): progresso lado a lado e os Pokemon que so um deles tem.
/// O mesmo Pokemon e reconhecido como na comparacao de backups (<see cref="EntityMatch"/>), mesmo que tenha
/// evoluido, subido de nivel ou mudado de caixa.
/// </summary>
public static class SaveCompare
{
    /// <summary>Quantos nomes de especies entram na linha antes do "…".</summary>
    private const int MaxNames = 8;

    public static SaveCompareResult Compare(SaveFile left, SaveFile right)
    {
        var pa = CollectionReader.Read(left); var pb = CollectionReader.Read(right);
        var a = SaveTimeline.Capture(left, read: pa); var b = SaveTimeline.Capture(right, read: pb);
        bool conclusive = pa.IsComplete && pb.IsComplete;
        List<SaveCompareRow> rows =
        [
            Row("Tempo de jogo", SnapshotGaps.PlayTime, Time(a), Time(b)),
            Row("Dinheiro", SnapshotGaps.Money, $"${a.Money:N0}", $"${b.Money:N0}"),
            Row("Insígnias", SnapshotGaps.Badges, Badges(a), Badges(b)),
            Row("Pokédex", SnapshotGaps.Dex, Dex(left, a), Dex(right, b)),
            Row("Pokémon guardados", SnapshotGaps.Entities, $"{a.Pokemon + a.Unknown:N0}", $"{b.Pokemon + b.Unknown:N0}"),
            Row("Shinies", SnapshotGaps.Entities, $"{a.Shinies.Count:N0}", $"{b.Shinies.Count:N0}"),
            Row("Espécies guardadas", SnapshotGaps.Entities, $"{a.Species.Count:N0}", $"{b.Species.Count:N0}"),
        ];
        if (conclusive)
            rows.Add(new("Espécies que o outro não tem", Names(a.Species.Except(b.Species)), Names(b.Species.Except(a.Species))));
        var match = conclusive ? EntityMatch.Match([.. pa.Entities.Select(e => e.Pkm)], [.. pb.Entities.Select(e => e.Pkm)]) : new EntityMatchResult([], [], 0);
        return new SaveCompareResult(rows, conclusive ? Missing(left, pa, match.Left) : [], conclusive ? Missing(right, pb, match.Right) : [], match.Both)
        {
            LeftState = pa.State, RightState = pb.State, TotalLeft = pa.Entities.Count, TotalRight = pb.Entities.Count,
            IsApproximate = left.Generation <= 2 && right.Generation <= 2,
        };

        SaveCompareRow Row(string field, SnapshotGaps gap, string l, string r)
            => new(field, (a.Gaps & gap) != 0 ? null : l, (b.Gaps & gap) != 0 ? null : r);
    }

    private static string Time(SaveSnapshot s) => $"{s.PlayMinutes / 60}h {s.PlayMinutes % 60:00}m";
    private static string Badges(SaveSnapshot s) => s.Badges.Count.ToString();
    private static string Dex(SaveFile sav, SaveSnapshot s) => sav.HasPokeDex ? $"{s.Caught}/{sav.MaxSpeciesID}" : "—";

    private static string Names(IEnumerable<int> species)
    {
        var list = species.ToList();
        if (list.Count == 0)
            return "—";
        return $"{list.Count}: {string.Join(", ", list.Take(MaxNames).Select(CoreAdapter.GetSpeciesName))}{(list.Count > MaxNames ? "…" : "")}";
    }

    /// <summary>Os que faltam no outro save: shinies primeiro, depois pelo numero da Pokedex, com os desconhecidos no fim.</summary>
    private static List<SaveCompareEntry> Missing(SaveFile sav, CollectionRead read, IReadOnlyList<bool> paired)
        => [.. read.Entities.Where((_, i) => !paired[i])
            .OrderByDescending(e => e.Pkm.IsShiny).ThenBy(e => CoreAdapter.IsUnknown(e.Pkm)).ThenBy(e => e.Pkm.IsEgg).ThenBy(e => e.Pkm.Species).ThenByDescending(e => e.Pkm.CurrentLevel)
            .Select(e => new SaveCompareEntry(e.Pkm, (e.Box < 0 ? Loc.T("Equipe") : CoreAdapter.GetBoxName(sav, e.Box)) + $" · {e.Slot + 1}"))];
}
