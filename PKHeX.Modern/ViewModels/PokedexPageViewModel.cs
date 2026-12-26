using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using PKHeX.Core;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

/// <summary>
/// Pokedex centralizada: todas as especies, com o que ha em todos os saves da pasta do Save Manager, no save
/// aberto (inclusive alteracoes nao salvas) e no bank. Filtros por situacao (possuida, faltando, shiny...),
/// geracao, tipo e fonte; resumo de living dex e shiny dex; detalhes com onde esta cada Pokemon.
/// </summary>
public sealed class PokedexPageViewModel : PageViewModel
{
    private readonly AppSettings _settings;
    private readonly Action<int, int> _goTo;
    private SaveFile? _sav;
    private IReadOnlyList<DexSource> _sources = [];
    // Saves da pasta ja lidos (caminho → data de gravacao + save), para nao reler arquivos que nao mudaram.
    private readonly Dictionary<string, (DateTime Write, SaveFile Sav)> _cache = new(StringComparer.OrdinalIgnoreCase);

    private readonly Func<string, string, string, IReadOnlyList<string>?, Task<bool>> _confirm;
    private readonly Action<string> _report;

    /// <param name="goTo">Ir ate um Pokemon do save aberto (caixa, slot; caixa -1 = equipe).</param>
    /// <param name="confirm">Confirmacao (titulo, mensagem, botao, detalhes) → true/false.</param>
    public PokedexPageViewModel(AppSettings settings, Action<int, int> goTo,
        Func<string, string, string, IReadOnlyList<string>?, Task<bool>>? confirm = null, Action<string>? status = null)
    {
        _settings = settings;
        _goTo = goTo;
        _confirm = confirm ?? ((_, _, _, _) => Task.FromResult(true));
        _report = status ?? (_ => { });
        SyncCommand = new RelayCommand(() => _ = SyncAsync(), () => _sav is { HasPokeDex: true } && !IsBusy && IsHardcore?.Invoke() != true);
        SyncAllCommand = new RelayCommand(() => _ = SyncAllAsync(), () => !IsBusy && _sources.Count(x => !x.IsBank) > 1 && IsHardcore?.Invoke() != true);
        RefreshCommand = new RelayCommand(() => _ = RefreshAsync());
        SelectCommand = new RelayCommand(p => { if (p is DexCardViewModel c) Selected = c; });
        SetGenerationCommand = new RelayCommand(p => GenerationFilter = p is int g && g != GenerationFilter ? g : null);
        Nuzlocke = new NuzlockeViewModel(goTo, _report);
        Generations = [.. Enumerable.Range(1, 9).Select(g => new GenerationFilterViewModel(g))];
        TypeOptions = ["Todos os tipos", .. GameInfo.Strings.types.Take(18)];
    }

    public override string Title => "Pokédex";
    public LivingDexViewModel? LivingDex { get; set; }
    /// <summary>Relatório de Nuzlocke do save aberto (terceira aba).</summary>
    public NuzlockeViewModel Nuzlocke { get; }
    // Aba atual: 0 = Coleção, 1 = Living Dex, 2 = Nuzlocke
    private int _view;
    private void SetView(int view)
    {
        if (!Set(ref _view, view, nameof(View)))
            return;
        foreach (var p in (string[])[nameof(ShowLivingDex), nameof(ShowCollection), nameof(ShowNuzlocke)])
            Raise(p);
        if (view == 1 && LivingDex is { Plan: null })
            _ = LivingDex.RefreshAsync();
        if (view == 2)
            Nuzlocke.Refresh(); // o save pode ter mudado desde a ultima vez
    }
    public int View => _view;
    public bool ShowLivingDex { get => _view == 1; set => SetView(value ? 1 : 0); }
    public bool ShowCollection => _view == 0;
    public bool ShowNuzlocke { get => _view == 2; set => SetView(value ? 2 : 0); }
    public RelayCommand ShowCollectionCommand => new(() => SetView(0));
    public RelayCommand ShowLivingDexCommand => new(() => SetView(1));
    public RelayCommand ShowNuzlockeCommand => new(() => SetView(2));
    public override string Icon => "📖";

    public override void Load(SaveFile sav)
    {
        _sav = sav;
        Nuzlocke.Load(sav);
        SyncCommand.NotifyCanExecuteChanged();
        foreach (var p in (string[])[nameof(CanEditDex), nameof(CanMakeEggs), nameof(HasShinyOption), nameof(DexCounts)]) Raise(p);
        RaiseSelectedDex();
    }

    /// <summary>Grava no save aberto com desfazer (o historico da pagina Jogo). Definido pelo MainViewModel.</summary>
    public Action<string, Action>? EditSave { get; set; }

    /// <summary>Completar/limpar a Pokedex do save aberto (Gen 1 a 9, menos Legends: Arceus).</summary>
    public bool CanEditDex => IsHardcore?.Invoke() != true && DexCompletion.IsSupported(_sav);
    /// <summary>Modo Hardcore (definido pelo MainViewModel): completar e sincronizar a Pokédex ficam desligados.</summary>
    public Func<bool>? IsHardcore { get; set; }
    /// <summary>Fábrica de ovos (comandos do MainViewModel): só no save aberto, fora do modo Hardcore e a partir da Gen 2.</summary>
    public RelayCommand? MissingEggsCommand { get; set; }
    public RelayCommand? FamilyEggsCommand { get; set; }
    public bool CanMakeEggs => IsHardcore?.Invoke() != true && EggFactory.IsSupported(_sav);
    public void RaiseHardcore()
    {
        Raise(nameof(CanMakeEggs));
        Raise(nameof(CanEditDex));
        RaiseSelectedDex();
        SyncCommand.NotifyCanExecuteChanged();
        SyncAllCommand.NotifyCanExecuteChanged();
    }
    public bool HasShinyOption => DexCompletion.HasShinyOption(_sav);
    private bool _includeShiny;
    /// <summary>Marca tambem as formas shiny como vistas (Gen 5 em diante).</summary>
    public bool IncludeShiny { get => _includeShiny; set => Set(ref _includeShiny, value); }
    public string DexCounts => _sav is { HasPokeDex: true } s ? DexCountText(s) : "";
    private static string DexCountText(SaveFile s) { var (seen, caught) = DexCompletion.Count(s); return $"Neste save: {seen} vistas · {caught} capturadas de {s.MaxSpeciesID}"; }

