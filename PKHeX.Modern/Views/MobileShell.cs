using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using PKHeX.Modern.Services;
using PKHeX.Modern.ViewModels;

namespace PKHeX.Modern.Views;

/// <summary>
/// Vista unica do Android: a mesma <see cref="MainView"/> do desktop, em paisagem. O arranjo de telefone (menu em ícones,
/// páginas próprias, alvos de 48) vem de <see cref="AdaptiveLayout"/>; aqui só entra a escala de telas menores que o
/// mínimo dele. Barras do sistema e recorte da câmera já ficam de fora na Activity.
/// </summary>
public sealed class MobileShell : UserControl
{
    private readonly ScaleTransform _scale = new();
    public MainView View { get; }

    public MobileShell(MainViewModel vm)
    {
        View = new MainView { DataContext = vm };
        Content = new LayoutTransformControl { LayoutTransform = _scale, Child = View };
        SizeChanged += (_, e) => Fit(e.NewSize);
        Loaded += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not { } top)
                return;
            top.BackRequested += (_, e) => { e.Handled = true; Back(vm); };
            // Links (releases, wiki) pelo Android: Process.Start nao existe la.
            Services.Links.Opener = url => top.Launcher.LaunchUriAsync(new Uri(url));
            // Como o MainWindow.Opened do desktop: limpa o APK de uma atualizacao anterior e verifica a release nova.
            Services.AutoUpdater.CleanupOld();
            // Traz o que mudou nas pastas externas do Bank desde a ultima abertura.
            // Traz os saves novos ou mudados da pasta de saves.
            _ = vm.SaveManager.RefreshAsync();
            if (MainView.BankFolders is { } folders)
                _ = SyncBankAsync(folders, top.StorageProvider, vm);
            if (vm.Settings is { Persist: true, CheckForUpdates: true })
                _ = vm.Help.CheckUpdatesAsync(silent: true);
        };
    }

    private static async System.Threading.Tasks.Task SyncBankAsync(Services.MobileBankFolders folders, Avalonia.Platform.Storage.IStorageProvider storage, MainViewModel vm)
    {
        await folders.SyncAllAsync(storage);
        vm.Bank.Reload();
    }

    /// <summary>Escala da tela inteira: 1, a não ser em telas menores que o mínimo do arranjo de telefone.</summary>
    public static double ScaleFor(Size size) =>
        size.Width <= 0 || size.Height <= 0 ? 1 : AdaptiveLayout.For(size.Width, size.Height, true).ShellScale;

    private void Fit(Size size)
    {
        var s = ScaleFor(size);
        _scale.ScaleX = _scale.ScaleY = s;
    }

    /// <summary>Botao Voltar do Android: fecha a pergunta aberta ou volta como o Esc do desktop.</summary>
    private static void Back(MainViewModel vm)
    {
        if (vm.Dialog is { } dialog)
            dialog.Complete(false);
        else
            vm.Back();
    }
}
