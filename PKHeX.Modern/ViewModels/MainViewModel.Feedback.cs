using System;
using System.Threading.Tasks;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

/// <summary>Aviso que fica na tela até ser lido: erro (com o que tentar) ou resultado que pede um próximo passo.</summary>
public sealed record NoticeViewModel(string Icon, string Text, bool IsError, string ActionText, RelayCommand? Action, string SecondText, RelayCommand? Second, RelayCommand CloseCommand)
{
    public bool HasAction => Action is not null;
    public bool HasSecond => Second is not null;
}

// Relatar erro ou sugerir melhoria, e os avisos que esperam ser lidos.
public sealed partial class MainViewModel
{
    private FeedbackViewModel? _feedback;
    public FeedbackViewModel? Feedback { get => _feedback; private set { if (Set(ref _feedback, value)) Raise(nameof(HasFeedback)); } }
    public bool HasFeedback => Feedback is not null;
    public RelayCommand OpenFeedbackCommand => _openFeedback ??= new RelayCommand(OpenFeedback);
    private RelayCommand? _openFeedback;

    public void OpenFeedback()
    {
        IsMenuOpen = false;
        // Nome generico da tela: nada do save
        var screen = HasGuide ? "Primeiros passos" : IsHelpOpen ? Help.Title : HasSave ? CurrentPage.Title : SaveManager.Title;
        Feedback = new FeedbackViewModel(screen, WriteClipboard, CloseFeedback, Help.DiagnosticCommand);
    }
    public void CloseFeedback() => Feedback = null;

    private NoticeViewModel? _notice;
    public NoticeViewModel? Notice { get => _notice; private set { if (Set(ref _notice, value)) Raise(nameof(HasNotice)); } }
    public bool HasNotice => Notice is not null;
    public void CloseNotice() => Notice = null;

    /// <summary>Mostra um erro até ser lido. A mensagem diz o que falhou, o que ficou e o que tentar.</summary>
    public void ShowError(string text, string actionText = "", Action? action = null, string secondText = "", Action? second = null)
        => Notice = new("⚠", text, true, actionText, Wrap(action), secondText, Wrap(second), new RelayCommand(CloseNotice));

    public void ShowNotice(string icon, string text, string actionText = "", Action? action = null)
        => Notice = new(icon, text, false, actionText, Wrap(action), "", null, new RelayCommand(CloseNotice));

    private RelayCommand? Wrap(Action? action) => action is null ? null : new RelayCommand(() => { CloseNotice(); action(); });

    /// <summary>Erro que ninguém tratou (CrashLog): o app segue aberto e oferece o relato, sem mostrar a mensagem técnica.</summary>
    public void ReportUnexpected()
        => ShowError("Algo inesperado aconteceu, mas o app continua aberto. Confira se a última ação foi concluída antes de salvar.", "Relatar este problema", OpenFeedback);
}
