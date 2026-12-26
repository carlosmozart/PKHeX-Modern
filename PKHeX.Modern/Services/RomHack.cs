using System.Collections.Generic;
using System.Linq;
using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>Sinais de que o save vem de uma ROM modificada: o que ha nele nao existe no jogo original.</summary>
public sealed record RomHackInfo(int UnknownSpecies, int UnknownMoves)
{
    /// <summary>Linhas para o aviso (ja no idioma da interface).</summary>
    public IReadOnlyList<string> Lines =>
    [
        .. UnknownSpecies > 0 ? [string.Format(Loc.T("Pokémon de espécies que o jogo original não tem: {0}"), UnknownSpecies)] : Enumerable.Empty<string>(),
        .. UnknownMoves > 0 ? [string.Format(Loc.T("Pokémon com golpes que o jogo original não tem: {0}"), UnknownMoves)] : Enumerable.Empty<string>(),
    ];
}

/// <summary>
/// Uma hackrom que guarda o save no formato do jogo original abre como se fosse ele. Aqui procuramos especies e golpes
/// fora das tabelas do jogo, na equipe e nas caixas. So Gen 3 a 5: na Gen 1 e 2, os Pokemon de falha (MissingNo.) do
/// proprio jogo dariam alarme falso, e da Gen 6 em diante hackroms nao mudam essas tabelas. Uma hackrom que so usa
/// especies e golpes originais nao da para reconhecer.
/// </summary>
public static class RomHack
{
    public static RomHackInfo? Detect(SaveFile sav)
    {
        if (sav.Generation is < 3 or > 5)
            return null;
        int species = 0, moves = 0;
        void Look(PKM pk)
        {
            // Checksum errado = dados corrompidos ou lixo, e nao uma especie nova.
            if (CoreAdapter.IsFree(pk) || !pk.ChecksumValid)
                return;
            if (CoreAdapter.IsUnknown(pk) || pk.Species > sav.MaxSpeciesID)
                species++;
            else if (pk.Move1 > sav.MaxMoveID || pk.Move2 > sav.MaxMoveID || pk.Move3 > sav.MaxMoveID || pk.Move4 > sav.MaxMoveID)
                moves++;
        }
        try
        {
            for (int i = 0; i < CoreAdapter.GetPartyCount(sav); i++)
                Look(CoreAdapter.GetPartySlot(sav, i));
            for (int b = 0; b < sav.BoxCount; b++)
                for (int s = 0; s < sav.BoxSlotCount; s++)
                    Look(sav.GetBoxSlotAtIndex(b, s));
        }
        catch
        {
            // caixas ilegiveis: fica com o que ja contou
        }
        return species + moves > 0 ? new RomHackInfo(species, moves) : null;
    }
}
