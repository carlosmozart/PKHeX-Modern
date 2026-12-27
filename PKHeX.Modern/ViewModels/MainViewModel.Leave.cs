using System;
using System.Linq;
using System.Threading.Tasks;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

// Sair do app: fechar a janela, reiniciar (idioma, nomes do jogo, importação, atualização) e entregar o APK ao instalador.
// Todos passam por aqui, para nenhum caminho descartar uma edição, um save ou uma mudança do Bank sem perguntar.
public sealed partial class MainViewModel
{
    /// <summary>Quanto esperar por uma gravação ou pela pasta do Bank antes de perguntar o que fazer.</summary>
    public static TimeSpan LeaveTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Leva para as pastas externas o que ainda não chegou lá (Android; nulo onde o Bank grava direto na pasta).</summary>
    public Func<TimeSpan, Task<BankFlush>>? FlushBankFolders { get; set; }

    private bool _leaving, _reopenGuide, _bankBehind;

    private string _waitText = "";
    /// <summary>Espera antes de sair (gravação ou pasta do Bank): cobre a tela, para nada mudar enquanto isso.</summary>
    public string WaitText { get => _waitText; private set { if (Set(ref _waitText, value)) Raise(nameof(IsWaiting)); } }
    public bool IsWaiting => WaitText.Length > 0;

    /// <summary>Há algo a perguntar ou a esperar antes de sair, em qualquer aba (a edição não aplicada não marca o save).</summary>
    public bool HasUnfinishedWork => Editor is { IsModified: true } || OpenSaves.Any(t => t.IsDirty || t.Saving is not null)
        || OtherSave.IsDirty || !OtherSave.FinishSavingAsync().IsCompleted;

    /// <summary>
    /// Pergunta tudo o que se perderia ao sair. Nada é descartado aqui: se qualquer resposta for "voltar", a edição, a aba e
    /// o guia continuam como estavam. False também quando já há uma saída em andamento.
    /// </summary>
    public async Task<bool> ConfirmLeaveAsync()
    {
        if (_leaving)
            return false;
        _leaving = true;
        try
        {
            if (!await WaitForSavesAsync() || !await ConfirmDiscardEditAsync() || !await ConfirmUnsavedAsync() || !await WaitForBankAsync())
                return false;
            if (_reopenGuide)
                ReopenGuideAfterRestart();
            return true;
        }
        finally { _leaving = false; }
    }

    /// <summary>Como <see cref="ConfirmLeaveAsync"/>, e já devolve ao Bank o que não chegou ao arquivo do save. Só para quem vai sair em seguida.</summary>
    public async Task<bool> ConfirmCloseAsync()
    {
        if (!await ConfirmLeaveAsync())
            return false;
        BankVault.CloseAll(); // o que saiu do Bank e nao chegou ao arquivo do save volta para la
        // A devolucao pode ter mudado uma pasta externa. Sem pergunta: a copia do app ja esta certa e vai na proxima abertura.
        if (!_bankBehind && FlushBankFolders is { } flush)
            await WaitAsync(flush(LeaveTimeout), Loc.T("Levando as mudanças do Bank para a pasta…"));
        return true;
    }

    private async Task<T> WaitAsync<T>(Task<T> task, string text)
    {
        if (task.IsCompleted)
            return await task;
        WaitText = text;
        try { return await task; }
        finally { WaitText = ""; }
    }

    private async Task<bool> WaitForSavesAsync()
    {
        while (true)
        {
            var saving = Task.WhenAll([.. OpenSaves.Select(FinishSavingAsync), OtherSave.FinishSavingAsync()]);
            if (await WaitAsync(EndsInTime(saving), Loc.T("Terminando de gravar o save…")))
                return true;
            // Sair agora poderia deixar o arquivo pela metade: esperar ou continuar no app.
            if (!await ConfirmAsync("O save ainda está sendo gravado", "O arquivo não respondeu a tempo. Sair agora poderia deixá-lo pela metade.", "Esperar mais", "Voltar", icon: "⏳"))
                return false;
        }

        static async Task<bool> EndsInTime(Task task)
        {
            if (task.IsCompleted || await Task.WhenAny(task, Task.Delay(LeaveTimeout)) == task) { await task; return true; }
            return false;
        }
    }

    private async Task<bool> ConfirmUnsavedAsync()
    {
        var dirty = OpenSaves.Where(t => t.IsDirty).ToList();
        if (dirty.Count > 0 && !await ConfirmAsync("Alterações não salvas",
                dirty.Count == 1
                    ? $"{dirty[0].FileName} tem alterações que ainda não foram exportadas. Fechar o PKHeX Modern vai descartá-las."
                    : $"{dirty.Count} saves abertos têm alterações que ainda não foram exportadas. Fechar o PKHeX Modern vai descartá-las.",
                "Descartar alterações", "Voltar", isDanger: true, details: [.. dirty.Select(t => $"● {t.FileName} ({t.Game})"), .. ReturnNote([.. dirty.Select(t => t.History)])]))
            return false;
        return !OtherSave.IsDirty || await ConfirmAsync("Outro save não salvo",
            $"O outro save ({OtherSave.FileName}, na página Bank) tem alterações que ainda não foram gravadas.", "Fechar sem salvar", "Voltar", isDanger: true, details: ReturnNote(OtherSave.History));
    }

    private async Task<bool> WaitForBankAsync()
    {
        _bankBehind = false;
        if (FlushBankFolders is not { } flush)
            return true;
        var result = await WaitAsync(flush(LeaveTimeout), Loc.T("Levando as mudanças do Bank para a pasta…"));
        _bankBehind = result != BankFlush.Done;
        return !_bankBehind || await ConfirmAsync("A pasta do Bank não está em dia",
            result == BankFlush.TimedOut
                ? "A pasta externa ainda não respondeu. As mudanças estão guardadas no app e vão para a pasta na próxima abertura."
                : "Não foi possível gravar na pasta externa. As mudanças estão guardadas no app e vão para a pasta na próxima abertura.",
            "Continuar mesmo assim", "Voltar", icon: "📁");
    }
}
