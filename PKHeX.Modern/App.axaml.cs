using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using PKHeX.Modern.ViewModels;
using PKHeX.Modern.Views;

namespace PKHeX.Modern;

public sealed class App : Application
{
    public static System.Action? MobileExit { get; set; }
    /// <summary>Fecha e abre o app de novo (Android).</summary>
    public static System.Action? MobileRestart { get; set; }

    /// <summary>
    /// Uma Activity foi destruida: solta o que ainda aponta para ela (o app inteiro vive mais que a tela). O que a
    /// Activity seguinte ja trocou fica, porque a antiga costuma ser destruida depois de a nova abrir.
    /// </summary>
    public static void ReleaseMobileHost(object activity)
    {
        bool Mine(System.Delegate? d) => ReferenceEquals(d?.Target, activity);
        if (Mine(MobileExit)) MobileExit = null;
        if (Mine(MobileRestart)) MobileRestart = null;
        if (Mine(Services.AutoUpdater.InstallApk)) Services.AutoUpdater.InstallApk = null;
        if (Mine(Services.DiagnosticReport.ShareText)) Services.DiagnosticReport.ShareText = null;
        if (Mine(Services.EmulatorSaves.HasAccess)) Services.EmulatorSaves.HasAccess = null;
        if (Mine(Services.EmulatorSaves.RequestAccess)) Services.EmulatorSaves.RequestAccess = null;
    }

    /// <summary>Atalhos de teclado na interface (coluna Ctrl+N, botao ⌨); falso no Android, que e por toque.</summary>
    public static bool ShowShortcuts { get; set; } = true;
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        // Sprites sao pixel art. O SpriteService ja os entrega ampliados 4x com nearest neighbor; na tela, a reducao
        // final usa bilinear simples (LowQuality, sem mipmaps): pixels nitidos e do mesmo tamanho em qualquer escala.
        // Com None puro, escalas nao inteiras (ex.: 125% do Windows) deixam linhas de pixel duplicadas e o sprite torto.
        // RenderOptions nao pode ser definido em estilo, por isso o tratador de classe vale para toda Image.
        Avalonia.Controls.Image.SourceProperty.Changed.AddClassHandler<Avalonia.Controls.Image>((img, _) =>
            Avalonia.Media.RenderOptions.SetBitmapInterpolationMode(img, Avalonia.Media.Imaging.BitmapInterpolationMode.LowQuality));
    }

    /// <summary>Primeira abertura (idioma nunca escolhido): usa o idioma do sistema, ou ingles se o app nao o tiver.</summary>
    private static void ChooseFirstLanguage(Services.AppSettings settings)
    {
        if (settings.UiLanguage is not null)
            return;
        settings.UiLanguage = Services.Loc.Detect(System.Globalization.CultureInfo.CurrentUICulture);
        settings.Save();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = Services.AppSettings.Load();
            // Idioma antes de criar qualquer tela: os tratadores traduzem os textos conforme aparecem.
            ChooseFirstLanguage(settings);
            Services.Loc.Load(settings.UiLanguage);
            Services.Loc.Hook();
            RequestedThemeVariant = settings.DarkTheme ? ThemeVariant.Dark : ThemeVariant.Light;
            Theme.AppTheme.SetFont(settings.FontKey);
            Theme.AppTheme.Apply(Theme.AppTheme.Find(settings.ThemeKey));
            Theme.AccentTheme.Apply(Theme.AccentTheme.Find(settings.AccentColor));
            var vm = new MainViewModel(settings);
            Services.CrashLog.Install(_ => vm.ReportUnexpected());
            // O app fechou no meio da ultima abertura? (antes de qualquer abertura automatica)
            var leftover = Services.OpenGuard.TakeLeftover();
            var path = desktop.Args is [{ } arg, ..] && System.IO.File.Exists(arg) ? arg : null;
            var window = new MainWindow { DataContext = vm };
            // O save abre depois que a janela aparece, pelo caminho assincrono (a janela nao fica em branco esperando).
            window.Opened += (_, _) => _ = vm.StartupAsync(path, leftover, openLast: true);
            desktop.MainWindow = window;
        }
        // Android: cada Activity pede a tela a esta funcao. A preparacao fica aqui, e nao na criacao do processo, que
        // o sistema tambem sobe sem tela nenhuma (ex.: o instalador lendo o APK pelo FileProvider).
        if (ApplicationLifetime is IActivityApplicationLifetime mobile)
            mobile.MainViewFactory = MobileView;
        base.OnFrameworkInitializationCompleted();
    }

    private MobileShell? _mobileShell;

    /// <summary>A tela do Android, uma so: uma Activity nova recebe a mesma (outra repetiria os eventos da primeira).</summary>
    private Avalonia.Controls.Control MobileView()
    {
        if (_mobileShell is null)
            return _mobileShell = CreateMobileShell();
        if (_mobileShell.Parent is Avalonia.Controls.ContentControl previous)
            previous.Content = null; // a Activity anterior ainda nao foi destruida
        return _mobileShell;
    }

    private MobileShell CreateMobileShell()
    {
        var settings = Services.AppSettings.Load();
        if (!settings.AndroidUpdatesReady)
        {
            settings.CheckForUpdates = settings.AutoUpdate = settings.AndroidUpdatesReady = true;
            settings.Save();
        }
        var root = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "PKHeX.Modern");
        settings.SavesFolder = System.IO.Path.Combine(root, "documents");
        Services.SaveLibrary.PrivateCopies = true;
        Services.SaveBackup.Folder = System.IO.Path.Combine(root, "backups");
        Services.BankStorage.Root = System.IO.Path.Combine(root, "bank");
        ChooseFirstLanguage(settings);
        Services.Loc.Load(settings.UiLanguage);
        Services.Loc.Hook();
        RequestedThemeVariant = settings.DarkTheme ? ThemeVariant.Dark : ThemeVariant.Light;
        Theme.AppTheme.SetFont(settings.FontKey);
        Theme.AppTheme.Apply(Theme.AppTheme.Find(settings.ThemeKey));
        Theme.AccentTheme.Apply(Theme.AccentTheme.Find(settings.AccentColor));
        // Pastas externas no Android sao copias privadas sincronizadas (Services/MobileBankFolders); caminhos de outro sistema nao valem.
        MainViewModel? created = null;
        var bankFolders = new Services.MobileBankFolders(root, msg => { if (created is not null) created.Status = msg; });
        settings.ExternalBankFolders.RemoveAll(p => !bankFolders.IsMirror(p));
        var vm = created = new MainViewModel(settings);
        Services.CrashLog.Install(_ => vm.ReportUnexpected());
        var leftover = Services.OpenGuard.TakeLeftover();
        MainView.BankFolders = bankFolders;
        MainView.Documents = new Services.MobileDocuments(root);
        MainView.SaveFolder = new Services.MobileSaveFolder(root, MainView.Documents);
        ShowShortcuts = false;
        var shell = new MobileShell(vm);
        // O celular nao abre save sozinho: so o aviso, se o app fechou ao abrir um save na ultima vez.
        // Tambem sem aviso nenhum: na primeira abertura limpa, e por aqui que o guia aparece.
        Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = vm.StartupAsync(null, leftover, openLast: false), Avalonia.Threading.DispatcherPriority.Background);
        return shell;
    }

    /// <summary>Alterna entre claro e escuro em tempo real. Retorna true se ficou escuro.</summary>
    public static bool ToggleTheme()
    {
        if (Current is not { } app)
            return true;
        var dark = app.ActualThemeVariant != ThemeVariant.Dark;
        app.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        return dark;
    }
}
