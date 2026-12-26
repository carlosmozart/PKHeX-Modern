using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media.Imaging;
using PKHeX.Core;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

/// <summary>
/// Tela inicial do save aberto: cartao do jogo com o "Continuar", a equipe, colecao, cacada, saves, acesso rapido e o que mudou.
/// Fica fora da lista numerada da barra lateral (Ctrl+1..9 continuam iguais); o atalho e Ctrl+0.
/// </summary>
public sealed class HomePageViewModel(Action<PageViewModel> navigate, Action<int> openPartySlot, Func<string?> currentPath) : PageViewModel
{
    public override string Title => "Início";
    public override string Icon => "⌂";

    private SaveFile? _sav;

    /// <summary>Paginas que viram atalhos (definido pelo MainViewModel, na ordem da barra lateral).</summary>
    public Func<IReadOnlyList<PageViewModel>>? Pages { get; set; }
    /// <summary>Situacao do save (definida pelo MainViewModel): alteracoes nao salvas e as acoes do cartao de status.</summary>
    public Func<(bool Dirty, int Count)>? Pending { get; set; }
    public RelayCommand? ShowPendingCommand { get; set; }
    /// <summary>Linha do tempo do save ativo (definida pelo MainViewModel, mais nova primeiro).</summary>
    public Func<IReadOnlyList<TimelineEntry>>? Timeline { get; set; }
    public RelayCommand? BackupsCommand { get; set; }
    /// <summary>Sinais de ROM modificada no save ativo e o comando que mostra o aviso (definidos pelo MainViewModel).</summary>
    public Func<RomHackInfo?>? RomHack { get; set; }
    public RelayCommand? RomHackCommand { get; set; }

    /// <summary>Favoritos e recentes (a mesma lista da tela sem save).</summary>
    public SaveShelfViewModel? Shelf { get; set; }
    /// <summary>Ferramentas fixadas (IDs) e a acao da estrela, definidas pelo MainViewModel.</summary>
    public Func<IReadOnlyList<string>>? Pinned { get; set; }
    public Action<PageViewModel>? TogglePin { get; set; }
    /// <summary>Pokemon guardados e especies diferentes no save, ja contados.</summary>
    public Func<(int Stored, int Species)>? Contents { get; set; }
    public Func<ShinyHuntPageViewModel>? Hunt { get; set; }
    public Func<PageViewModel>? ContinueTarget { get; set; }
    public RelayCommand? ContinueCommand { get; set; }
    public string ContinueText => ContinueTarget?.Invoke() is { } page ? string.Format(Loc.T("Continuar em {0}"), Loc.T(page.Title)) : "";

    public override void Load(SaveFile sav)
    {
        _sav = sav;
        Refresh();
    }

    /// <summary>Rele tudo (ao voltar para o Inicio, a equipe e os numeros podem ter mudado).</summary>
    public void Refresh()
    {
        if (_sav is not { } sav)
            return;
        Art = GameArt.Get(sav.Version);
        GameName = CoreAdapter.GetGameName(sav);
        Trainer = $"{sav.OT} · TID {sav.DisplayTID}";
        var facts = new List<string>();
        try { facts.Add($"{sav.PlayedHours}h {sav.PlayedMinutes:00}m"); } catch { /* sem tempo de jogo */ }
        try { facts.Add($"${sav.Money:N0}"); } catch { /* sem dinheiro */ }
        if (sav.HasPokeDex)
            try { facts.Add($"Pokédex {sav.CaughtCount}/{sav.MaxSpeciesID}"); } catch { /* Pokedex ilegivel */ }
        Facts = string.Join(" · ", facts);

        var party = new List<HomePartyViewModel>();
        if (sav.HasParty)
            for (int i = 0; i < sav.PartyCount; i++)
                if (sav.GetPartySlotAtIndex(i) is { } pk && !CoreAdapter.IsEmpty(pk))
                {
                    int index = i;
                    party.Add(new HomePartyViewModel(pk, new RelayCommand(() => openPartySlot(index))));
                }
        Party = party;

        var (stored, species) = Contents?.Invoke() ?? default;
        Status = BuildStatus(sav, stored);

        Collection = BuildCollection(sav, stored, species);
        BuildTools(sav, stored);
        RefreshHunt();
        Shelf?.Refresh();
        TimelineEntries = [.. (Timeline?.Invoke() ?? []).Take(6).Select(e => new HomeTimelineViewModel(e, WhenText(e.When)))];
        foreach (var p in (string[])[nameof(Art), nameof(GameName), nameof(Trainer), nameof(Facts), nameof(Status), nameof(Party), nameof(HasParty), nameof(Collection), nameof(ContinueText),
            nameof(TimelineEntries), nameof(HasTimeline), nameof(HasNoTimeline)])
            Raise(p);
    }

