using System;
using System.Threading.Tasks;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

/// <summary>
/// "Relatar erro ou sugerir melhoria": escolhe o destino e só então abre o navegador. O app não envia nada: a pessoa
/// revisa e publica no GitHub. Se o navegador não abrir, dá para copiar o link ou um modelo de texto.
/// </summary>
public sealed class FeedbackViewModel : ViewModelBase
{
    private readonly string _screen;
    private readonly Func<string, Task>? _copy;
    private readonly Action _close;

    public FeedbackViewModel(string screen, Func<string, Task>? copy, Action close, RelayCommand diagnostic)
    {
        (_screen, _copy, _close) = (screen, copy, close);
        DiagnosticCommand = diagnostic;
        ReportCommand = new RelayCommand(() => _ = OpenAsync(UpdateChecker.IssuesUrl), () => !_opening);
        IdeaCommand = new RelayCommand(() => _ = OpenAsync(UpdateChecker.IdeasUrl), () => !_opening);
        QuestionCommand = new RelayCommand(() => _ = OpenAsync(UpdateChecker.DiscussionsUrl), () => !_opening);
        CopyBugCommand = new RelayCommand(() => _ = CopyAsync(FeedbackTemplates.Bug(_screen), "Modelo de relato copiado. Cole no formulário e complete."));
        CopyIdeaCommand = new RelayCommand(() => _ = CopyAsync(FeedbackTemplates.Idea(), "Modelo de sugestão copiado. Cole na discussão e complete."));
        CopyLinkCommand = new RelayCommand(() => _ = CopyAsync(FailedUrl!, "Link copiado. Cole no navegador."), () => FailedUrl is not null);
        CloseCommand = new RelayCommand(close);
    }

    private bool _opening;
    public RelayCommand ReportCommand { get; }
    public RelayCommand IdeaCommand { get; }
    public RelayCommand QuestionCommand { get; }
    public RelayCommand CopyBugCommand { get; }
    public RelayCommand CopyIdeaCommand { get; }
    public RelayCommand CopyLinkCommand { get; }
    public RelayCommand DiagnosticCommand { get; }
    public RelayCommand CloseCommand { get; }

    /// <summary>Link que o sistema não abriu (mostra "Copiar link").</summary>
    public string? FailedUrl { get; private set; }
    public bool HasFailed => FailedUrl is not null;
    private string _message = "";
    public string Message { get => _message; private set { if (Set(ref _message, value)) Raise(nameof(HasMessage)); } }
    public bool HasMessage => Message.Length > 0;

    /// <summary>Abre um destino, uma vez por clique.</summary>
    public async Task OpenAsync(string url)
    {
        if (_opening) return;
        SetOpening(true);
        bool opened;
        try { opened = await Links.OpenAsync(url); }
        finally { SetOpening(false); }
        FailedUrl = opened ? null : url;
        Raise(nameof(FailedUrl)); Raise(nameof(HasFailed));
        CopyLinkCommand.NotifyCanExecuteChanged();
        if (opened) _close();
        else Message = "Não foi possível abrir o navegador. Copie o link e abra você mesmo.";
    }

    private void SetOpening(bool value)
    {
        _opening = value;
        ReportCommand.NotifyCanExecuteChanged(); IdeaCommand.NotifyCanExecuteChanged(); QuestionCommand.NotifyCanExecuteChanged();
    }

    private async Task CopyAsync(string text, string done)
    {
        try
        {
            if (_copy is null) throw new InvalidOperationException();
            await _copy(text);
            Message = done;
        }
        catch { Message = "Não foi possível copiar."; }
    }
}
