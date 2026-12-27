using System;
using System.Linq;
using System.Threading.Tasks;
using PKHeX.Core;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

/// <summary>
/// Um save pronto para ser gravado: os bytes do arquivo e o estado do app no momento em que foram montados. So vira "salvo"
/// quando o arquivo escolhido pelo usuario estiver gravado e conferido, e so para o que entrou nestes bytes.
/// </summary>
public sealed class PreparedSave
{
    public required byte[] Data { get; init; }
    /// <summary>Arquivo do save (ou "zip|entrada"); null quando o destino e um documento novo, sem copia no app.</summary>
    public string? Path { get; init; }
    public string? Backup { get; init; }
    internal SaveFile Sav { get; init; } = null!;
    internal SlotHistory? History { get; init; }
    internal SaveTabViewModel? Tab { get; init; }
    internal int Changes { get; init; }
    internal int HistoryCount { get; init; }
    internal BankVault.SavePass Vault { get; init; } = null!;
    internal TaskCompletionSource Done { get; } = new();
}

// Gravar o save: preparar (bytes e intencao registrada), entregar no arquivo do usuario e so entao confirmar.
public sealed partial class MainViewModel
{
    /// <summary>
    /// Android: como entregar o conteudo no documento original do caminho (null: e um arquivo comum). A View preenche, porque o
    /// acesso aos documentos depende da janela.
    /// </summary>
    public Func<string, Func<byte[], Task>?>? DocumentFor { get; set; }

    /// <summary>Espera a gravacao desta aba que ainda estiver em andamento (fechar no meio nao diria o que chegou ao arquivo).</summary>
    private static Task FinishSavingAsync(SaveTabViewModel tab) => tab.Saving?.Done.Task ?? Task.CompletedTask;

