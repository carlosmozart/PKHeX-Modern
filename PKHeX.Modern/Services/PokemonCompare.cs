using System.Collections.Generic;
using System.Linq;
using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>Uma linha da comparacao: o campo (chave em portugues, traduzida na tela) e o valor de cada lado.</summary>
public sealed record CompareRow(string Field, string Left, string Right, bool Differs);

/// <summary>
/// Compara dois Pokemon quaisquer (do save, de outro save ou do Bank), campo a campo. Usa os mesmos campos da previa de
/// alteracoes (<see cref="PokemonDiff"/>), mais os tipos e os atributos calculados.
/// </summary>
public static class PokemonCompare
{
    public static IReadOnlyList<CompareRow> Rows(PKM left, PKM right)
    {
        var a = Fields(left); var b = Fields(right);
        return a.Select(x => new CompareRow(x.Field, x.Value, b.First(y => y.Field == x.Field).Value,
            x.Value != b.First(y => y.Field == x.Field).Value)).ToArray();
    }

    private static List<(string Field, string Value)> Fields(PKM pk)
    {
        var list = new List<(string, string)>();
        foreach (var (field, (value, _)) in PokemonDiff.Values(pk))
        {
            if (field == "IVs")
                list.Add(("Atributos", Stats(pk)));
            list.Add((field, PokemonChange.Display(field, value)));
            if (field == "Espécie/forma")
                list.Add(("Tipos", string.Join(" / ", CoreAdapter.GetTypes(pk).Select(t => t.Name))));
        }
        return list;
    }

    /// <summary>Atributos no nivel atual (PS / Atq / Def / AtE / DeE / Vel), como o jogo calcula.</summary>
    public static string Stats(PKM pk)
    {
        if (pk.IsEgg)
            return "—";
        var c = pk.Clone();
        c.ResetPartyStats();
        return string.Join(" / ", c.Stat_HPMax, c.Stat_ATK, c.Stat_DEF, c.Stat_SPA, c.Stat_SPD, c.Stat_SPE);
    }
}