    // Colecao
    private static List<HomeProgressViewModel> BuildCollection(SaveFile sav, int stored, int species)
    {
        var list = new List<HomeProgressViewModel>();
        if (sav.HasPokeDex)
            try { list.Add(new("Pokédex", sav.CaughtCount, sav.MaxSpeciesID, "Espécies registradas como capturadas")); } catch { /* Pokedex ilegivel */ }
        list.Add(new("Espécies guardadas", species, sav.MaxSpeciesID, "Espécies diferentes na equipe e nas caixas"));
        int total = sav.BoxCount * sav.BoxSlotCount;
        if (total > 0)
            list.Add(new("Vagas ocupadas", stored, total, "Pokémon guardados nas caixas"));
        return list;
    }

    // Cacada ativa
    private void RefreshHunt()
    {
        HuntCard = Hunt?.Invoke() is { IsActive: true } hunt
            ? new HomeHuntViewModel(hunt.TargetSprite, hunt.TargetName, hunt.CountText, hunt.ChanceText, new RelayCommand(() => navigate(hunt))) : null;
        Raise(nameof(HuntCard)); Raise(nameof(HasHunt));
    }
    public HomeHuntViewModel? HuntCard { get; private set; }
    public bool HasHunt => HuntCard is not null;

    // Acesso rapido: as ferramentas fixadas; "Personalizar" mostra todas, com a estrela
    private bool _isEditingTools;
    public bool IsEditingTools { get => _isEditingTools; set { if (Set(ref _isEditingTools, value)) { RefreshTools(); Raise(nameof(EditToolsText)); } } }
    public string EditToolsText => IsEditingTools ? "Concluir" : "Personalizar";
    public RelayCommand EditToolsCommand => _editTools ??= new RelayCommand(() => IsEditingTools = !IsEditingTools);
    private RelayCommand? _editTools;
    public bool HasNoTools => Tiles.Count == 0;

    public void RefreshTools()
    {
        if (_sav is { } sav) BuildTools(sav, (Contents?.Invoke() ?? default).Stored);
    }

    private void BuildTools(SaveFile sav, int stored)
    {
        var pages = Pages?.Invoke() ?? [];
        var pinned = Pinned?.Invoke() ?? [];
        var shown = IsEditingTools ? pages : [.. pinned.Select(id => pages.FirstOrDefault(p => ToolIds.Of(p) == id)).OfType<PageViewModel>()];
        Tiles = [.. shown.Select(page => new HomeTileViewModel(page.Icon, page.Title,
            page.IsAvailable ? TileDetail(page, sav, stored, sav.HasParty ? sav.PartyCount : 0) : ToolIds.Requirement(page),
            App.ShowShortcuts && !IsEditingTools ? page.Shortcut : "", pinned.Contains(ToolIds.Of(page)), IsEditingTools, page.IsAvailable,
            IsEditingTools ? new RelayCommand(() => TogglePin?.Invoke(page)) : new RelayCommand(() => navigate(page), () => page.IsAvailable)))];
        Raise(nameof(Tiles)); Raise(nameof(HasNoTools));
    }

    /// <summary>Cartao de status: o que importa antes de fechar o app (alteracoes, backup, espaco, arquivo).</summary>
    private List<HomeStatusViewModel> BuildStatus(SaveFile sav, int stored)
    {
        var list = new List<HomeStatusViewModel>();
        if (RomHack?.Invoke() is not null)
            list.Add(new HomeStatusViewModel("Jogo", "ROM modificada", true, RomHackCommand, "Este save tem dados que o jogo original não tem. Clique para ver o que muda."));
        var (dirty, count) = Pending?.Invoke() ?? (false, 0);
        list.Add(dirty
            ? new HomeStatusViewModel("Alterações", count switch { 0 => "Não salvas", 1 => "1 não salva", _ => $"{count} não salvas" }, true,
                ShowPendingCommand, "Ver a lista e salvar")
            : new HomeStatusViewModel("Alterações", "Tudo salvo", false, null, "O arquivo do save está igual ao que você vê"));

        var path = currentPath();
        var backup = path is null ? null : SaveBackup.LatestFor(path);
        list.Add(new HomeStatusViewModel("Último backup", backup is { } b ? WhenText(b) : "Nenhum ainda", false, BackupsCommand,
            "Antes de salvar por cima, o arquivo anterior vai para os backups. Clique para ver a lista."));

        int total = sav.BoxCount * sav.BoxSlotCount;
        if (total > 0)
            list.Add(new HomeStatusViewModel("Vagas nas caixas", $"{total - stored}/{total}", total - stored == 0, null,
                total - stored == 0 ? "As caixas estão cheias" : "Espaços livres para novos Pokémon"));

        if (path is not null)
            list.Add(new HomeStatusViewModel("Arquivo", ZipSaves.DisplayName(path), false, null, SaveIdentity.ShortPath(path)));
        return list;
    }

