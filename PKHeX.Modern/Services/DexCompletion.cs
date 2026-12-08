using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>O que fazer na Pokedex inteira do save.</summary>
public enum DexAction
{
    /// <summary>Todas vistas e capturadas (formas, generos e idiomas onde o jogo guarda).</summary>
    Complete,
    /// <summary>Todas vistas, sem mudar as capturadas.</summary>
    SeenAll,
    /// <summary>Tira as capturadas (as vistas ficam).</summary>
    CaughtNone,
    /// <summary>Limpa tudo: nenhuma vista nem capturada.</summary>
    Clear,
}

/// <summary>O que fazer com uma especie so na Pokedex do save.</summary>
public enum DexSpeciesAction
{
    /// <summary>Deixa de ser capturada (continua vista).</summary>
    NotCaught,
    /// <summary>Nem vista nem capturada.</summary>
    Unseen,
    /// <summary>Vista, sem marcar como capturada (discussion 3: mudar nos dois sentidos).</summary>
    Seen,
    /// <summary>Vista e capturada.</summary>
    Caught,
}

/// <summary>
/// Completar ou limpar a Pokedex do save, como os botoes "Seen All / Caught All / Complete" dos editores de Pokedex do
/// PKHeX. Da Gen 4 em diante usa o <see cref="ZukanBase{T}"/> de cada jogo (formas, generos, idiomas e, se pedido,
/// shiny vistos); na Gen 1 a 3 marca especie por especie. Legends: Arceus guarda pesquisa por tarefas e fica de fora
/// (o PKHeX tambem nao tem "completar tudo" para ele).
/// </summary>
public static class DexCompletion
{
    public static bool IsSupported(SaveFile? sav) => sav is { HasPokeDex: true } and not SAV8LA
        && (sav.Generation <= 3 || GetKind(sav) is not null);

    /// <summary>Shiny vistos so existe na Pokedex da Gen 5 em diante.</summary>
    public static bool HasShinyOption(SaveFile? sav) => sav is not null && sav.Generation >= 5 && IsSupported(sav);

    public static (int Seen, int Caught) Count(SaveFile sav)
    {
        int seen = 0, caught = 0;
        for (ushort s = 1; s <= sav.MaxSpeciesID; s++)
        {
            if (sav.GetSeen(s)) seen++;
            if (sav.GetCaught(s)) caught++;
        }
        return (seen, caught);
    }

    public static void Apply(SaveFile sav, DexAction action, bool shiny)
    {
        switch (sav)
        {
            case SAV4 s: Run(s.Dex, action, shiny); break;
            case SAV5 s: Run5(s.Zukan, action, shiny, (LanguageID)sav.Language); break;
            case SAV6XY s: Run6(s.Zukan, action, shiny, (LanguageID)sav.Language); break;
            case SAV6AO s: Run6(s.Zukan, action, shiny, (LanguageID)sav.Language); break;
            case SAV7 s: Run(s.Zukan, action, shiny); break;
            case SAV7b s: Run(s.Zukan, action, shiny); break;
            case SAV8SWSH s: Run(s.Zukan, action, shiny); break;
            case SAV8BS s: Run(s.Zukan, action, shiny); break;
            case SAV9SV s: Run(s.Zukan, action, shiny); break;
            case SAV9ZA s: Run(s.Zukan, action, shiny); break;
            default: RunSimple(sav, action); break;
        }
    }

