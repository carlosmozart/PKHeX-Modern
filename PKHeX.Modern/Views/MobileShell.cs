using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
    private readonly TranslateTransform _lift = new();
    private readonly LayoutTransformControl _host;
    private double _keyboard;
    private IInputPane? _pane;
    public MainView View { get; }

    public MobileShell(MainViewModel vm)
    {
        View = new MainView { DataContext = vm };
        Content = _host = new LayoutTransformControl { LayoutTransform = _scale, Child = View, RenderTransform = _lift };
        SizeChanged += (_, e) => { Fit(e.NewSize); PostLift(); };
        AddHandler(GotFocusEvent, (_, _) => PostLift(), Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        Loaded += (_, _) => { if (TopLevel.GetTopLevel(this) is { } top) Attach(top); };
    }

    private MainViewModel VM => (MainViewModel)View.DataContext!;
    private TopLevel? _top;
    private bool _started;
    /// <summary>Teclado da janela (os testes trocam por um simulado: o Avalonia sem tela não tem).</summary>
    public static Func<TopLevel, IInputPane?> PaneOf { get; set; } = top => top.InputPane;

    /// <summary>
    /// A tela entrou numa Activity. Teclado e Voltar são da janela dela; a mesma tela passa de uma Activity para outra
    /// (<see cref="App"/>), então o que é da anterior sai antes (<see cref="Detach"/>).
    /// </summary>
    private void Attach(TopLevel top)
    {
        if (_top == top)
            return;
        Detach();
        _top = top;
        top.BackRequested += OnBack;
        if ((_pane = PaneOf(top)) is { } pane)
        {
            pane.StateChanged += OnPaneChanged;
            SetKeyboard(pane.State == InputPaneState.Open ? Bounds.Height - pane.OccludedRect.Y : 0);
        }
        // Links (releases, wiki) pelo Android: Process.Start nao existe la.
        Services.Links.Opener = url => _top is { } now ? now.Launcher.LaunchUriAsync(new Uri(url)) : System.Threading.Tasks.Task.FromResult(false);
        if (App.MobileRestart is not null)
            VM.RestartAppRequested = RestartAsync;
        if (_started)
            return;
        // Uma vez por processo, e não por Activity.
        _started = true;
        // Como o MainWindow.Opened do desktop: limpa o APK de uma atualizacao anterior e verifica a release nova.
        Services.AutoUpdater.CleanupOld();
        Services.AutoUpdater.BeforeHandoff = VM.ConfirmLeaveAsync;
        // Traz os saves novos ou mudados da pasta de saves.
        _ = VM.SaveManager.RefreshAsync();
        // Traz o que mudou nas pastas externas do Bank desde a ultima abertura.
        if (MainView.BankFolders is { } folders)
            _ = SyncBankAsync(folders, top.StorageProvider, VM);
        if (VM.Settings is { Persist: true, CheckForUpdates: true })
            _ = VM.Help.CheckUpdatesAsync(silent: true);
    }

    /// <summary>A Activity saiu: solta os eventos dela, os acessos a arquivos que ela abriu e a subida da tela.</summary>
    private void Detach()
    {
        if (_top is not { } top)
            return;
        top.BackRequested -= OnBack;
        if (_pane is { } pane)
            pane.StateChanged -= OnPaneChanged;
        (_top, _pane) = (null, null);
        _keyboard = 0;
        LimitList(null, 0);
        _lift.Y = 0;
        MainView.BankFolders?.DropHandles();
        MainView.Documents?.DropHandles();
        MainView.SaveFolder?.DropHandle();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Detach();
    }

    private void OnPaneChanged(object? sender, InputPaneStateEventArgs e)
        => SetKeyboard(e.NewState == InputPaneState.Open ? Bounds.Height - e.EndRect.Y : 0);

    private void OnBack(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        e.Handled = true;
        Back(VM);
    }

    /// <summary>Reinicia pela Activity de agora, e não pela que estava aberta quando a tela foi criada.</summary>
    private async System.Threading.Tasks.Task RestartAsync()
    {
        if (await VM.ConfirmCloseAsync())
            App.MobileRestart?.Invoke();
    }

    private static async System.Threading.Tasks.Task SyncBankAsync(Services.MobileBankFolders folders, Avalonia.Platform.Storage.IStorageProvider storage, MainViewModel vm)
    {
        vm.RecoverBank();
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

    /// <summary>Altura coberta pelo teclado (0 = fechado). A tela sobe só o bastante para o campo em foco continuar à vista.</summary>
    public void SetKeyboard(double height)
    {
        _keyboard = Math.Max(0, height);
        PostLift();
    }

    // Depois do layout: o campo acabou de ganhar foco, ou a tela mudou de tamanho com a barra do sistema.
    private void PostLift() => Dispatcher.UIThread.Post(Lift, DispatcherPriority.Background);

    private void Lift()
    {
        double lift = 0;
        AutoCompleteBox? list = null;
        // Medido dentro do que sobe: a posição não depende de quanto a tela já subiu.
        if (_keyboard > 0 && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Control field && field.TranslatePoint(default, _host) is { } at)
        {
            list = field.FindAncestorOfType<AutoCompleteBox>(includeSelf: true);
            var height = field.Bounds.Height * _scale.ScaleY;
            lift = LiftFor(at.Y, height, Bounds.Height, _keyboard, list is not null);
            if (list is not null)
                LimitList(list, (Bounds.Height - _keyboard - (at.Y - lift) - height - ListMargin) / _scale.ScaleY);
        }
        if (list is null)
            LimitList(null, 0);
        _lift.Y = -lift;
    }

    // A lista de sugestões não sabe do teclado: alta demais, ela subiria e cobriria o próprio campo.
    private (AutoCompleteBox Box, double Height)? _limited;
    private void LimitList(AutoCompleteBox? box, double height)
    {
        if (_limited is { } old && old.Box != box)
        {
            old.Box.SetCurrentValue(AutoCompleteBox.MaxDropDownHeightProperty, old.Height);
            _limited = null;
        }
        if (box is null)
            return;
        _limited ??= (box, box.MaxDropDownHeight);
        box.SetCurrentValue(AutoCompleteBox.MaxDropDownHeightProperty, Math.Min(_limited.Value.Height, Math.Max(48, height)));
    }
    private const double ListMargin = 8;

    /// <summary>
    /// Quanto a tela sobe para um campo aparecer acima do teclado: nada, se ele já aparece; senão, até ficar perto do topo,
    /// mas nunca mais do que o teclado cobre (sobraria uma faixa vazia). Com lista de sugestões, sobe até o topo: a lista
    /// abre embaixo do campo e ocupa o resto.
    /// </summary>
    public static double LiftFor(double top, double height, double view, double keyboard, bool hasList = false)
    {
        const double margin = 12, above = 40; // acima: o rótulo do campo
        if (keyboard > 0 && hasList)
            return Math.Max(0, top - ListMargin);
        if (keyboard <= 0 || top + height + margin <= view - keyboard)
            return 0;
        return Math.Clamp(top - above, 0, keyboard);
    }

    /// <summary>Botao Voltar do Android: fecha a pergunta aberta ou volta como o Esc do desktop.</summary>
    private static void Back(MainViewModel vm)
    {
        if (vm.IsWaiting)
            return;
        if (vm.Dialog is { } dialog)
            dialog.Complete(false);
        else
            vm.Back();
    }
}