    public RelayCommand DexActionCommand => _dexAction ??= new(p => { if (p is string s && Enum.TryParse<DexAction>(s, out var a)) _ = ApplyDexAsync(a); });
    private RelayCommand? _dexAction;

    private async Task ApplyDexAsync(DexAction action)
    {
        if (_sav is not { } sav || !CanEditDex || EditSave is null)
            return;
        var shiny = HasShinyOption && IncludeShiny;
        var (title, message, ok, done) = action switch
        {
            DexAction.Complete => ("Completar a Pokédex?", $"Marca todas as {sav.MaxSpeciesID} espécies como vistas e capturadas no save aberto." + (sav.Generation >= 4 ? " Também marca formas, gêneros e idiomas." : "") + (shiny ? " As shiny também ficam como vistas." : "") + " Ctrl+Z desfaz; Salvar grava o arquivo.", "Completar", "Pokédex completa"),
            DexAction.SeenAll => ("Marcar todas como vistas?", $"Marca todas as {sav.MaxSpeciesID} espécies como vistas, sem mudar as capturadas." + (shiny ? " As shiny também ficam como vistas." : "") + " Ctrl+Z desfaz.", "Marcar vistas", "Todas as espécies vistas"),
            DexAction.CaughtNone => ("Tirar as capturadas?", "Desmarca todas as capturadas da Pokédex do save aberto; as vistas continuam. As caixas não mudam. Ctrl+Z desfaz.", "Tirar capturadas", "Capturadas desmarcadas"),
            _ => ("Limpar a Pokédex?", "Desmarca todas as espécies, vistas e capturadas, na Pokédex do save aberto. As caixas não mudam. Ctrl+Z desfaz.", "Limpar", "Pokédex limpa"),
        };
        if (!await _confirm(title, message, ok, null))
            return;
        EditSave(done, () => DexCompletion.Apply(sav, action, shiny));
        Raise(nameof(DexCounts));
        _report($"{done}. {DexCountText(sav)}. Salve para gravar.");
        await RefreshAsync();
    }

    /// <summary>Depois de desfazer/refazer na pagina: rele os numeros.</summary>
    public void AfterUndo() { Raise(nameof(DexCounts)); RaiseSelectedDex(); _ = RefreshAsync(); }

    // Especie escolhida na Pokedex do save aberto: desmarcar so ela (capturada ou vista)
    private ushort SelectedSpecies => Selected is { } c && _sav is { } s && c.Entry.Species <= s.MaxSpeciesID ? c.Entry.Species : (ushort)0;
    /// <summary>Mostra a secao "Na Pokedex do save aberto" no painel da especie.</summary>
    public bool CanEditSelectedDex => CanEditDex && SelectedSpecies != 0;
    public bool SelectedCaughtInSave => SelectedSpecies is var sp and > 0 && _sav!.GetCaught(sp);
    public bool SelectedSeenInSave => SelectedSpecies is var sp and > 0 && (_sav!.GetSeen(sp) || _sav.GetCaught(sp));
    public string SelectedDexText => SelectedCaughtInSave ? "Capturada" : SelectedSeenInSave ? "Vista, não capturada" : "Nunca vista";
    private void RaiseSelectedDex()
    {
        foreach (var p in (string[])[nameof(CanEditSelectedDex), nameof(SelectedCaughtInSave), nameof(SelectedSeenInSave), nameof(SelectedDexText)])
            Raise(p);
    }

    public RelayCommand SpeciesDexCommand => _speciesDex ??= new(p => { if (p is string s && Enum.TryParse<DexSpeciesAction>(s, out var a)) _ = ApplySpeciesDexAsync(a); });
    private RelayCommand? _speciesDex;

    private async Task ApplySpeciesDexAsync(DexSpeciesAction action)
    {
        if (_sav is not { } sav || !CanEditSelectedDex || EditSave is null || Selected is not { } card)
            return;
        var species = card.Entry.Species;
        var name = GameInfo.Strings.Species[species];
        if (action is DexSpeciesAction.Seen or DexSpeciesAction.Caught)
        {
            // Marcar nao apaga nada: sem pergunta (Ctrl+Z desfaz)
            bool caught = action == DexSpeciesAction.Caught;
            var marked = caught ? $"{name} marcada como capturada" : $"{name} marcada como vista";
            EditSave(marked, () => DexCompletion.ApplySpecies(sav, species, action));
            bool changed = caught ? sav.GetCaught(species) : sav.GetSeen(species) || sav.GetCaught(species);
            Raise(nameof(DexCounts));
            RaiseSelectedDex();
            _report(changed ? $"{marked}. {DexCountText(sav)}. Salve para gravar."
                       : $"{name} não está na Pokédex deste jogo: nada mudou.");
            await RefreshAsync();
            return;
        }
        var details = sav.Generation >= 4 ? " Vale para todas as formas, gêneros e idiomas da espécie." : "";
        var (title, message, ok, done) = action switch
        {
            DexSpeciesAction.NotCaught => ($"Tirar {name} das capturadas?",
                $"{name} deixa de ser capturada na Pokédex do save aberto e continua vista.{details} As caixas não mudam. Ctrl+Z desfaz; Salvar grava o arquivo.",
                "Tirar captura", $"{name} não está mais capturada"),
            _ => ($"Marcar {name} como nunca vista?",
                $"{name} deixa de ser vista e capturada na Pokédex do save aberto.{details} As caixas não mudam. Ctrl+Z desfaz; Salvar grava o arquivo.",
                "Marcar como nunca vista", $"{name} não está mais na Pokédex"),
        };
        if (!await _confirm(title, message, ok, null))
            return;
        EditSave(done, () => DexCompletion.ApplySpecies(sav, species, action));
        Raise(nameof(DexCounts));
        RaiseSelectedDex();
        _report($"{done}. {DexCountText(sav)}. Salve para gravar.");
        await RefreshAsync();
    }