    /// <summary>
    /// Desmarca uma especie so na Pokedex do save (pedido da discussion 3: Pokemon apagado que deve voltar a faltar).
    /// Cada jogo segue o que o proprio Core faz em "Tirar as capturadas" e "Limpar", so que para essa especie:
    /// formas, generos e idiomas da especie saem junto; as outras especies nao mudam.
    /// </summary>
    public static void ApplySpecies(SaveFile sav, ushort species, DexSpeciesAction action)
    {
        if (species == 0 || species > sav.MaxSpeciesID)
            return;
        if (action is DexSpeciesAction.Seen or DexSpeciesAction.Caught)
        {
            bool wasCaught = sav.GetCaught(species);
            MarkSpecies(sav, species);
            // "Vista": marca a entrada inteira e tira so a captura, pelo mesmo caminho ja conferido do "Tirar captura"
            if (action == DexSpeciesAction.Seen && !wasCaught)
                ApplySpecies(sav, species, DexSpeciesAction.NotCaught);
            return;
        }
        bool unseen = action == DexSpeciesAction.Unseen;
        switch (sav)
        {
            case SAV4 s:
                if (unseen) s.Dex.ClearSeen(species); // tira capturada, vista, generos, formas e idiomas
                else s.Dex.SetCaught(species, false);
                break;
            case SAV5 s:
                s.Zukan.SetCaught(species, false);
                s.Zukan.SetAllLanguage(species, false);
                if (unseen)
                {
                    s.Zukan.ClearSeen(species);
                    for (int r = 0; r < 4; r++) s.Zukan.SetDisplayed(species, r, false);
                    var (index, count) = s.Zukan.GetFormIndex(species);
                    for (int i = 0; i < count; i++)
                        for (int r = 0; r < 4; r++) s.Zukan.SetFormFlag(index + i, r, false);
                }
                break;
            case SAV6XY s: Clear6(s.Zukan, species, unseen); break;
            case SAV6AO s: Clear6(s.Zukan, species, unseen); break;
            case SAV7 s:
                if (unseen) s.Zukan.ClearDexEntryAll(species); else s.Zukan.SetCaughtSingle(species, false);
                break;
            case SAV7b s:
                if (unseen) s.Zukan.ClearDexEntryAll(species); else s.Zukan.SetCaughtSingle(species, false);
                break;
            case SAV8SWSH s:
                if (unseen) s.Zukan.ClearDexEntryAll(species);
                else if (s.Zukan.GetEntry(species, out _)) // o mesmo do CaughtNone do Core, para uma especie
                {
                    s.Zukan.SetCaughtFlags32(species, 0);
                    s.Zukan.SetUnk1Count(species, 0);
                    s.Zukan.SetUnk2Count(species, 0);
                }
                break;
            case SAV8BS s:
                if (unseen) s.Zukan.ClearDexEntryAll(species);
                else
                {
                    if (s.Zukan.GetCaught(species))
                        s.Zukan.SetState(species, ZukanState8b.Seen);
                    s.Zukan.SetLanguageFlags(species, 0);
                }
                break;
            case SAV9SV s:
                // Da 2.0.1 em diante o jogo so usa o bloco de Kitakami (o de Paldea fica sem uso), como o ClearDexEntryAll do Core
                if (s.Zukan.GetRevision() == (int)DexBlockMode9.Kitakami)
                {
                    var e = s.Zukan.DexKitakami.Get(species);
                    if (unseen) e.Clear(); else e.ClearCaught();
                }
                else
                {
                    var e = s.Zukan.DexPaldea.Get(species);
                    if (unseen) e.Clear(); else e.ClearCaught();
                }
                break;
            case SAV9ZA s:
                if (unseen) s.Zukan.ClearDexEntryAll(species); else s.Zukan.GetEntry(species).ClearCaught();
                break;
            default: // Gen 1 a 3
                sav.SetCaught(species, false);
                if (unseen)
                    sav.SetSeen(species, false);
                break;
        }
    }

    /// <summary>
    /// Marca uma especie como vista e capturada, como o "Completar" do Core faz para cada especie (formas e generos
    /// vistos, sem shiny); o idioma marcado e o do save. Especie fora da Pokedex do jogo (ex.: fora da Galar Dex) nao muda.
    /// </summary>
    private static void MarkSpecies(SaveFile sav, ushort species)
    {
        switch (sav)
        {
            case SAV4 s: s.Dex.SetDexEntryAll(species); break;
            case SAV5 s:
                s.Zukan.CompleteSeen(species, false, sav.Personal[species]);
                s.Zukan.CompleteObtained(species, (LanguageID)sav.Language, allLanguages: false);
                break;
            case SAV6XY s: Mark6(s.Zukan, species, sav); break;
            case SAV6AO s: Mark6(s.Zukan, species, sav); break;
            case SAV7 s: s.Zukan.SetDexEntryAll(species); break;
            case SAV7b s: s.Zukan.SetDexEntryAll(species); break;
            case SAV8SWSH s: s.Zukan.SetDexEntryAll(species); break;
            case SAV8BS s: s.Zukan.SetDexEntryAll(species); break;
            case SAV9SV s: s.Zukan.SetDexEntryAll(species); break;
            case SAV9ZA s: s.Zukan.SetDexEntryAll(species); break;
            default: // Gen 1 a 3
                sav.SetSeen(species, true);
                sav.SetCaught(species, true);
                break;
        }
    }

