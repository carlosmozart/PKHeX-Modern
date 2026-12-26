using System;
using System.Collections.Generic;
using System.Linq;
using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>De onde sai, para onde vai e se a origem fica com o original.</summary>
public sealed record TransferRoute(string From, string To, bool Copy);

/// <summary>
/// Texto da conferência antes de transferir. Só descreve o que o resultado real da conversão mostra (o mesmo Pokémon
/// que será gravado): perdas primeiro, depois as outras mudanças e, por fim, o que continua igual.
/// </summary>
public static class TransferPreview
{
    /// <summary>Campos que quase todo mundo quer saber se continuam iguais.</summary>
    private static readonly string[] Kept = ["Espécie/forma", "Shiny", "PID", "Natureza", "Habilidade", "IVs", "Golpes", "Item", "Apelido", "OT", "Bola"];

    /// <summary>O que o Pokémon tinha e não tem mais depois da conversão.</summary>
    public static IReadOnlyList<string> Losses(PKM before, PKM after)
    {
        var s = GameInfo.Strings;
        var losses = new List<string>();
        var moves = before.Moves.Where(m => m != 0 && !after.Moves.Contains(m)).Select(m => m < s.movelist.Length ? s.movelist[m] : "#" + m).ToArray();
        if (moves.Length > 0) losses.Add(string.Format(Loc.T("Perde golpes: {0}"), string.Join(", ", moves)));
        if (before.HeldItem != 0 && after.HeldItem == 0) losses.Add(string.Format(Loc.T("Perde o item: {0}"), CoreAdapter.GetHeldItemName(before)));
        if (before.IsShiny && !after.IsShiny) losses.Add(Loc.T("Deixa de ser shiny"));
        if (before.IsNicknamed && !after.IsNicknamed) losses.Add(string.Format(Loc.T("Perde o apelido: {0}"), before.Nickname));
        if (before.EVTotal > 0 && after.EVTotal == 0) losses.Add(Loc.T("Perde os EVs"));
        int had = CoreAdapter.GetRibbons(before).Sum(r => r.Value), has = CoreAdapter.GetRibbons(after).Sum(r => r.Value);
        if (has < had) losses.Add(string.Format(Loc.T("Perde fitas e marcas: {0} → {1}"), had, has));
        return losses;
    }

    /// <summary>Pergunta só quando há perda ou muda algo que se costuma preservar; o resto passa direto.</summary>
    public static bool NeedsReview(PKM before, PKM after) => PokemonDiff.HasImportantChanges(before, after) || Losses(before, after).Count > 0;

    /// <summary>Perdas de cada Pokémon (com o nome dele, num lote).</summary>
    public static IReadOnlyList<string> Highlights(IReadOnlyList<(PKM Before, PKM After)> pairs)
        => pairs.Count == 1 ? Losses(pairs[0].Before, pairs[0].After)
            : [.. pairs.Select(p => (Name: CoreAdapter.GetSpeciesName(p.Before.Species), Losses: Losses(p.Before, p.After)))
                .Where(p => p.Losses.Count > 0).Select(p => $"{p.Name}: {string.Join(" · ", p.Losses)}")];

    public static IReadOnlyList<string> Details(IReadOnlyList<(PKM Before, PKM After)> pairs)
    {
        if (pairs.Count != 1) return PokemonDiff.Batch(pairs);
        var (before, after) = pairs[0];
        var changes = PokemonDiff.Compare(before, after);
        var kept = Kept.Where(f => changes.All(c => c.Field != f)).Select(Loc.T).ToArray();
        return [.. PokemonDiff.Details(before, after), .. kept.Length > 0 ? [string.Format(Loc.T("Continua igual: {0}"), string.Join(", ", kept))] : Array.Empty<string>()];
    }
}
