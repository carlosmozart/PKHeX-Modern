using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.Views;

// Seletores do "Exportar tudo" e do "Importar" (⚙ › Backup do app).
public sealed partial class MainView
{
    private static readonly FilePickerFileType TransferFileType = new("ZIP") { Patterns = ["*.zip"], MimeTypes = ["application/zip"] };

    private async Task<bool> SaveTransferFileAsync(byte[] zip, string name)
    {
        var file = await Storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Loc.T("Exportar dados do app"), SuggestedFileName = name,
            DefaultExtension = "zip", FileTypeChoices = [TransferFileType],
        });
        if (file is null)
            return false;
        if (file.TryGetLocalPath() is { } path)
        {
            await File.WriteAllBytesAsync(path, zip);
            return true;
        }
        await MobileDocuments.WriteVerifiedAsync(file, zip);
        return true;
    }

    /// <summary>Caminho local do pacote; no Android, copia o documento para um temporário (apagado na próxima escolha).</summary>
    private async Task<string?> PickTransferFileAsync()
    {
        var file = (await Storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.T("Importar dados do app"), AllowMultiple = false,
            FileTypeFilter = [TransferFileType, FilePickerFileTypes.All],
        })).FirstOrDefault();
        if (file is null)
            return null;
        if (file.TryGetLocalPath() is { } path)
            return path;
        var temp = Path.Combine(Path.GetTempPath(), "pkhex-import-app.zip");
        await using (var input = await file.OpenReadAsync())
        await using (var output = File.Create(temp))
            await input.CopyToAsync(output);
        return temp;
    }
}
