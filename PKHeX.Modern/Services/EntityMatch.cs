using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>Quais Pokemon de cada lado tem par no outro. <see cref="Both"/> = numero de pares.</summary>
public sealed record EntityMatchResult(IReadOnlyList<bool> Left, IReadOnlyList<bool> Right, int Both);

/// <summary>
/// Reconhece o mesmo Pokemon em duas colecoes (comparar saves e backups). Cada Pokemon entra em no maximo um par.
/// Gen 3 em diante: EC, PID e treinador identificam o Pokemon, mesmo evoluido. Gen 1 e 2 nao tem EC nem PID: treinador
/// e DVs so formam grupos, e dentro do grupo vale a mesma especie ou uma evolucao dela (Pikachu e Raichu, e nao Pikachu
/// e Bulbasaur, nem Jolteon e Vaporeon, que vem do mesmo Eevee por caminhos diferentes).
/// O resultado nao depende da ordem das listas e e o espelho exato ao trocar os lados.
/// </summary>
public static class EntityMatch
{
    /// <summary>Dados que nao mudam ao evoluir, subir de nivel ou trocar de caixa. Na Gen 1 e 2, chaves iguais ainda nao provam que e o mesmo Pokemon.</summary>
    public static string GroupKey(PKM pk) => pk.Format <= 2
        ? $"{pk.TID16}:{pk.OriginalTrainerName}:{pk.IV_ATK}:{pk.IV_DEF}:{pk.IV_SPE}:{pk.IV_SPA}"
        : $"{pk.EncryptionConstant:X8}:{pk.PID:X8}:{pk.TID16}:{pk.SID16}";

    public static EntityMatchResult Match(IReadOnlyList<PKM> left, IReadOnlyList<PKM> right)
    {
        var a = new bool[left.Count]; var b = new bool[right.Count];
        int both = 0;
        var others = Group(right);
        foreach (var (key, mine) in Group(left))
        {
            if (!others.TryGetValue(key, out var theirs))
                continue;
            both += MatchGroup(left, mine, a, right, theirs, b);
        }
        return new EntityMatchResult(a, b, both);
    }

    private static Dictionary<string, List<int>> Group(IReadOnlyList<PKM> list)
    {
        var groups = new Dictionary<string, List<int>>(list.Count, StringComparer.Ordinal);
        for (int i = 0; i < list.Count; i++)
        {
            var key = GroupKey(list[i]);
            if (!groups.TryGetValue(key, out var group))
                groups[key] = group = [];
            group.Add(i);
        }
        return groups;
    }

    private static int MatchGroup(IReadOnlyList<PKM> left, List<int> mine, bool[] a, IReadOnlyList<PKM> right, List<int> theirs, bool[] b)
    {
        // Caso comum: um de cada lado.
        if (mine.Count == 1 && theirs.Count == 1)
        {
            var (x, y) = (left[mine[0]], right[theirs[0]]);
            if (x.Format <= 2 && y.Format <= 2 && !Related(SpeciesOf(x), SpeciesOf(y)))
                return 0;
            a[mine[0]] = b[theirs[0]] = true;
            return 1;
        }
        // Copias com a mesma chave: primeiro as identicas, depois a mesma especie, depois a evolucao.
        int pairs = PairSame(left, mine, a, right, theirs, b, Fingerprint) + PairSame(left, mine, a, right, theirs, b, pk => SpeciesOf(pk).ToString());
        return pairs + (left[mine[0]].Format <= 2 && right[theirs[0]].Format <= 2
            ? PairEvolutions(left, mine, a, right, theirs, b)
            : PairSame(left, mine, a, right, theirs, b, _ => ""));
    }

    /// <summary>Junta os que sobraram com o mesmo <paramref name="key"/>, na ordem canonica.</summary>
    private static int PairSame(IReadOnlyList<PKM> left, List<int> mine, bool[] a, IReadOnlyList<PKM> right, List<int> theirs, bool[] b, Func<PKM, string> key)
    {
        var free = Canonical(right, theirs, b).GroupBy(i => key(right[i])).ToDictionary(g => g.Key, g => new Queue<int>(g));
        int pairs = 0;
        foreach (var i in Canonical(left, mine, a))
        {
            if (!free.TryGetValue(key(left[i]), out var queue) || !queue.TryDequeue(out var j))
                continue;
            a[i] = b[j] = true; pairs++;
        }
        return pairs;
    }

    /// <summary>Os que ainda nao tem par, numa ordem que so depende do proprio Pokemon (a posicao desempata copias identicas).</summary>
    private static List<int> Canonical(IReadOnlyList<PKM> list, List<int> indexes, bool[] used)
        => [.. indexes.Where(i => !used[i]).OrderBy(i => SpeciesOf(list[i])).ThenByDescending(i => list[i].EXP).ThenBy(i => Fingerprint(list[i]), StringComparer.Ordinal).ThenBy(i => i)];

