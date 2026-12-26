using System.Collections.Generic;
using System.Linq;
using PKHeX.Core;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

// Inicio: saves favoritos e recentes, ferramentas fixadas, "continuar de onde parei" e os numeros do save.
public sealed partial class MainViewModel
{
    /// <summary>Saves favoritos e recentes (Inicio e tela sem save).</summary>
    public SaveShelfViewModel Shelf { get; private set; } = null!;

    private void InitializeHome()
    {
        Shelf = new SaveShelfViewModel(Settings, p => _ = OpenAsync(p), () => _activeTab is { } t ? FullPath(t.Path) : null);
        Shelf.FavoritesChanged += SaveManager.RefreshFavorites;
        SaveManager.IsFavorite = Shelf.IsFavorite;
        SaveManager.ToggleFavoriteCommand = new RelayCommand(p => { if (p is SaveEntryViewModel e) Shelf.ToggleFavorite(e.Path); });
        SaveManager.RefreshFavorites();
        SaveManager.ShowError = text => ShowError(text);
        OpenSaves.CollectionChanged += (_, _) => NameTabs();
    }

    /// <summary>Saves oferecidos como destino, com o mesmo nome curto e sem ambiguidade das abas e do Início.</summary>
    private static IEnumerable<OtherSaveOption> SaveOptions(IReadOnlyList<SaveEntryViewModel> saves)
    {
        var names = SaveIdentity.Distinguish(saves.Select(e => (e.Path, e.Game, e.Entry.Trainer)));
        return saves.Select(e => new OtherSaveOption(e.Path, $"{e.Game} · {e.Entry.Trainer} — {names[e.Path]}"));
    }

    /// <summary>Dois saves do mesmo jogo e treinador nas abas: o nome ganha o minimo que os diferencia.</summary>
    private void NameTabs()
    {
        var names = SaveIdentity.Distinguish(OpenSaves.Select(t => (t.Path, t.Game, t.Sav.OT)));
        foreach (var tab in OpenSaves)
            tab.FileName = names[tab.Path];
    }

    // Continuar: a ultima pagina de trabalho deste save (Caixas, se ainda nao houve)
    private PageViewModel ContinuePage => _activeTab?.WorkPage is { IsAvailable: true } page ? page : Boxes;
    private void ContinueWork() => CurrentPage = ContinuePage;
    private void RememberWorkPage(PageViewModel page)
    {
        if (_activeTab is { } tab && page != Home && page != SaveManager)
            tab.WorkPage = page;
    }

    // Conteudo das caixas: lido uma vez e refeito so quando algo no save muda
    private (int Stored, int Species)? _contents;
    private (int Stored, int Species) Contents
    {
        get
        {
            if (_contents is { } known) return known;
            if (_sav is not { } sav) return default;
            int stored = 0;
            var species = new HashSet<ushort>();
            void Add(PKM pk) { if (!pk.IsEgg && pk.Species != 0 && pk.Species <= sav.MaxSpeciesID) species.Add(pk.Species); }
            try
            {
                for (int b = 0; b < sav.BoxCount; b++)
                    for (int s = 0; s < sav.BoxSlotCount; s++)
                        if (sav.GetBoxSlotAtIndex(b, s) is { } pk && !CoreAdapter.IsFree(pk)) { stored++; Add(pk); }
                if (sav.HasParty)
                    for (int i = 0; i < sav.PartyCount; i++) Add(sav.GetPartySlotAtIndex(i));
            }
            catch (System.Exception ex) { CrashLog.Stage("ler caixas para o Início", ex); }
            return (_contents = (stored, species.Count)).Value;
        }
    }

    // Ferramentas fixadas
    private IReadOnlyList<string> PinnedTools => ToolIds.Clean(Settings.FavoriteTools, AllPages);
    public bool IsPinned(PageViewModel page) => PinnedTools.Contains(ToolIds.Of(page));

    /// <summary>Fixa ou solta uma ferramenta no Inicio (menu de navegacao, paleta e o proprio Inicio).</summary>
    public void TogglePin(PageViewModel page)
    {
        var id = ToolIds.Of(page);
        if (id.Length == 0) return;
        var pinned = PinnedTools.ToList();
        bool removed = pinned.Remove(id);
        if (!removed) pinned.Add(id);
        Settings.FavoriteTools = pinned;
        Settings.Save();
        RefreshPins();
        Home.RefreshTools();
        Status = string.Format(Loc.T(removed ? "{0} saiu do acesso rápido do Início." : "{0} está no acesso rápido do Início."), Loc.T(page.Title));
    }

    private void RefreshPins()
    {
        foreach (var page in AllPages)
            page.IsPinned = IsPinned(page);
    }

    public RelayCommand TogglePinCommand => _togglePin ??= new RelayCommand(p => { if (p is PageViewModel page) TogglePin(page); });
    private RelayCommand? _togglePin;

    // Seletores da View, usados pelo Inicio, pelo guia e pelas telas vazias
    public System.Action? PickSave { get; set; }
    public System.Action? PickSavesFolder { get; set; }
    public RelayCommand PickSaveCommand => _pickSave ??= new RelayCommand(() => PickSave?.Invoke());
    public RelayCommand PickSavesFolderCommand => _pickFolder ??= new RelayCommand(() => PickSavesFolder?.Invoke());
    private RelayCommand? _pickSave, _pickFolder;
}