    private static bool IsSameFile(string? a, string? b)
        => a is not null && b is not null && string.Equals(ZipSaves.FileOf(a), ZipSaves.FileOf(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Dois saves do mesmo .zip: um espera o outro, porque cada gravacao parte do zip inteiro que esta no disco.</summary>
    internal Task FinishSavingFileAsync(string path) => Task.WhenAll(OpenSaves.Where(t => IsSameFile(t.Path, path)).Select(FinishSavingAsync));

    /// <summary>O arquivo (ou o zip) esta aberto numa aba ou no painel "Outro save": nao pode ser trocado por fora.</summary>
    public bool IsFileOpen(string path) => OpenSaves.Any(t => IsSameFile(t.Path, path)) || IsSameFile(OtherSave.FilePath, path);

    /// <summary>
    /// Monta os bytes e registra a intencao de gravar, sem tocar no destino nem marcar nada como salvo. Null se nao deu (o motivo
    /// fica em <see cref="SaveError"/>). Quem chama termina com <see cref="ConfirmSave"/> ou <see cref="AbortSave"/>.
    /// </summary>
    /// <param name="path">Arquivo do save; num documento do Android, a copia privada dele. Null: documento novo.</param>
    /// <param name="remote">O destino e um documento: a gravacao termina depois, fora daqui.</param>
    public PreparedSave? PrepareSave(string? path, bool remote) => Prepare(path, remote, track: true);

    private PreparedSave? Prepare(string? path, bool remote, bool track)
    {
        SaveError = null;
        SaveBlockedByEdit = false;
        if (_sav is null)
            return null;
        if (Editor is { IsModified: true } editor && !editor.CanApply)
        {
            SaveError = "A edição do Pokémon ainda não pode ser aplicada no modo legal. Corrija a legalidade ou descarte a edição antes de salvar.";
            SaveBlockedByEdit = true;
            Status = SaveError;
            return null;
        }
        try
        {
            if (Editor is { IsModified: true } edit) edit.ApplyCommand.Execute(null);
            ApplyPendingPages(); // mochila mudada na tela e ainda nao aplicada
            var reason = path is not null && path.Equals(CurrentSavePath, StringComparison.OrdinalIgnoreCase) ? "Salvar" : "Salvar como";
            var backup = path is null ? null : SaveBackup.BeforeOverwrite(ZipSaves.FileOf(path), reason, CoreAdapter.GetVersionName(_sav.Version));
            var data = path is null ? _sav.Write().ToArray() : CoreAdapter.BuildSaveFile(_sav, path);
            var vault = BankVault.Capture(track ? _history : null);
            vault.Begin(path is null ? null : ZipSaves.FileOf(path), data, remote);
            var save = new PreparedSave
            {
                Data = data, Path = path, Backup = backup, Vault = vault, History = _history, Tab = _activeTab,
                Changes = _activeTab?.Changes ?? 0, HistoryCount = _history?.Count ?? 0,
                Sav = remote ? _sav.Clone() : _sav, // ate a entrega terminar, o save aberto pode mudar
            };
            if (remote && _activeTab is { } tab) tab.Saving = save;
            return save;
        }
        catch (Exception ex)
        {
            SafeFile.MarkIntact(ex); // o destino ainda nem foi aberto
            ReportNotSaved(ex);
            return null;
        }
    }

    /// <summary>O arquivo do usuario foi gravado e conferido: vale para o save e o momento em que os bytes foram montados.</summary>
    public void ConfirmSave(PreparedSave save, string? where = null)
    {
        save.Vault.Confirm(); // o que foi e veio do Bank passa a valer junto com o arquivo
        var tab = save.Tab;
        if (tab is null || tab.History == save.History) // senao, a aba ja mostra outro conteudo (recarregada do disco)
        {
            bool unchanged = tab is null || tab.Changes == save.Changes;
            if (tab == _activeTab)
            {
                if (unchanged) IsDirty = false;
                else { _historyAtSave = save.HistoryCount; OnHistoryChanged(); }
            }
            else if (tab is not null)
            {
                tab.HistoryAtSave = save.HistoryCount;
                if (unchanged) tab.IsDirty = false;
            }
            // Gravado pelo app: entra na linha do tempo como "Salvo no app" (não se confunde com o progresso no jogo)
            if (tab is not null && save.Path is { } path && path.Equals(tab.Path, StringComparison.OrdinalIgnoreCase))
                try { tab.Timeline = SaveTimeline.Record(tab.Path, save.Sav, "saved"); }
                catch (Exception ex) { CrashLog.Write(ex); } // o arquivo ja esta gravado
        }
        End(save);
        where ??= save.Path is { } p ? ZipSaves.IsZipPath(p, out _, out _) ? ZipSaves.DisplayName(p) : p : "";
        Status = save.Backup is null
            ? $"Salvo em {where}"
            : $"Salvo em {where}. Backup do arquivo anterior: {System.IO.Path.GetFileName(save.Backup)} (Saves › Backups).";
    }

    /// <summary>O arquivo do usuario nao foi gravado: tudo continua pendente, como antes de tentar.</summary>
    public void AbortSave(PreparedSave save, Exception ex)
    {
        save.Vault.Abort(SafeFile.IsIntact(ex));
        End(save);
        Status = "A mudança ainda não chegou ao arquivo original.";
    }

    private static void End(PreparedSave save)
    {
        if (save.Tab is { } tab && tab.Saving == save) tab.Saving = null;
        save.Done.TrySetResult();
    }

    private void ReportNotSaved(Exception ex)
    {
        Status = string.Format(Loc.T("Não foi possível salvar: {0}."), FriendlyError.Text(ex));
        SaveError = Status + " " + Loc.T(FriendlyError.TargetIsIntact(ex) ? "O arquivo continua como estava, e suas mudanças continuam abertas no app."
            : "Suas mudanças continuam abertas no app, mas o arquivo pode ter ficado incompleto: confira-o ou use o backup em Saves › Backups.");
        CrashLog.Write(ex);
    }

    /// <summary>
    /// Grava num arquivo do disco, de uma vez. Um temporario nao serve aqui: quando este metodo volta, o save conta como salvo
    /// (para entregar em outro lugar, <see cref="PrepareSave"/>).
    /// </summary>
    /// <param name="markSaved">False: so uma copia do estado atual, sem confirmar nada nem limpar as mudancas pendentes.</param>
    public bool Export(string path, bool markSaved = true)
    {
        if (Prepare(path, remote: false, track: markSaved) is not { } save)
            return false;
        try
        {
            CoreAdapter.WriteSaveFile(path, save.Data);
        }
        catch (Exception ex)
        {
            save.Vault.Abort(intact: false); // o proprio arquivo diz se mudou
            End(save);
            ReportNotSaved(ex);
            return false;
        }
        if (markSaved) ConfirmSave(save);
        else End(save);
        return true;
    }

    /// <summary>
    /// Salvar no lugar de onde o save veio: o arquivo do disco ou, no Android, o documento original. Sem sucesso, o motivo
    /// fica em <see cref="SaveError"/> (nada foi enviado) ou no retorno (o documento recusou).
    /// </summary>
    public async Task<(bool Saved, Exception? Refused)> SaveToSourceAsync(string path)
    {
        if (IsSameFile(OtherSave.FilePath, path)) await OtherSave.FinishSavingAsync();
        if (DocumentFor?.Invoke(path) is not { } deliver)
            return (Export(path), null);
        if (PrepareSave(path, remote: true) is not { } save)
            return (false, null);
        try { await deliver(save.Data); }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            AbortSave(save, ex);
            return (false, ex);
        }
        // O caminho e o da copia privada, que nao diz nada a ninguem: mostra o nome do documento.
        ConfirmSave(save, ZipSaves.IsZipPath(path, out _, out _) ? ZipSaves.DisplayName(path) : System.IO.Path.GetFileName(path));
        return (true, null);
    }
}