    private static string Fingerprint(PKM pk)
        => $"{SpeciesOf(pk)}:{pk.Form}:{pk.EXP}:{pk.HeldItem}:{pk.Move1}:{pk.Move2}:{pk.Move3}:{pk.Move4}:{pk.EV_HP}:{pk.EV_ATK}:{pk.EV_DEF}:{pk.EV_SPE}:{pk.EV_SPA}:{pk.IsEgg}:{pk.Nickname}";

    /// <summary>
    /// Maior numero de pares entre especies ligadas por evolucao (caminhos aumentantes sobre as especies do grupo, e nao
    /// sobre as caixas inteiras). As especies iguais ja sairam, entao os dois lados nao tem especie em comum: o lado da
    /// menor especie comeca sempre, e trocar os lados da o mesmo resultado.
    /// </summary>
    private static int PairEvolutions(IReadOnlyList<PKM> left, List<int> mine, bool[] a, IReadOnlyList<PKM> right, List<int> theirs, bool[] b)
    {
        var x = BySpecies(left, mine, a); var y = BySpecies(right, theirs, b);
        if (x.Count == 0 || y.Count == 0)
            return 0;
        var (from, to) = x.Keys.First() < y.Keys.First() ? (x, y) : (y, x);
        var flow = new Dictionary<(int From, int To), int>();
        var taken = to.Keys.ToDictionary(k => k, _ => 0);
        var given = from.Keys.ToDictionary(k => k, _ => 0);
        foreach (var (species, list) in from)
        {
            while (given[species] < list.Count && Augment(species, []))
                given[species]++;
        }
        foreach (var (species, list) in from) Mark(list, given[species], ReferenceEquals(from, x) ? a : b);
        foreach (var (species, list) in to) Mark(list, taken[species], ReferenceEquals(to, x) ? a : b);
        return given.Values.Sum();

        bool Augment(int species, HashSet<int> seen)
        {
            foreach (var (target, list) in to)
            {
                if (!Related(species, target) || !seen.Add(target))
                    continue;
                if (taken[target] < list.Count)
                {
                    taken[target]++;
                }
                else
                {
                    var moved = from.Keys.Where(other => other != species && flow.GetValueOrDefault((other, target)) > 0 && Augment(other, seen)).Take(1).ToList();
                    if (moved.Count == 0)
                        continue;
                    flow[(moved[0], target)]--;
                }
                flow[(species, target)] = flow.GetValueOrDefault((species, target)) + 1;
                return true;
            }
            return false;
        }
    }

    private static SortedDictionary<int, List<int>> BySpecies(IReadOnlyList<PKM> list, List<int> indexes, bool[] used)
    {
        var result = new SortedDictionary<int, List<int>>();
        foreach (var i in Canonical(list, indexes, used))
        {
            var species = SpeciesOf(list[i]);
            if (!result.TryGetValue(species, out var group))
                result[species] = group = [];
            group.Add(i);
        }
        return result;
    }

    private static void Mark(List<int> list, int count, bool[] used)
    {
        for (int i = 0; i < count; i++)
            used[list[i]] = true;
    }

    /// <summary>Numero da especie; nos desconhecidos (que o Core le como 0), o numero interno, negativo para nao se confundir com uma especie.</summary>
    private static int SpeciesOf(PKM pk) => pk.Species != 0 ? pk.Species : pk switch
    {
        PK1 p => -p.SpeciesInternal,
        PK3 p => -p.SpeciesInternal,
        G3PKM p => -p.SpeciesInternal,
        _ => 0,
    };

    private const int MaxSpecies = 251; // Celebi
    private static readonly ConcurrentDictionary<ushort, HashSet<ushort>> Forward = new();

    /// <summary>A mesma especie, ou uma vira a outra evoluindo (com etapas no meio), nas evolucoes da Gen 2, que incluem as da Gen 1.</summary>
    public static bool Related(int a, int b)
    {
        if (a == b)
            return true;
        if (a <= 0 || b <= 0 || a > MaxSpecies || b > MaxSpecies)
            return false; // sem familia conhecida, so a mesma especie vale
        return Reach((ushort)a).Contains((ushort)b) || Reach((ushort)b).Contains((ushort)a);

        static HashSet<ushort> Reach(ushort species) => Forward.GetOrAdd(species, static s =>
            [.. EvolutionTree.GetEvolutionTree(EntityContext.Gen2).Forward.GetEvolutions(s, 0).Select(e => e.Species)]);
    }
}
