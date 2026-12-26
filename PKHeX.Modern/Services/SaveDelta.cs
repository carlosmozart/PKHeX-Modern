using System;
using System.Collections.Generic;
using System.Linq;

namespace PKHeX.Modern.Services;

public enum SaveChangeKind { PlayTime, Shiny, Species, Pokemon, Badges, Dex, Money }

/// <summary>
/// Uma diferenca num indicador do save. <paramref name="Amount"/> tem sinal: positivo e o que o segundo resumo tem a mais,
/// negativo o que ele tem a menos. O texto so nasce em <see cref="SaveDelta.Text"/>, no idioma da interface.
/// </summary>
public sealed record SaveChange(SaveChangeKind Kind, long Amount, IReadOnlyList<int> Species, IReadOnlyList<string> Badges, long Total = 0)
{
    /// <summary>Entrada do .zip a que a mudanca pertence, quando o backup guarda mais de um save.</summary>
    public string? Scope { get; init; }
}

/// <summary>
/// Todas as diferencas entre dois resumos, para os dois lados e sem valor minimo: e a politica dos backups, em que um
/// resumo vazio precisa querer dizer "nada mudou nestes indicadores". A linha do tempo do Inicio continua com a dela,
/// enxuta (<see cref="SaveTimeline.Diff"/>). Um indicador que um dos lados nao conseguiu ler fica de fora.
/// </summary>
public static class SaveDelta
{
    private const int MaxNames = 4;

    public static IReadOnlyList<SaveChange> Between(SaveSnapshot a, SaveSnapshot b)
    {
        var gaps = a.Gaps | b.Gaps;
        var list = new List<SaveChange>();
        void Number(SaveChangeKind kind, SnapshotGaps gap, long from, long to)
        {
            if ((gaps & gap) == 0 && from != to)
                list.Add(new SaveChange(kind, to - from, [], [], to));
        }
        Number(SaveChangeKind.PlayTime, SnapshotGaps.PlayTime, a.PlayMinutes, b.PlayMinutes);
        if ((gaps & SnapshotGaps.Entities) == 0)
        {
            var (gained, lost) = Shinies(a.Shinies, b.Shinies);
            Names(SaveChangeKind.Shiny, gained, lost);
            Names(SaveChangeKind.Species, [.. b.Species.Except(a.Species)], [.. a.Species.Except(b.Species)]);
        }
        Number(SaveChangeKind.Pokemon, SnapshotGaps.Entities, a.Pokemon + a.Unknown, b.Pokemon + b.Unknown);
        if ((gaps & SnapshotGaps.Badges) == 0)
        {
            var gained = b.Badges.Except(a.Badges).ToList(); var lost = a.Badges.Except(b.Badges).ToList();
            if (gained.Count > 0) list.Add(new SaveChange(SaveChangeKind.Badges, gained.Count, [], gained));
            if (lost.Count > 0) list.Add(new SaveChange(SaveChangeKind.Badges, -lost.Count, [], lost));
        }
        Number(SaveChangeKind.Dex, SnapshotGaps.Dex, a.Caught, b.Caught);
        Number(SaveChangeKind.Money, SnapshotGaps.Money, a.Money, b.Money);
        return list;

        void Names(SaveChangeKind kind, IReadOnlyList<int> gained, IReadOnlyList<int> lost)
        {
            if (gained.Count > 0) list.Add(new SaveChange(kind, gained.Count, gained, []));
            if (lost.Count > 0) list.Add(new SaveChange(kind, -lost.Count, lost, []));
        }
    }

    /// <summary>
    /// Shinies que entraram e sairam, contando repetidos. O mesmo EC e PID nos dois lados com outra especie e o mesmo
    /// shiny evoluido; na Gen 1 e 2, sem EC, vale a especie ou a evolucao dela.
    /// </summary>
    private static (List<int> Gained, List<int> Lost) Shinies(IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        var lost = before.Select(Parse).ToList(); var gained = new List<(int Species, string Id)>();
        foreach (var s in after.Select(Parse))
            if (!lost.Remove(s)) gained.Add(s);
        for (int i = gained.Count - 1; i >= 0; i--)
        {
            var g = gained[i];
            var same = lost.FindIndex(l => l.Id == g.Id && (g.Id.Trim('0').Length > 0 || EntityMatch.Related(l.Species, g.Species)));
            if (same < 0) continue;
            lost.RemoveAt(same); gained.RemoveAt(i);
        }
        return ([.. gained.Select(g => g.Species)], [.. lost.Select(l => l.Species)]);

        static (int Species, string Id) Parse(string s)
        {
            var i = s.IndexOf(':');
            return (int.Parse(s[..i]), s[(i + 1)..]);
        }
    }

    /// <summary>Frase curta, ja traduzida ("+2h00 de jogo", "Shiny a menos: Eevee").</summary>
    public static string Text(SaveChange c)
    {
        bool more = c.Amount > 0; long n = Math.Abs(c.Amount);
        var text = c.Kind switch
        {
            SaveChangeKind.PlayTime => n >= 60 ? F(more ? "+{0}h{1} de jogo" : "−{0}h{1} de jogo", n / 60, $"{n % 60:00}") : F(more ? "+{0} min de jogo" : "−{0} min de jogo", n),
            SaveChangeKind.Shiny => string.Join(" · ", c.Species.GroupBy(s => s).Select(g => "★ " + F(more ? "Shiny novo: {0}" : "Shiny a menos: {0}", CoreAdapter.GetSpeciesName(g.Key)) + (g.Count() > 1 ? $" ×{g.Count()}" : ""))),
            SaveChangeKind.Species when n <= MaxNames => F(more ? "Espécies novas: {0}" : "Espécies a menos: {0}", string.Join(", ", c.Species.Select(CoreAdapter.GetSpeciesName))),
            SaveChangeKind.Species => F(more ? "{0} espécies novas: {1}" : "{0} espécies a menos: {1}", n, string.Join(", ", c.Species.Take(MaxNames - 1).Select(CoreAdapter.GetSpeciesName)) + "…"),
            SaveChangeKind.Pokemon => F("{0} Pokémon guardados", (more ? "+" : "−") + $"{n:N0}"),
            SaveChangeKind.Badges => F((more, n) switch { (true, 1) => "Insígnia nova: {0}", (true, _) => "Insígnias novas: {0}", (false, 1) => "Insígnia a menos: {0}", _ => "Insígnias a menos: {0}" },
                string.Join(", ", c.Badges.Select(b => b[(b.IndexOf(": ", StringComparison.Ordinal) + 2)..]))),
            SaveChangeKind.Dex => F(more ? "Pokédex +{0} ({1} capturados)" : "Pokédex −{0} ({1} capturados)", n, c.Total),
            _ => (more ? "+" : "−") + $"${n:N0}",
        };
        return c.Scope is { } scope ? $"{scope}: {text}" : text;
    }

    private static string F(string pattern, params object[] values) => string.Format(Loc.T(pattern), values);
}