    /// <summary>Sincronizar: registra na Pokedex do save aberto o que foi capturado/visto nos outros saves e o que voce tem guardado.</summary>
    public RelayCommand SyncCommand { get; }
    /// <summary>Sincronizar todos: o mesmo para cada save da pasta (os fechados sao gravados na hora, com backup).</summary>
    public RelayCommand SyncAllCommand { get; }

    public RelayCommand RefreshCommand { get; }
    public RelayCommand SelectCommand { get; }
    public RelayCommand SetGenerationCommand { get; }

    private IReadOnlyList<DexCardViewModel> _speciesCards = [];
    private IReadOnlyList<DexCardViewModel> _formCards = [];
    private IReadOnlyList<DexEntry> _species = [];
    /// <summary>Todos os cartoes da lista atual (especies ou formas/generos).</summary>
    public IReadOnlyList<DexCardViewModel> Cards => ShowForms ? _formCards : _speciesCards;

    private bool _showForms;
    /// <summary>Lista com cada forma e genero como entrada propria (Vulpix de Alola, Unown A–?, Pyroar ♀...).</summary>
    public bool ShowForms
    {
        get => _showForms;
        set
        {
            if (!Set(ref _showForms, value))
                return;
            var species = Selected?.Entry.Species;
            Raise(nameof(Cards));
            Selected = species is { } sp ? Cards.FirstOrDefault(c => c.Entry.Species == sp) : null;
            ApplyFilter();
        }
    }
    private bool _originOnly;
    /// <summary>
    /// Origin Dex (ideia do PKForge): a especie so conta como possuida por um Pokemon obtido na geracao em que ela
    /// (ou a forma regional) estreou: Bulbasaur da Gen 1, Vulpix de Alola da Gen 7. Visto/capturado nao muda.
    /// </summary>
    public bool OriginOnly { get => _originOnly; set { if (Set(ref _originOnly, value)) ApplyFilter(); } }

    // Categorias da lista "Formas e generos": cada uma pode ficar de fora da Living Dex (a forma normal sempre conta)
    private bool _regional = true, _gender = true, _alcremie = true, _otherForms = true;
    public bool IncludeRegional { get => _regional; set { if (Set(ref _regional, value)) ApplyFilter(); } }
    public bool IncludeGender { get => _gender; set { if (Set(ref _gender, value)) ApplyFilter(); } }
    public bool IncludeAlcremie { get => _alcremie; set { if (Set(ref _alcremie, value)) ApplyFilter(); } }
    public bool IncludeOtherForms { get => _otherForms; set { if (Set(ref _otherForms, value)) ApplyFilter(); } }
    private bool CategoryOn(DexFormCategory category) => category switch
    {
        DexFormCategory.Regional => _regional,
        DexFormCategory.Gender => _gender,
        DexFormCategory.Alcremie => _alcremie,
        DexFormCategory.Other => _otherForms,
        _ => true,
    };

    /// <summary>Cartoes que passam nos filtros (a grade e virtualizada: so os da tela sao montados).</summary>
    public IReadOnlyList<DexCardViewModel> VisibleCards { get; private set; } = [];

    private bool _isBusy;
    public bool IsBusy { get => _isBusy; private set { Set(ref _isBusy, value); SyncCommand.NotifyCanExecuteChanged(); SyncAllCommand.NotifyCanExecuteChanged(); } }
    public string Summary { get; private set; } = "";
    public string Stats { get; private set; } = "";
    // Legenda dos cartoes: o mesmo Pokemon em cinza (nunca vista) e colorido (vista), e a Poke Ball (capturada)
    public Avalonia.Media.Imaging.Bitmap? LegendUnseen => SpriteService.GetGraySpeciesSprite(25);
    public Avalonia.Media.Imaging.Bitmap? LegendSeen => SpriteService.GetSpeciesSprite(25, false);
    public Avalonia.Media.Imaging.Bitmap? LegendBall => SpriteService.GetBallSprite(4);

    // Filtros
    public IReadOnlyList<string> StatusOptions { get; } =
    [
        "Todas as espécies", "Possuídas", "Faltando (living dex)", "Shiny possuídas", "Shiny faltando (shiny dex)",
        "Capturadas na Pokédex", "Vistas, não capturadas", "Nunca vistas", "Alpha possuídas",
    ];
    private int _status;
    public int StatusIndex { get => _status; set { if (Set(ref _status, value)) ApplyFilter(); } }

    public IReadOnlyList<string> TypeOptions { get; }
    private int _type;
    public int TypeIndex { get => _type; set { if (Set(ref _type, value)) ApplyFilter(); } }

    public IReadOnlyList<string> SourceOptions { get; private set; } = ["Tudo (saves + bank)"];
    private int _source;
    public int SourceIndex
    {
        get => _source;
        set
        {
            if (value < 0 || !Set(ref _source, value))
                return;
            Raise(nameof(OnlyOpenSave));
            ApplyFilter();
        }
    }
    private DexSource? Source => _source > 0 && _source <= _sources.Count ? _sources[_source - 1] : null;