    private static string WhenText(DateTime when)
    {
        var days = (DateTime.Today - when.Date).Days;
        return days switch
        {
            0 => $"Hoje, {when:HH:mm}",
            1 => $"Ontem, {when:HH:mm}",
            < 7 => $"Há {days} dias",
            _ => when.ToString("dd/MM/yyyy"),
        };
    }

    private static string TileDetail(PageViewModel page, SaveFile sav, int stored, int partyCount) => page switch
    {
        BoxesPageViewModel => $"{sav.BoxCount} caixas · {stored} Pokémon",
        PartyPageViewModel => $"{partyCount} de 6",
        BankPageViewModel => "Guardar e trocar entre jogos",
        PokedexPageViewModel => "Todos os saves e o bank",
        TrainerPageViewModel => sav.OT,
        BagPageViewModel => "Itens por bolso",
        EncounterDbViewModel => "Onde e como obter",
        GiftDbViewModel => "Mystery Gift",
        SaveManagerViewModel => "Todos os saves da pasta",
        SearchPageViewModel => "Pokémon de todos os saves e do bank",
        GamePageViewModel => "Flags, recordes, atalhos e editores do jogo",
        BatchPageViewModel => "Alterar vários Pokémon de uma vez",
        ShinyHuntPageViewModel => "Contador, chances e onde encontrar",
        _ => "",
    };

    public GameArt? Art { get; private set; }
    public string GameName { get; private set; } = "";
    public string Trainer { get; private set; } = "";
    public string Facts { get; private set; } = "";
    public IReadOnlyList<HomeStatusViewModel> Status { get; private set; } = [];
    public IReadOnlyList<HomePartyViewModel> Party { get; private set; } = [];
    public bool HasParty => Party.Count > 0;
    public IReadOnlyList<HomeTileViewModel> Tiles { get; private set; } = [];
    public IReadOnlyList<HomeProgressViewModel> Collection { get; private set; } = [];
    public IReadOnlyList<HomeTimelineViewModel> TimelineEntries { get; private set; } = [];
    public bool HasTimeline => TimelineEntries.Count > 0;
    public bool HasNoTimeline => TimelineEntries.Count == 0;
}

/// <summary>Uma linha da linha do tempo do Início: quando, de onde veio a mudança e o que mudou.</summary>
public sealed class HomeTimelineViewModel(TimelineEntry entry, string when)
{
    public string When { get; } = when;
    /// <summary>"No jogo" (mudou fora do app, entre uma abertura e outra) ou "Salvo no app".</summary>
    public string Source { get; } = entry.Kind == "saved" ? "Salvo no app" : "No jogo";
    public bool IsFromApp => entry.Kind == "saved";
    public IReadOnlyList<string> Changes { get; } = entry.Changes;
    /// <summary>Sprites dos shinies novos (até 6).</summary>
    public IReadOnlyList<Bitmap?> Shinies { get; } = [.. entry.NewShinies.Take(6).Select(s => SpriteService.GetSpeciesSprite(s, true))];
    public bool HasShinies => Shinies.Count > 0;
}

/// <summary>Um Pokemon da equipe no topo do Inicio (clique abre na pagina Equipe).</summary>
public sealed class HomePartyViewModel(PKM pk, RelayCommand open)
{
    public Bitmap? Sprite { get; } = SpriteService.GetSprite(pk);
    public string Name { get; } = pk.IsEgg ? "Ovo" : pk.IsNicknamed ? pk.Nickname : CoreAdapter.GetSpeciesName(pk.Species);
    public string Level { get; } = pk.IsEgg ? "" : $"Nv. {pk.CurrentLevel}";
    public bool IsShiny { get; } = pk.IsShiny;
    public RelayCommand OpenCommand { get; } = open;
}

/// <summary>Uma linha do cartao de status do Inicio (com acao opcional ao clicar).</summary>
public sealed record HomeStatusViewModel(string Label, string Value, bool IsWarning, RelayCommand? Command, string Tip)
{
    public bool HasCommand => Command is not null;
}

/// <summary>Atalho grande para uma pagina.</summary>
public sealed record HomeTileViewModel(string Icon, string Title, string Detail, string Shortcut, bool IsPinned, bool IsEditing, bool IsAvailable, RelayCommand Command)
{
    public string Star => IsPinned ? "★" : "☆";
}

/// <summary>Uma barra da coleção.</summary>
public sealed record HomeProgressViewModel(string Label, int Done, int Total, string Tip)
{
    public string Value => $"{Done}/{Total}";
}

/// <summary>Caçada shiny em andamento neste jogo.</summary>
public sealed record HomeHuntViewModel(Bitmap? Sprite, string Name, string Count, string Chance, RelayCommand OpenCommand);
