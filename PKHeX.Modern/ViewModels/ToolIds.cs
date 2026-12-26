using System;
using System.Collections.Generic;
using System.Linq;

namespace PKHeX.Modern.ViewModels;

/// <summary>
/// Identificadores estaveis das paginas: gravados nas preferencias (ferramentas fixadas) e usados para achar o topico
/// da Ajuda. Nao dependem do titulo, que muda com o idioma. NUNCA renomeie um que ja saiu numa versao.
/// </summary>
public static class ToolIds
{
    public const string Boxes = "boxes", Party = "party", Bank = "bank", Pokedex = "pokedex", Trainer = "trainer", Bag = "bag",
        Encounters = "encounters", Gifts = "gifts", Saves = "saves", Game = "game", Search = "search", Batch = "batch", Hunt = "shiny-hunt";

    /// <summary>Fixadas no Inicio enquanto o usuario nao escolhe: as quatro de todo dia.</summary>
    public static readonly IReadOnlyList<string> Default = [Boxes, Bank, Pokedex, Encounters];

    public static string Of(PageViewModel page) => page switch
    {
        BoxesPageViewModel => Boxes,
        PartyPageViewModel => Party,
        BankPageViewModel => Bank,
        PokedexPageViewModel => Pokedex,
        TrainerPageViewModel => Trainer,
        BagPageViewModel => Bag,
        EncounterDbViewModel => Encounters,
        GiftDbViewModel => Gifts,
        SaveManagerViewModel => Saves,
        GamePageViewModel => Game,
        SearchPageViewModel => Search,
        BatchPageViewModel => Batch,
        ShinyHuntPageViewModel => Hunt,
        _ => "",
    };

    /// <summary>Por que a ferramenta nao serve para o save aberto.</summary>
    public static string Requirement(PageViewModel page) => page switch
    {
        PartyPageViewModel => "Este save não tem equipe nem creche.",
        BagPageViewModel => "O PKHeX não edita a mochila deste jogo.",
        GamePageViewModel => "Este jogo não tem editores próprios.",
        _ => "Não disponível neste jogo.",
    };

    /// <summary>Lista gravada sem repetidos nem IDs desconhecidos (de uma versao mais nova), na ordem em que foi fixada.</summary>
    public static IReadOnlyList<string> Clean(IEnumerable<string>? saved, IEnumerable<PageViewModel> pages)
    {
        var known = pages.Select(Of).ToHashSet(StringComparer.Ordinal);
        return [.. (saved ?? Default).Distinct(StringComparer.Ordinal).Where(known.Contains)];
    }
}