    /// <summary>Le so a Pokedex do save aberto, sem misturar com os outros saves nem com o bank.</summary>
    public bool OnlyOpenSave
    {
        get => Source is { IsOpenSave: true };
        set
        {
            var open = _sources.ToList().FindIndex(s => s.IsOpenSave);
            SourceIndex = value && open >= 0 ? open + 1 : 0;
            Raise(nameof(OnlyOpenSave));
        }
    }
    public bool HasOpenSave => _sources.Any(s => s.IsOpenSave);

    private string _search = "";
    public string Search { get => _search; set { if (Set(ref _search, value ?? "")) ApplyFilter(); } }

    public IReadOnlyList<GenerationFilterViewModel> Generations { get; }
    private int? _generation;
    public int? GenerationFilter
    {
        get => _generation;
        set
        {
            if (!Set(ref _generation, value))
                return;
            foreach (var g in Generations)
                g.IsActive = g.Generation == value;
            ApplyFilter();
        }
    }

    // Filtros avancados: recolhidos, com a conta dos ligados (Formas e as categorias entram na conta)
    private bool _showAdvanced;
    public bool ShowAdvancedFilters { get => _showAdvanced; set => Set(ref _showAdvanced, value); }
    public int AdvancedFilterCount => (_type != 0 ? 1 : 0) + (_generation is not null ? 1 : 0) + (_originOnly ? 1 : 0) + (_showForms ? 1 : 0)
        + (_showForms ? new[] { _regional, _gender, _alcremie, _otherForms }.Count(x => !x) : 0);
    public string AdvancedFilterText => AdvancedFilterCount == 0 ? Loc.T("Mais filtros") : string.Format(Loc.T("Mais filtros ({0})"), AdvancedFilterCount);
    public bool HasFilters => AdvancedFilterCount > 0 || _status != 0 || _source != 0 || _search.Length > 0;
    public RelayCommand ClearFiltersCommand => _clearFilters ??= new(() =>
    {
        _search = ""; _status = 0; _type = 0; _source = 0; _generation = null; _originOnly = false;
        _regional = _gender = _alcremie = _otherForms = true;
        foreach (var g in Generations) g.IsActive = false;
        ShowForms = false;
        foreach (var p in (string[])[nameof(Search), nameof(StatusIndex), nameof(TypeIndex), nameof(SourceIndex), nameof(OnlyOpenSave), nameof(GenerationFilter), nameof(OriginOnly),
            nameof(IncludeRegional), nameof(IncludeGender), nameof(IncludeAlcremie), nameof(IncludeOtherForms)]) Raise(p);
        ApplyFilter();
    });
    private RelayCommand? _clearFilters;

    private DexCardViewModel? _selected;
    public DexCardViewModel? Selected
    {
        get => _selected;
        set
        {
            if (_selected is not null)
                _selected.IsSelected = false;
            Set(ref _selected, value);
            if (value is not null)
                value.IsSelected = true;
            Raise(nameof(HasSelection));
            Raise(nameof(Locations));
            Raise(nameof(HasNoLocations));
            RaiseSelectedDex();
        }
    }
    public bool HasSelection => Selected is not null;
    public bool HasNoLocations => Locations.Count == 0;

    /// <summary>Painel sem espécie escolhida: progresso da coleção (antes ficava só uma frase no meio do cartão).</summary>
    public IReadOnlyList<DexProgressViewModel> Progress { get; private set; } = [];
    /// <summary>Quantas faltam (living dex) em cada geração; clicar filtra a lista por ela.</summary>
    public IReadOnlyList<DexMissingGenViewModel> MissingByGeneration { get; private set; } = [];
    public bool IsComplete => MissingByGeneration.Count == 0 && Cards.Count > 0;
    public RelayCommand ShowMissingCommand => _showMissing ??= new(p =>
    {
        if (p is not int g)
            return;
        StatusIndex = 2; // Faltando (living dex)
        GenerationFilter = g;
    });
    private RelayCommand? _showMissing;
    /// <summary>Escolhe a primeira espécie da lista que ainda falta (na ordem da Pokédex, depois da escolhida).</summary>
    public RelayCommand NextMissingCommand => _nextMissing ??= new(() =>
    {
        var list = VisibleCards.Where(c => !c.IsOwned).ToList();
        if (list.Count == 0)
            return;
        int after = Selected is null ? -1 : list.IndexOf(Selected);
        Selected = list[(after + 1) % list.Count];
    });
    private RelayCommand? _nextMissing;
    public RelayCommand ClearSelectionCommand => _clearSelection ??= new(() => Selected = null);
    private RelayCommand? _clearSelection;

    /// <summary>Onde esta cada Pokemon da especie selecionada (na fonte escolhida).</summary>
    public IReadOnlyList<DexLocationViewModel> Locations => Selected is not { } sel ? []
        : [.. sel.Entry.Owned.Where(l => Source is null || l.Source == Source)
            .OrderBy(l => _originOnly && l.OriginGeneration != sel.Entry.OriginGeneration)
            .ThenBy(l => !l.Source.IsOpenSave).ThenBy(l => l.Source.IsBank)
            .Select(l => new DexLocationViewModel(l, l.Source.IsOpenSave ? new RelayCommand(() => _goTo(l.Box, l.Slot)) : null,
                _originOnly && l.OriginGeneration != sel.Entry.OriginGeneration))];

