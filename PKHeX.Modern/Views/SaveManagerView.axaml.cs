using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using PKHeX.Modern.ViewModels;

namespace PKHeX.Modern.Views;

public sealed partial class SaveManagerView : UserControl
{
    public SaveManagerView() => InitializeComponent();

    // No celular nao ha altura para o cabecalho fixo: ele passa para dentro da rolagem.
    private MainViewModel? _app;
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _app = this.GetVisualAncestors().OfType<MainView>().FirstOrDefault()?.DataContext as MainViewModel;
        if (_app is not null) _app.PropertyChanged += OnAppChanged;
        PlaceHeader();
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_app is not null) _app.PropertyChanged -= OnAppChanged;
        _app = null;
    }
    private void OnAppChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsPhone)) PlaceHeader();
    }
    private void PlaceHeader()
    {
        Panel target = _app?.IsPhone == true ? HeaderHost : SavesPane;
        if (Header.Parent == target) return;
        (Header.Parent as Panel)?.Children.Remove(Header);
        target.Children.Insert(0, Header);
    }

    private SaveManagerViewModel? VM => DataContext as SaveManagerViewModel;
    private void OnCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Border card && e.GetCurrentPoint(card).Properties.IsLeftButtonPressed
            && (e.Source as Control)?.FindAncestorOfType<Button>() is null && e.Source is not Button)
            card.Focus();
    }

    /// <summary>Puxar a lista para baixo (toque) relê a pasta, ou os backups; a roda some quando termina.</summary>
    private async void OnPullRefresh(object? sender, RefreshRequestedEventArgs e)
    {
        var deferral = e.GetDeferral();
        try
        {
            if (VM is { } vm)
                await (vm.ShowBackups ? vm.RefreshBackupsAsync() : vm.RefreshAsync());
        }
        finally
        {
            deferral.Complete();
        }
    }

    /// <summary>Duplo clique no cartao abre o save.</summary>
    private void OnCardDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Control)?.FindAncestorOfType<Button>(includeSelf: true) is not null)
            return; // dois cliques rapidos no ⚖ (guardar e soltar) nao abrem o save
        if ((sender as Control)?.DataContext is SaveEntryViewModel entry)
            VM?.OpenCommand.Execute(entry);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.F5)
        {
            VM?.RefreshCommand.Execute(null);
            e.Handled = true;
        }
        if (e.Handled || VM is not { ShowSaves: true } vm || e.KeyModifiers != KeyModifiers.None) return;
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        if (focused is TextBox or ComboBox or CheckBox) return;
        var cards = this.GetVisualDescendants().OfType<Border>()
            .Where(c => c.Classes.Contains("saveCard") && c.IsEffectivelyVisible && c.DataContext is SaveEntryViewModel).ToArray();
        if (cards.Length == 0) return;
        var current = focused as Border;
        if (e.Key == Key.Enter && current?.DataContext is SaveEntryViewModel entry)
        {
            vm.OpenCommand.Execute(entry); e.Handled = true; return;
        }
        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return;
        if (focused is Button && current is null) return;
        Border? next = cards.FirstOrDefault();
        if (current is not null && cards.Contains(current) && current.TranslatePoint(new(current.Bounds.Width / 2, current.Bounds.Height / 2), this) is { } origin)
        {
            next = cards.Where(c => c != current).Select(c => (Card: c, Point: c.TranslatePoint(new(c.Bounds.Width / 2, c.Bounds.Height / 2), this)))
                .Where(p => p.Point is { } pt && (e.Key switch { Key.Left => pt.X < origin.X - 1, Key.Right => pt.X > origin.X + 1, Key.Up => pt.Y < origin.Y - 1, _ => pt.Y > origin.Y + 1 }))
                .OrderBy(p => { var pt = p.Point!.Value; double dx = System.Math.Abs(pt.X - origin.X), dy = System.Math.Abs(pt.Y - origin.Y); return e.Key is Key.Left or Key.Right ? dx + dy * 4 : dy + dx * 4; })
                .Select(p => p.Card).FirstOrDefault();
        }
        if (next is not null) { next.Focus(); next.BringIntoView(); }
        e.Handled = true;
    }

    /// <summary>Restaurar como...: escolhe o arquivo de destino (sugere a pasta do save de origem e o nome original).</summary>
    private async void OnRestoreAs(object? sender, RoutedEventArgs e)
    {
        if (VM is not { } vm || (sender as Control)?.DataContext is not BackupEntryViewModel backup
            || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
            return;
        var start = backup.Source is { } src && System.IO.Path.GetDirectoryName(src) is { } dir && System.IO.Directory.Exists(dir)
            ? await storage.TryGetFolderFromPathAsync(dir) : null;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Restaurar backup como",
            SuggestedFileName = backup.SaveName,
            SuggestedStartLocation = start,
        });
        if (file?.TryGetLocalPath() is { } path)
            await vm.RestoreToAsync(backup, path);
    }

    private void OnChooseFolder(object? sender, RoutedEventArgs e) => _ = ChooseFolderAsync(VM, TopLevel.GetTopLevel(this)?.StorageProvider);

    /// <summary>Escolher a pasta de saves (cabeçalho, tela vazia e guia). Cancelar não muda nada.</summary>
    public static async System.Threading.Tasks.Task ChooseFolderAsync(SaveManagerViewModel? target, IStorageProvider? provider)
    {
        if (target is not { } vm || provider is not { } storage)
            return;
        // Android: a pasta do seletor nao tem caminho; o app le os saves dela (Services/MobileSaveFolder).
        if (MainView.SaveFolder is { } mobile)
        {
            try
            {
                if (await mobile.ChooseAsync(storage) is null)
                    return;
                vm.RaiseFolder();
                await vm.RefreshAsync();
            }
            catch (System.Exception ex)
            {
                Services.CrashLog.Write(ex);
                vm.ReportStatus("Não foi possível usar a pasta: " + Services.FriendlyError.Text(ex));
            }
            return;
        }
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Pasta de saves", AllowMultiple = false });
        if (folders.FirstOrDefault()?.TryGetLocalPath() is { } path)
            vm.Folder = path;
    }
}
