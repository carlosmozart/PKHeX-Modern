using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

/// <summary>
/// Saves favoritos e recentes, no Inicio e na tela sem save. Usa o resumo que o Save Manager ja leu; o que ainda nao foi
/// lido chega depois, em segundo plano. Um favorito cujo arquivo sumiu continua na lista, avisando, e nunca abre outro.
/// </summary>
public sealed class SaveShelfViewModel(AppSettings settings, Action<string> open, Func<string?> current) : ViewModelBase
{
    /// <summary>Recentes mostrados alem dos favoritos.</summary>
    private const int MaxRecent = 6;
    private int _run;

    public IReadOnlyList<ShelfSaveViewModel> Items { get; private set; } = [];
    public bool HasItems => Items.Count > 0;
    public bool IsEmpty => Items.Count == 0;
    /// <summary>Leituras em segundo plano (os testes esperam por elas).</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;
    /// <summary>Favoritos mudaram: o Save Manager atualiza as estrelas.</summary>
    public event Action? FavoritesChanged;

    public bool IsFavorite(string path) => settings.FavoriteSaves.Any(p => Same(p, path));

    public void ToggleFavorite(string path)
    {
        if (settings.FavoriteSaves.RemoveAll(p => Same(p, path)) == 0)
            settings.FavoriteSaves.Add(path);
        settings.Save();
        Refresh();
        FavoritesChanged?.Invoke();
    }

    public void Refresh()
    {
        int run = ++_run;
        var now = current();
        var paths = settings.FavoriteSaves.Where(p => !Same(p, now)).Select(p => (Path: p, Favorite: true)).ToList();
        paths.AddRange(settings.RecentSaves.Where(p => !Same(p, now) && !IsFavorite(p) && ZipSaves.Exists(p)).Take(MaxRecent).Select(p => (p, false)));
        Build(paths);
        var pending = Items.Where(i => i is { Entry: null, IsMissing: false }).Select(i => i.Path).ToList();
        if (pending.Count > 0)
            Loading = LoadAsync(pending, paths, run);
    }

    private async Task LoadAsync(IReadOnlyList<string> pending, List<(string, bool)> paths, int run)
    {
        await Task.Run(() => { foreach (var p in pending) SaveLibrary.ReadCached(p); });
        if (run != _run)
            return; // a lista mudou enquanto lia
        // Um recente que deixou de ser save sai; um favorito fica, com o aviso.
        Build([.. paths.Where(p => p.Item2 || SaveLibrary.Cached(p.Item1) is not null)], read: true);
    }

    private void Build(IReadOnlyList<(string Path, bool Favorite)> paths, bool read = false)
    {
        var found = paths.Select(p => (p.Path, p.Favorite, Entry: SaveLibrary.Cached(p.Path))).ToList();
        var names = SaveIdentity.Distinguish(found.Select(f => (f.Path, f.Entry?.Game ?? "", f.Entry?.Trainer ?? "")));
        Items = [.. found.Select(f => new ShelfSaveViewModel(f.Path, names[f.Path], f.Entry, f.Favorite,
            missing: !ZipSaves.Exists(f.Path), unreadable: read && f.Entry is null, () => open(f.Path), () => ToggleFavorite(f.Path)))];
        Raise(nameof(Items)); Raise(nameof(HasItems)); Raise(nameof(IsEmpty));
    }

    private static bool Same(string a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Um save da estante (clique abre numa aba).</summary>
public sealed class ShelfSaveViewModel
{
    public ShelfSaveViewModel(string path, string name, SaveEntry? entry, bool favorite, bool missing, bool unreadable, Action open, Action toggle)
    {
        (Path, FileName, Entry, IsFavorite, IsMissing, IsUnreadable) = (path, name, entry, favorite, missing, unreadable && !missing);
        OpenCommand = new RelayCommand(open, () => CanOpen);
        ToggleFavoriteCommand = new RelayCommand(toggle);
    }

    public string Path { get; }
    public string FileName { get; }
    public SaveEntry? Entry { get; }
    public bool IsFavorite { get; }
    /// <summary>O arquivo saiu do lugar, foi renomeado ou o acesso a pasta foi retirado.</summary>
    public bool IsMissing { get; }
    /// <summary>O arquivo existe, mas nao foi lido como save.</summary>
    public bool IsUnreadable { get; }
    public bool HasProblem => IsMissing || IsUnreadable;
    public bool CanOpen => !HasProblem;

    public GameArt? Art => Entry is { } e ? GameArt.Get(e.Version) : null;
    public string Game => Entry?.Game ?? FileName;
    public string Detail => HasProblem ? FileName : Entry is { } e ? $"{e.Trainer} · {e.PlayTime} · {FileName}" : "";
    public string When => Entry is { } e ? string.Format(Loc.T("Gravado em {0}"), e.LastWrite.ToString("dd/MM/yyyy HH:mm")) : "";
    public string Problem => IsMissing ? Loc.T("Arquivo não encontrado ou sem acesso. Ele pode ter sido movido ou renomeado.")
        : IsUnreadable ? Loc.T("O arquivo existe, mas não foi lido como save.") : "";
    public string Star => IsFavorite ? "★" : "☆";
    public string StarTip => IsFavorite ? Loc.T("Tirar dos favoritos") : Loc.T("Marcar como favorito");
    private IReadOnlyList<Bitmap>? _party;
    public IReadOnlyList<Bitmap> PartySprites => _party ??= [.. (Entry?.Party ?? []).Select(SpriteService.GetSprite).OfType<Bitmap>()];
    public RelayCommand OpenCommand { get; }
    public RelayCommand ToggleFavoriteCommand { get; }
}