    /// <summary>Le tudo de novo (em segundo plano). Chamado ao abrir a pagina.</summary>
    public async Task RefreshAsync()
    {
        if (IsBusy)
        {
            _refreshAgain = true; // mudou durante a leitura (ex.: marcar vista e logo capturada): le de novo no fim
            return;
        }
        _refreshAgain = false;
        IsBusy = true;
        Summary = "Lendo saves e bank...";
        Raise(nameof(Summary));
        try
        {
            var sav = _sav;
            var openPath = sav?.Metadata.FilePath;
            var folder = _settings.SavesFolder ?? SaveLibrary.DefaultFolder;
            var data = await Task.Run(() => PokedexService.Build(GetSaves(sav, openPath, folder), includeBank: true));
            var sources = data.Sources;
            _species = data.Species;

            var keep = Source?.Id;
            var selected = Selected?.Entry.Species;
            _sources = sources;
            SourceOptions = ["Tudo (saves + bank)", .. sources.Select(s => s.Name)];
            Raise(nameof(SourceOptions));
            _source = keep is null ? 0 : Math.Max(0, sources.ToList().FindIndex(s => s.Id == keep) + 1);
            Raise(nameof(SourceIndex));
            Raise(nameof(OnlyOpenSave));
            Raise(nameof(HasOpenSave));

            _speciesCards = Reuse(_speciesCards, data.Species);
            _formCards = Reuse(_formCards, data.Forms);
            Raise(nameof(Cards));
            Selected = selected is { } sp ? Cards.FirstOrDefault(c => c.Entry.Species == sp) : null;
            int saves = sources.Count(s => !s.IsBank);
            Summary = $"{saves} save(s) + bank · {PokedexService.MaxSpecies} espécies · {data.Forms.Count} formas e gêneros";
            Raise(nameof(Summary));
            ApplyFilter();
        }
        catch (Exception ex)
        {
            Summary = $"Erro ao montar a Pokédex: {FriendlyError.Text(ex)}";
            Raise(nameof(Summary));
        }
        finally
        {
            IsBusy = false;
        }
        if (_refreshAgain)
            await RefreshAsync();
    }
    private bool _refreshAgain;

    /// <summary>Mesmos cartoes com dados novos (a grade nao e recriada); cria se a quantidade mudou.</summary>
    private static IReadOnlyList<DexCardViewModel> Reuse(IReadOnlyList<DexCardViewModel> cards, IReadOnlyList<DexEntry> entries)
    {
        if (cards.Count != entries.Count)
            return [.. entries.Select(e => new DexCardViewModel(e))];
        for (int i = 0; i < entries.Count; i++)
            cards[i].Entry = entries[i];
        return cards;
    }

    /// <summary>
    /// Sincroniza a Pokedex do save aberto: especies capturadas em outros saves ou guardadas em qualquer lugar (caixas,
    /// equipe, bank) passam a capturadas; as so vistas em outros saves passam a vistas (quando o jogo permite).
    /// </summary>
    private async Task SyncAsync()
    {
        if (_sav is not { HasPokeDex: true } sav || _species.Count == 0 || IsHardcore?.Invoke() == true)
            return;
        var max = Math.Min(sav.MaxSpeciesID, PokedexService.MaxSpecies);
        bool Caught(ushort s) { try { return sav.GetCaught(s); } catch { return true; } }
        bool Seen(ushort s) { try { return sav.GetSeen(s); } catch { return true; } }
        var toCaught = _species.Where(e => e.Species <= max && !Caught(e.Species)
            && (e.CaughtIn.Any(x => !x.IsOpenSave) || e.Owned.Count > 0)).ToList();
        var toSeen = _species.Where(e => e.Species <= max && !Seen(e.Species) && !toCaught.Contains(e)
            && e.SeenIn.Any(x => !x.IsOpenSave)).ToList();
        if (toSeen.Count > 0 && !PokedexService.CanRegisterSeen(sav, toSeen[0].Species))
            toSeen.Clear(); // jogo que nao aceita "so vista" (Gen 7)
        var game = CoreAdapter.GetGameName(sav);
        if (toCaught.Count == 0 && toSeen.Count == 0)
        {
            _report($"A Pokédex de {game} já tem tudo o que os outros saves e o bank têm.");
            return;
        }
        var details = toCaught.Take(25).Select(e => $"✓ #{e.Species:000} {e.Name} → capturada")
            .Concat(toSeen.Take(10).Select(e => $"👁 #{e.Species:000} {e.Name} → vista")).ToList();
        if (toCaught.Count > 25 || toSeen.Count > 10)
            details.Add($"… {toCaught.Count + toSeen.Count} no total.");
        if (!await _confirm("Sincronizar a Pokédex?",
                $"Na Pokédex de {game}: {toCaught.Count} espécie(s) passam a capturadas (capturadas em outro save ou guardadas nas caixas/bank) e {toSeen.Count} a vistas. "
                + "Não entra no Ctrl+Z; o arquivo só muda ao salvar (e o anterior vai para os backups).",
                "Sincronizar", details))
            return;
        int caught = 0, seen = 0, skipped = 0;
        foreach (var e in toCaught)
        {
            if (PokedexService.RegisterCaught(sav, e.Species)) caught++;
            else skipped++;
        }
        foreach (var e in toSeen)
        {
            if (PokedexService.RegisterSeen(sav, e.Species)) seen++;
            else skipped++;
        }
        if (caught + seen > 0)
            Changed?.Invoke();
        _report($"Pokédex de {game}: {caught} capturada(s) e {seen} vista(s) registradas."
                + (skipped > 0 ? $" {skipped} ficaram de fora (não existem na Pokédex deste jogo ou o jogo não permite marcar só como vista)." : "")
                + " Salve o save para gravar.");
        await RefreshAsync();
    }

    /// <summary>Uma linha do plano de "Sincronizar todos": o save, o que muda e se e o save aberto.</summary>
    private sealed record SyncPlan(DexSource Source, SaveFile Sav, string Path, List<ushort> ToCaught, List<ushort> ToSeen);