    private static void Mark6(Zukan6 dex, ushort species, SaveFile sav)
    {
        dex.CompleteSeen(species, false, sav.Personal[species]);
        dex.CompleteObtained(species, (LanguageID)sav.Language, allLanguages: false);
    }

    private static void Clear6(Zukan6 dex, ushort species, bool unseen)
    {
        dex.SetCaught(species, false);
        dex.SetAllLanguage(species, false);
        if (!unseen)
            return;
        dex.ClearSeen(species); // em X/Y tambem tira a marca de "veio de outro jogo"
        for (int r = 0; r < 4; r++) dex.SetDisplayed(species, r, false);
        var (index, count) = dex.GetFormIndex(species);
        for (int i = 0; i < count; i++)
            for (int r = 0; r < 4; r++) dex.SetFormFlag(index + i, r, false);
    }

    private static string? GetKind(SaveFile sav) => sav switch
    {
        SAV4 or SAV5 or SAV6XY or SAV6AO or SAV7 or SAV7b or SAV8SWSH or SAV8BS or SAV9SV or SAV9ZA => "zukan",
        _ => null,
    };

    private static void Run<T>(ZukanBase<T> dex, DexAction action, bool shiny) where T : SaveFile
    {
        switch (action)
        {
            case DexAction.Complete: dex.CompleteDex(shiny); break;
            case DexAction.SeenAll: dex.SeenAll(shiny); break;
            case DexAction.CaughtNone: dex.CaughtNone(); break;
            case DexAction.Clear: dex.CaughtNone(); dex.SeenNone(); break;
        }
    }

    // Gen 5 e 6: Pokedex com formas, generos, shiny e idiomas, mas fora do ZukanBase (mesmos nomes de metodo).
    private static void Run5(Zukan5 dex, DexAction action, bool shiny, LanguageID language)
    {
        switch (action)
        {
            case DexAction.Complete: dex.SeenAll(shiny); dex.CaughtAll(language, allLanguages: true); break;
            case DexAction.SeenAll: dex.SeenAll(shiny); break;
            case DexAction.CaughtNone: dex.CaughtNone(); break;
            case DexAction.Clear: dex.CaughtNone(); dex.SeenNone(); break;
        }
    }

    private static void Run6(Zukan6 dex, DexAction action, bool shiny, LanguageID language)
    {
        switch (action)
        {
            case DexAction.Complete: dex.SeenAll(shiny); dex.CaughtAll(language, allLanguages: true); break;
            case DexAction.SeenAll: dex.SeenAll(shiny); break;
            case DexAction.CaughtNone: dex.CaughtNone(); break;
            case DexAction.Clear: dex.CaughtNone(); dex.SeenNone(); break;
        }
    }

    // Gen 1 a 3: so visto/capturado por especie.
    private static void RunSimple(SaveFile sav, DexAction action)
    {
        for (ushort s = 1; s <= sav.MaxSpeciesID; s++)
        {
            switch (action)
            {
                case DexAction.Complete: sav.SetSeen(s, true); sav.SetCaught(s, true); break;
                case DexAction.SeenAll: sav.SetSeen(s, true); break;
                case DexAction.CaughtNone: sav.SetCaught(s, false); break;
                case DexAction.Clear: sav.SetCaught(s, false); sav.SetSeen(s, false); break;
            }
        }
    }
}
