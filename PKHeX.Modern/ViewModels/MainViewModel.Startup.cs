using System.Collections.Generic;
using System.Threading.Tasks;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

// Inicializacao: depois que a tela aparece, avisa se o app fechou ao abrir um save na ultima vez (OpenGuard) e so
// entao abre o save da linha de comando ou o ultimo save, pelo caminho assincrono (a interface continua respondendo).
public sealed partial class MainViewModel
{
    private IReadOnlyList<BankReturn>? _recovered;
    /// <summary>
    /// Devolve ao Bank o que a sessao anterior deixou no meio, uma vez por abertura. No Android a sincronizacao da pasta externa
    /// tambem chama: antes disso, um arquivo guardado no cofre pareceria apagado no app e sairia da pasta.
    /// </summary>
    public IReadOnlyList<BankReturn> RecoverBank() => _recovered ??= BankVault.Recover();

    /// <param name="path">Save da linha de comando (null: nenhum).</param>
    /// <param name="leftover">Marcador que sobrou da ultima vez (OpenGuard.TakeLeftover).</param>
    /// <param name="openLast">Abrir o ultimo save se a preferencia estiver ligada (desktop).</param>
    public async Task StartupAsync(string? path, OpenMarker? leftover, bool openLast)
    {
        // O app fechou no meio (sistema, queda de energia): o que saiu do Bank e nao foi gravado num save volta para la.
        var recovered = RecoverBank();
        if (recovered.Count > 0) Bank.Reload();
        if (leftover is not null)
        {
            bool share;
            try
            {
                share = await ConfirmAsync(Loc.T("O app fechou ao abrir um save"),
                    string.Format(Loc.T("Na última vez, o PKHeX Modern fechou ao abrir {0} ({1}). Quer compartilhar o diagnóstico para ajudar a corrigir?"), leftover.File, leftover.GameName),
                    Loc.T("Compartilhar diagnóstico"), Loc.T("Agora não"), icon: "⚠");
            }
            finally
            {
                OpenGuard.End(); // o aviso ja foi mostrado
            }
            if (share)
                await Help.ShareDiagnosticAsync();
        }
        bool opensLast = path is null && openLast && Settings.OpenLastSaveOnStartup && HasLastSave;
        OfferGuide(somethingElseFirst: leftover is not null || path is not null || opensLast);
        if (path is not null)
            await OpenAsync(path);
        else if (openLast && Settings.OpenLastSaveOnStartup && HasLastSave)
        {
            // O ultimo save derrubou o app: nao abre sozinho dessa vez (quebra o laco de fechar a cada abertura).
            if (leftover is not null && OpenGuard.Matches(leftover, Settings.LastSavePath))
                Status = string.Format(Loc.T("{0} não foi aberto sozinho porque o app fechou ao abrir este save na última vez."), leftover.File);
            else
                await OpenAsync(Settings.LastSavePath!);
        }
        if (recovered.Count > 0)
            ReportReturned(recovered, "O app fechou antes de salvar. Voltaram para o Bank:");
    }
}