    /// <summary>
    /// Sincroniza a Pokedex de todos os saves: o que foi capturado em qualquer save ou esta guardado em qualquer lugar
    /// (caixas, equipe, bank) passa a capturado em cada um; o que so foi visto passa a visto. Os saves fechados sao
    /// gravados na hora (o arquivo anterior vai para os backups); o save aberto muda na memoria e precisa ser salvo.
    /// </summary>
    private async Task SyncAllAsync()
    {
        if (_species.Count == 0 || IsHardcore?.Invoke() == true)
            return;
        IsBusy = true;
        List<SyncPlan> plans;
        try
        {
            var species = _species;
            var sources = _sources.Where(x => !x.IsBank).ToList();
            var openSav = _sav;
            plans = await Task.Run(() =>
            {
                var result = new List<SyncPlan>();
                foreach (var src in sources)
                {
                    var sav = src.IsOpenSave ? openSav : PokedexService.TryRead(src.Id);
                    if (sav is not { HasPokeDex: true })
                        continue;
                    var max = Math.Min(sav.MaxSpeciesID, PokedexService.MaxSpecies);
                    bool Caught(ushort sp) { try { return sav.GetCaught(sp); } catch { return true; } }
                    bool Seen(ushort sp) { try { return sav.GetSeen(sp); } catch { return true; } }
                    var toCaught = species.Where(e => e.Species <= max && !Caught(e.Species)
                        && (e.CaughtIn.Any(x => x.Id != src.Id) || e.Owned.Count > 0)).Select(e => e.Species).ToList();
                    var caughtSet = toCaught.ToHashSet();
                    var toSeen = species.Where(e => e.Species <= max && !caughtSet.Contains(e.Species) && !Seen(e.Species)
                        && e.SeenIn.Any(x => x.Id != src.Id)).Select(e => e.Species).ToList();
                    if (toSeen.Count > 0 && !PokedexService.CanRegisterSeen(sav, toSeen[0]))
                        toSeen.Clear(); // jogo que nao aceita "so vista" (Gen 7): nao promete o que nao vai entrar
                    if (toCaught.Count + toSeen.Count > 0)
                        result.Add(new SyncPlan(src, sav, src.Id, toCaught, toSeen));
                }
                return result;
            });
        }
        finally
        {
            IsBusy = false;
        }
        if (plans.Count == 0)
        {
            _report("Todas as Pokédex já têm tudo o que os outros saves e o bank têm.");
            return;
        }
        var details = plans.Select(x => $"{x.Source.Name}: {x.ToCaught.Count} capturada(s), {x.ToSeen.Count} vista(s)"
                                         + (x.Source.IsOpenSave ? " — salve depois" : "")).ToList();
        if (!await _confirm("Sincronizar todas as Pokédex?",
                $"{plans.Count} save(s) recebem as espécies capturadas ou vistas nos outros saves e as guardadas nas caixas/bank. "
                + "Os saves fechados são gravados agora (cada arquivo anterior vai para Saves › Backups); o save aberto muda na memória e precisa ser salvo.",
                "Sincronizar todos", details))
            return;

        IsBusy = true;
        _report("Sincronizando as Pokédex...");
        var results = new List<string>();
        int openChanged = 0;
        try
        {
            foreach (var plan in plans)
            {
                var (caught, seen, error) = await Task.Run(() =>
                {
                    int c = 0, v = 0;
                    foreach (var sp in plan.ToCaught)
                        if (PokedexService.RegisterCaught(plan.Sav, sp)) c++;
                    foreach (var sp in plan.ToSeen)
                        if (PokedexService.RegisterSeen(plan.Sav, sp)) v++;
                    if (plan.Source.IsOpenSave || c + v == 0)
                        return (c, v, (string?)null);
                    try
                    {
                        SaveBackup.BeforeOverwrite(ZipSaves.FileOf(plan.Path), "Sincronizar Pokédex", CoreAdapter.GetVersionName(plan.Sav.Version));
                        CoreAdapter.ExportSave(plan.Sav, plan.Path);
                        return (c, v, (string?)null);
                    }
                    catch (Exception ex)
                    {
                        return (c, v, FriendlyError.Text(ex));
                    }
                });
                if (plan.Source.IsOpenSave)
                    openChanged = caught + seen;
                results.Add(error is null
                    ? $"{plan.Source.Name}: {caught} capturada(s), {seen} vista(s)"
                    : $"{plan.Source.Name}: não gravado ({error})");
            }
        }
        finally
        {
            IsBusy = false;
        }
        if (openChanged > 0)
            Changed?.Invoke();
        _report("Pokédex sincronizadas. " + string.Join(" · ", results) + (openChanged > 0 ? " Salve o save aberto para gravar." : ""));
        await RefreshAsync();
    }

