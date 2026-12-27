using System;
using System.Linq;
using System.Threading.Tasks;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

// Exportar e importar tudo num arquivo (⚙ › Backup do app): o Bank, as caçadas shiny e as preferências num .zip,
// para trocar de celular ou de computador (Services.AppTransfer).
public sealed partial class MainViewModel
{
    /// <summary>Grava o pacote no arquivo escolhido (bytes, nome sugerido); a janela define.</summary>
    public Func<byte[], string, Task<bool>>? SaveTransferFile { get; set; }
    /// <summary>Escolhe o pacote para importar e devolve um caminho local (no Android, uma cópia temporária).</summary>
    public Func<Task<string?>>? PickTransferFile { get; set; }

    public RelayCommand ExportAppDataCommand => new(() => _ = ExportAppDataAsync());
    public RelayCommand ImportAppDataCommand => new(() => _ = ImportAppDataAsync());

    private bool _transferring;

    public async Task ExportAppDataAsync()
    {
        if (_transferring || SaveTransferFile is not { } save)
            return;
        _transferring = true;
        try
        {
            Status = Loc.T("Preparando o arquivo…");
            var (zip, summary) = await Task.Run(() => AppTransfer.Export(Settings));
            if (!await save(zip, AppTransfer.SuggestedFileName()))
            {
                Status = "";
                return;
            }
            Status = string.Format(Loc.T("Dados do app exportados: {0}"), string.Join(" · ", AppTransfer.Describe(summary).Take(2)));
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            await ConfirmAsync(Loc.T("Não foi possível exportar"), FriendlyError.Text(ex), "OK", cancelText: "", icon: "⚠");
        }
        finally
        {
            _transferring = false;
        }
    }

    public async Task ImportAppDataAsync()
    {
        if (_transferring || PickTransferFile is not { } pick)
            return;
        _transferring = true;
        try
        {
            if (await pick() is not { } path)
                return;
            TransferManifest manifest;
            try
            {
                manifest = AppTransfer.Read(path);
            }
            catch (System.IO.InvalidDataException ex)
            {
                await ConfirmAsync(Loc.T("Não foi possível importar"), FriendlyError.Text(ex), "OK", cancelText: "", icon: "⚠");
                return;
            }
            var current = AppTransfer.Summarize(Settings);
            var details = AppTransfer.Describe(manifest.Contents).Select(l => "📥 " + l)
                .Concat(AppTransfer.Describe(current).Take(2).Select(l => "🗑 " + l)).ToList();
            var message = string.Format(Loc.T("Arquivo exportado em {0} pela versão {1}. Importar substitui o Bank e as caçadas shiny deste aparelho pelos do arquivo e aplica as preferências (📥). O que existe hoje (🗑) fica guardado antes num backup, na pasta app-backups. Os saves não mudam."),
                manifest.Created.ToString("g", System.Globalization.CultureInfo.CurrentCulture), manifest.Version);
            if (!await ConfirmAsync(Loc.T("Importar dados do app?"), message, Loc.T("Substituir"), isDanger: true, details: details, icon: "📥"))
                return;
            Status = Loc.T("Importando…");
            bool hardcore = Settings.Hardcore, legal = Settings.LegalMode;
            var backup = await Task.Run(() => AppTransfer.Import(path, Settings));
            // Trocar o modo Hardcore reabre o editor: com uma edicao em andamento, so com o sim de quem esta editando.
            bool keepEdit = Settings.Hardcore != hardcore && !await ConfirmDiscardEditAsync();
            if (keepEdit)
            {
                Settings.Hardcore = hardcore;
                Settings.Save();
            }
            AfterImport(hardcore, legal);
            Status = string.Format(Loc.T("Dados importados. O que existia antes ficou em {0}."), System.IO.Path.GetFileName(backup))
                + (keepEdit ? " " + Loc.T("O modo Hardcore ficou como estava, para manter a sua edição.") : "");
            await OfferRestartAfterImportAsync();
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            await ConfirmAsync(Loc.T("Não foi possível importar"), FriendlyError.Text(ex), "OK", cancelText: "", icon: "⚠");
        }
        finally
        {
            _transferring = false;
        }
    }

    /// <summary>As páginas releem o que mudou no disco; as preferências da tela que não pedem reinício valem já.</summary>
    private void AfterImport(bool oldHardcore, bool oldLegal)
    {
        Bank.Reload();
        ShinyHunt.ReloadFromDisk();
        // Modo legal e Hardcore mudam a tela (páginas, editor): passam pelas propriedades, a partir do valor de antes.
        bool hardcore = Settings.Hardcore, legal = Settings.LegalMode;
        Settings.Hardcore = oldHardcore;
        Settings.LegalMode = oldLegal;
        LegalMode = legal;
        Hardcore = hardcore;
        foreach (var p in (string[])[nameof(AskLegalizeOnClick), nameof(OpenLastSaveOnStartup), nameof(GameNamesInEnglish)])
            Raise(p);
    }

    /// <summary>Tema, cor, fonte e idioma são aplicados na partida: oferece reiniciar (no Android, fechar e abrir).</summary>
    private async Task OfferRestartAfterImportAsync()
    {
        if (RestartAppRequested is not { } run)
        {
            Status += " " + Loc.T("Feche e abra o app para aplicar o tema e o idioma.");
            return;
        }
        if (await ConfirmAsync(Loc.T("Reiniciar para aplicar as preferências?"), Loc.T("O Bank e as caçadas já foram trocados. Tema, cor, fonte e idioma do arquivo valem ao reiniciar o app."),
                Loc.T("Reiniciar agora"), cancelText: Loc.T("Depois"), icon: "📥"))
            await run();
    }
}