    private IEnumerable<(string, SaveFile, bool)> GetSaves(SaveFile? open, string? openPath, string folder)
    {
        if (open is not null)
            yield return (openPath ?? "aberto", open, true);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in System.IO.Directory.Exists(folder) ? System.IO.Directory.EnumerateFiles(folder, "*", System.IO.SearchOption.AllDirectories) : [])
        {
            seen.Add(path);
            if (openPath is not null && string.Equals(System.IO.Path.GetFullPath(path), System.IO.Path.GetFullPath(openPath), StringComparison.OrdinalIgnoreCase))
                continue;
            DateTime write;
            try { write = System.IO.File.GetLastWriteTimeUtc(path); } catch { continue; }
            if (!_cache.TryGetValue(path, out var hit) || hit.Write != write)
            {
                if (PokedexService.TryRead(path) is not { } read)
                    continue;
                _cache[path] = hit = (write, read);
            }
            yield return (path, hit.Sav, false);
        }
        foreach (var gone in _cache.Keys.Where(k => !seen.Contains(k)).ToList())
            _cache.Remove(gone);
    }

    private void ApplyFilter()
    {
        var source = Source;
        var query = _search.Trim();
        int scope = 0, owned = 0, shiny = 0, caught = 0, seen = 0, alpha = 0;
        foreach (var c in Cards)
        {
            c.Update(source, _originOnly);
            var e = c.Entry;
            bool inScope = (source is null || e.Species <= source.MaxSpecies)
                           && (!ShowForms || CategoryOn(e.Category))
                           && (_generation is null || e.Generation == _generation)
                           && (_type == 0 || e.Type1 == _type - 1 || e.Type2 == _type - 1);
            if (inScope)
            {
                scope++;
                if (c.IsOwned) owned++;
                if (c.IsShinyOwned) shiny++;
                if (c.IsCaught) caught++;
                if (c.IsSeen) seen++;
                if (c.IsAlphaOwned) alpha++;
            }
            bool status = _status switch
            {
                1 => c.IsOwned,
                2 => !c.IsOwned,
                3 => c.IsShinyOwned,
                4 => !c.IsShinyOwned,
                5 => c.IsCaught,
                6 => c.IsSeen && !c.IsCaught,
                7 => !c.IsSeen,
                8 => c.IsAlphaOwned,
                _ => true,
            };
            bool text = query.Length == 0 || e.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                        || e.FormName.Contains(query, StringComparison.OrdinalIgnoreCase)
                        || (ushort.TryParse(query.TrimStart('#'), out var n) && n == e.Species);
            c.IsVisible = inScope && status && text;
        }
        // Resumo do painel sem selecao: as quatro barras e quantas faltam em cada geracao (ignora o filtro de geracao)
        var missing = new int[10];
        foreach (var c in Cards)
        {
            var e = c.Entry;
            if (!c.IsOwned && e.Generation is >= 1 and <= 9 && (source is null || e.Species <= source.MaxSpecies) && (!ShowForms || CategoryOn(e.Category))
                && (_type == 0 || e.Type1 == _type - 1 || e.Type2 == _type - 1))
                missing[e.Generation]++;
        }
        Progress =
        [
            new DexProgressViewModel("Living dex", owned, scope),
            new DexProgressViewModel("Shiny dex", shiny, scope),
            new DexProgressViewModel("Capturadas na Pokédex", caught, scope),
            new DexProgressViewModel("Vistas", seen, scope),
        ];
        MissingByGeneration = [.. Enumerable.Range(1, 9).Where(g => missing[g] > 0)
            .Select(g => new DexMissingGenViewModel(g, missing[g], ShowMissingCommand))];
        Raise(nameof(Progress));
        Raise(nameof(MissingByGeneration));
        Raise(nameof(IsComplete));
        string Pct(int n) => scope == 0 ? "0%" : $"{100.0 * n / scope:0.#}%";
        var what = ShowForms ? "formas" : "espécies";
        Stats = $"Living dex {owned}/{scope} {what} ({Pct(owned)}) · Shiny dex {shiny}/{scope} ({Pct(shiny)}) · Capturadas na Pokédex {caught}/{scope} · Vistas {seen}/{scope}"
                + (alpha > 0 ? $" · Alpha {alpha}" : "");
        Raise(nameof(Stats));
        VisibleCards = [.. Cards.Where(c => c.IsVisible)];
        Raise(nameof(VisibleCards));
        Raise(nameof(Locations));
        Raise(nameof(HasNoLocations));
        Raise(nameof(VisibleCount));
        Raise(nameof(HasNoCards));
        Raise(nameof(AdvancedFilterText));
        Raise(nameof(HasFilters));
    }

    public bool HasNoCards => !IsBusy && VisibleCards.Count == 0 && Cards.Count > 0;
    public string VisibleCount => $"{VisibleCards.Count} {(ShowForms ? "forma(s)" : "espécie(s)")} na lista";
}

/// <summary>Cartao de uma especie na Pokedex (estado conforme a fonte escolhida).</summary>
public sealed class DexCardViewModel(DexEntry entry) : ViewModelBase
{
    private DexEntry _entry = entry;
    /// <summary>Dados da especie (trocados a cada leitura; o cartao continua o mesmo).</summary>
    public DexEntry Entry
    {
        get => _entry;
        set
        {
            if (value.Species != _entry.Species || value.Form != _entry.Form || value.Gender != _entry.Gender)
            {
                _spriteRequested = false;
                _sprite = null;
                Raise(nameof(Sprite));
            }
            _entry = value;
        }
    }
    public string Number => $"#{Entry.Species:000}";
    public string Name => Entry.Name;
    /// <summary>Nome da forma/genero (vazio na lista por especie ou na forma unica).</summary>
    public string FormName => Entry.FormName;
    public bool HasFormName => Entry.FormName.Length > 0;

    private Bitmap? _sprite;
    private bool _spriteRequested;
    /// <summary>O sprite pedido e o cinza (especie nunca vista)?</summary>
    private bool _spriteGray;
    /// <summary>
    /// Gerado em segundo plano na primeira vez que o cartao aparece na tela (a grade fica fluida). Especie nunca vista
    /// sai em tons de cinza; ao virar vista, o cartao pede o colorido.
    /// </summary>
    public Bitmap? Sprite
    {
        get
        {
            bool gray = !IsSeen;
            if (_spriteRequested && _spriteGray == gray)
                return _sprite;
            _spriteRequested = true;
            _spriteGray = gray;
            var (species, form, gender, context) = (Entry.Species, Entry.Form, Math.Max(0, (int)Entry.Gender), Entry.Context);
            Bitmap? cached;
            if (gray ? SpriteService.TryGetCachedGraySpeciesSprite(species, out cached, form, gender)
                     : SpriteService.TryGetCachedSpeciesSprite(species, false, out cached, form, gender))
                return _sprite = cached;
            _ = Task.Run(() => gray ? SpriteService.GetGraySpeciesSprite(species, form, gender, context)
                                    : SpriteService.GetSpeciesSprite(species, false, form, gender, context)).ContinueWith(t =>
            {
                if (_spriteGray != gray || Entry.Species != species || Entry.Form != form)
                    return; // o cartao mudou enquanto gerava
                _sprite = t.Result;
                Raise(nameof(Sprite));
            }, TaskScheduler.FromCurrentSynchronizationContext());
            return _sprite; // o anterior fica ate o novo chegar (sem piscar)
        }
    }

    /// <summary>Icone da Poke Ball no cartao: a especie esta capturada (na Pokedex de algum save ou guardada).</summary>
    public Bitmap? CaughtIcon => IsCaught ? SpriteService.GetBallSprite(4) : null;
    public Bitmap? ShinySprite => SpriteService.GetSpeciesSprite(Entry.Species, true, Entry.Form, Math.Max(0, (int)Entry.Gender), Entry.Context);

    public IReadOnlyList<TypeChip> Types
    {
        get
        {
            var names = GameInfo.Strings.types;
            IEnumerable<byte> types = Entry.Type1 == Entry.Type2 ? [Entry.Type1] : [Entry.Type1, Entry.Type2];
            return [.. types.Select(t => new TypeChip(t < names.Length ? names[t] : "?", (uint)Drawing.PokeSprite.TypeColor.GetTypeSpriteColor(t).ToArgb()))];
        }
    }
    public string GenerationText => $"Geração {Entry.Generation}";

    public int OwnedCount { get; private set; }
    public bool IsOwned => OwnedCount > 0;
    public bool IsShinyOwned { get; private set; }
    /// <summary>Tem um Alpha (Legends) desta especie/forma.</summary>
    public bool IsAlphaOwned { get; private set; }
    public bool IsCaught { get; private set; }
    public bool IsSeen { get; private set; }
    public bool IsMissing => !IsOwned;
    public string OwnedText => OwnedCount > 1 ? $"×{OwnedCount}" : "";
    public string CaughtText { get; private set; } = "";
    public string SeenText { get; private set; } = "";
    /// <summary>No Origin Dex: guardadas, mas obtidas em outra geracao (nao contam).</summary>
    public int OtherOriginCount { get; private set; }
    public string StatusText => IsOwned ? $"Possuída ({OwnedCount})"
        : OtherOriginCount > 0 ? $"Só de outra geração ({OtherOriginCount}): falta uma da Gen {Entry.OriginGeneration}"
        : IsCaught ? "Capturada na Pokédex, mas nenhuma guardada" : IsSeen ? "Vista" : "Nunca vista";
    public string Tooltip => $"{Number} {Name}{(HasFormName ? $" ({FormName})" : "")} · {StatusText}{(IsShinyOwned ? " · ✨ shiny" : "")}{(IsAlphaOwned ? " · alpha" : "")}";

    private bool _isVisible = true;
    public bool IsVisible { get => _isVisible; set => Set(ref _isVisible, value); }
    private bool _isSelected;
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    /// <summary>Recalcula o estado para a fonte escolhida (null = tudo); no Origin Dex, so contam os da geracao de estreia.</summary>
    public void Update(DexSource? source, bool originOnly = false)
    {
        bool In(DexSource s) => source is null || s == source;
        var all = Entry.Owned.Where(l => In(l.Source)).ToList();
        var owned = originOnly ? all.Where(l => l.OriginGeneration == Entry.OriginGeneration).ToList() : all;
        OtherOriginCount = all.Count - owned.Count;
        var caughtIn = Entry.CaughtIn.Where(In).ToList();
        var seenIn = Entry.SeenIn.Where(In).ToList();
        OwnedCount = owned.Count;
        IsShinyOwned = owned.Any(l => l.IsShiny);
        IsAlphaOwned = owned.Any(l => l.IsAlpha);
        IsCaught = caughtIn.Count > 0 || all.Count > 0;
        IsSeen = IsCaught || seenIn.Count > 0;
        CaughtText = caughtIn.Count == 0 ? "nenhum save" : string.Join(", ", caughtIn.Select(s => s.Name));
        SeenText = seenIn.Count == 0 ? "nenhum save" : string.Join(", ", seenIn.Select(s => s.Name));
        foreach (var p in (string[])[nameof(OwnedCount), nameof(OtherOriginCount), nameof(IsOwned), nameof(IsShinyOwned), nameof(IsAlphaOwned), nameof(FormName), nameof(HasFormName), nameof(Number), nameof(Name), nameof(IsCaught), nameof(IsSeen), nameof(IsMissing), nameof(CaughtIcon),
                     nameof(OwnedText), nameof(CaughtText), nameof(SeenText), nameof(StatusText), nameof(Tooltip)])
            Raise(p);
        if (_spriteRequested && _spriteGray == IsSeen)
            Raise(nameof(Sprite)); // virou vista (ou deixou de ser): troca o sprite cinza/colorido
    }
}

/// <summary>Um Pokemon possuido, na lista de detalhes.</summary>
public sealed class DexLocationViewModel(DexLocation location, RelayCommand? goCommand, bool otherOrigin = false)
{
    public string Source => location.Source.Name;
    public string Where => location.Where + (location.FormName.Length > 0 ? $" · {location.FormName}" : "") + (location.IsAlpha ? " · alpha" : "")
        + (otherOrigin ? (location.OriginGeneration > 0 ? $" · obtido na Gen {location.OriginGeneration}" : " · origem desconhecida") : "");
    public bool IsShiny => location.IsShiny;
    public RelayCommand? GoCommand { get; } = goCommand;
    public bool CanGo => GoCommand is not null;
}

/// <summary>Uma barra do resumo da Pokédex (living dex, shiny dex, capturadas, vistas).</summary>
public sealed record DexProgressViewModel(string Label, int Done, int Total)
{
    public double Percent => Total == 0 ? 0 : 100.0 * Done / Total;
    public string Text => $"{Done}/{Total}";
}

/// <summary>Geração com espécies faltando no resumo da Pokédex (clique filtra por ela).</summary>
public sealed record DexMissingGenViewModel(int Generation, int Missing, RelayCommand Command)
{
    public string Label => $"Gen {Generation}";
    public string Text => Missing == 1 ? "falta 1" : $"faltam {Missing}";
}
