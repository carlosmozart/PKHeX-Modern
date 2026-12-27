using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>O que um pacote (ou o aparelho) tem: bancos, caixas e Pokémon do Bank, caçadas shiny e preferências.</summary>
public sealed record TransferSummary(int Banks, int Boxes, int Pokemon, int Hunts, bool HasSettings);

/// <summary>Manifesto do pacote (pkhex-modern.json): de onde e quando veio, e o que tem.</summary>
public sealed record TransferManifest(string App, int Format, string Version, DateTime Created, TransferSummary Contents);

/// <summary>
/// Exportar e importar tudo num arquivo (para trocar de celular ou de computador): um .zip com o Bank inteiro (bancos,
/// caixas, anexados e variantes), as caçadas shiny e as preferências. Caminhos que só valem no aparelho de origem
/// (último save, recentes, pasta de saves, pastas externas, caixas travadas) não vão no pacote nem são trocados.
/// Importar substitui o Bank e as caçadas e aplica as preferências; antes, guarda o que existe num pacote em
/// <see cref="BackupFolder"/>. Os saves e os backups dos saves não entram (os saves ficam com o usuário).
/// </summary>
public static class AppTransfer
{
    public const string AppName = "PKHeX Modern";
    public const int Format = 1;
    private const string ManifestEntry = "pkhex-modern.json";
    private const string SettingsEntry = "settings.json";
    private const string HuntsEntry = "shiny-hunt.json";
    private const string BankPrefix = "bank/";
    /// <summary>Teto do conteúdo descompactado (protege contra um zip que se expande sem fim).</summary>
    public static long MaxUnpackedBytes { get; set; } = 1L << 30;
    /// <summary>Quantos pacotes "antes de importar" manter.</summary>
    private const int KeepBackups = 5;

    /// <summary>Preferências que só valem no aparelho em que foram gravadas.</summary>
    private static readonly HashSet<string> DeviceOnly = new(StringComparer.Ordinal)
    {
        nameof(AppSettings.LastSavePath), nameof(AppSettings.RecentSaves), nameof(AppSettings.RomHackSeen), nameof(AppSettings.SavesFolder),
        nameof(AppSettings.ExternalBankFolders), nameof(AppSettings.LockedBoxes), nameof(AppSettings.EmulatorScan),
        nameof(AppSettings.AndroidUpdatesReady), nameof(AppSettings.InterfaceMode), nameof(AppSettings.EditorWidth), nameof(AppSettings.EditorCollapsed),
        nameof(AppSettings.FavoriteSaves), nameof(AppSettings.GuideState), nameof(AppSettings.HintsSeen),
    };

    /// <summary>Pasta dos pacotes guardados antes de importar (ao lado dos backups dos saves, sem misturar com eles).</summary>
    public static string BackupFolder => Path.Combine(Path.GetDirectoryName(SaveBackup.Folder) ?? SaveBackup.Folder, "app-backups");

    public static string SuggestedFileName(DateTime? when = null) => $"pkhex-modern-{when ?? DateTime.Now:yyyy-MM-dd}.zip";

    // Resumo
    /// <summary>O que este aparelho tem agora.</summary>
    public static TransferSummary Summarize(AppSettings settings)
    {
        var (banks, boxes, pokemon) = CountBank(BankStorage.Root);
        var hunts = ShinyHuntStore.Load();
        return new TransferSummary(banks, boxes, pokemon, CountHunts(hunts), true);
    }

    private static int CountHunts(ShinyHuntData data) => (data.Current is null ? 0 : 1) + data.Trophies.Count;

    private static readonly HashSet<string> EntityExtensions = new(
        EntityFileExtension.GetExtensionsAll().Select(e => "." + e), StringComparer.OrdinalIgnoreCase);

    private static (int Banks, int Boxes, int Pokemon) CountBank(string root)
    {
        if (!Directory.Exists(root))
            return (0, 0, 0);
        int banks = 0, boxes = 0, pokemon = 0;
        foreach (var bank in Directory.GetDirectories(root).Where(d => !Path.GetFileName(d).StartsWith('.')))
        {
            banks++;
            foreach (var box in Directory.GetDirectories(bank))
            {
                boxes++;
                pokemon += Directory.GetFiles(box).Count(f => EntityExtensions.Contains(Path.GetExtension(f)));
            }
        }
        return (banks, boxes, pokemon);
    }

    /// <summary>Linhas do resumo para as perguntas e o status.</summary>
    public static IReadOnlyList<string> Describe(TransferSummary s)
    {
        var lines = new List<string>
        {
            string.Format(Loc.T("Bank: {0} Pokémon (caixas: {1}, bancos: {2})"), s.Pokemon, s.Boxes, s.Banks),
            string.Format(Loc.T("Caçadas shiny: {0} (a atual e os troféus)"), s.Hunts),
        };
        if (s.HasSettings)
            lines.Add(Loc.T("Preferências: tema, cor, fonte, idioma e opções"));
        return lines;
    }

    // Exportar
    /// <summary>Monta o pacote em memória.</summary>
    public static (byte[] Zip, TransferSummary Summary) Export(AppSettings settings)
    {
        using var ms = new MemoryStream();
        var summary = Write(ms, settings);
        return (ms.ToArray(), summary);
    }

    /// <summary>Grava o pacote num arquivo.</summary>
    public static TransferSummary ExportTo(string path, AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        TransferSummary summary;
        using (var fs = File.Create(tmp))
            summary = Write(fs, settings);
        File.Move(tmp, path, true);
        return summary;
    }

    private static TransferSummary Write(Stream output, AppSettings settings)
    {
        var (banks, boxes, pokemon) = CountBank(BankStorage.Root);
        var hunts = ShinyHuntStore.Load();
        var summary = new TransferSummary(banks, boxes, pokemon, CountHunts(hunts), true);
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        var manifest = new TransferManifest(AppName, Format, UpdateChecker.CurrentText, DateTime.Now, summary);
        WriteText(zip, ManifestEntry, JsonSerializer.Serialize(manifest, Indented));
        WriteText(zip, SettingsEntry, PortableSettings(settings).ToJsonString(Indented));
        if (summary.Hunts > 0)
            WriteText(zip, HuntsEntry, JsonSerializer.Serialize(hunts, Indented));
        if (Directory.Exists(BankStorage.Root))
        {
            var root = Path.GetFullPath(BankStorage.Root);
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (relative.StartsWith(BankVault.FolderName + "/", StringComparison.Ordinal) || SafeFile.IsTemp(file)) continue; // so vale nesta sessao
                zip.CreateEntryFromFile(file, BankPrefix + relative, CompressionLevel.Optimal);
            }
        }
        return summary;
    }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private static void WriteText(ZipArchive zip, string name, string text)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open());
        writer.Write(text);
    }

    /// <summary>As preferências sem o que só vale neste aparelho.</summary>
    private static JsonObject PortableSettings(AppSettings settings)
    {
        var node = JsonSerializer.SerializeToNode(settings)!.AsObject();
        foreach (var key in DeviceOnly)
            node.Remove(key);
        return node;
    }

    // Ler
    /// <summary>Lê o manifesto do pacote. Lança InvalidDataException se o arquivo não for um pacote do app.</summary>
    public static TransferManifest Read(string path)
    {
        TransferManifest? manifest = null;
        try
        {
            using var zip = ZipFile.OpenRead(path);
            if (zip.GetEntry(ManifestEntry) is { } entry)
                manifest = JsonSerializer.Deserialize<TransferManifest>(ReadText(entry));
        }
        catch
        {
            // nao e zip, ou manifesto ilegivel
        }
        if (manifest is null || manifest.App != AppName || manifest.Contents is null)
            throw NotPackage();
        if (manifest.Format > Format)
            throw new InvalidDataException(Loc.T("Este arquivo foi exportado por uma versão mais nova do PKHeX Modern. Atualize o app para importar."));
        return manifest;
    }

    private static InvalidDataException NotPackage() => new(Loc.T("Este arquivo não é um backup do PKHeX Modern (exportado em ⚙ › Exportar tudo)."));

    // Importar
    /// <summary>A troca de pastas da importação parou no meio (app encerrado): devolve o Bank anterior.</summary>
    public static bool RestoreInterrupted()
    {
        var root = Path.GetFullPath(BankStorage.Root);
        try
        {
            if (Directory.Exists(root) || !Directory.Exists(root + ".antiga")) return false;
            Directory.Move(root + ".antiga", root);
            BankLinks.Reset();
            return true;
        }
        catch (Exception ex) { CrashLog.Write(ex); return false; }
    }

    /// <summary>
    /// Substitui o Bank e as caçadas pelo pacote e aplica as preferências em <paramref name="settings"/> (gravadas).
    /// Antes, guarda o que existe num pacote em <see cref="BackupFolder"/>; retorna o caminho dele.
    /// </summary>
    public static string Import(string path, AppSettings settings)
    {
        Read(path); // confere antes de mexer em qualquer coisa
        BankVault.CloseAll(); // o que estava a caminho de um save volta ao Bank atual, e entra no backup dele
        Directory.CreateDirectory(BackupFolder);
        var backup = Path.Combine(BackupFolder, $"antes-de-importar {DateTime.Now:yyyy-MM-dd HH-mm-ss}.zip");
        for (int i = 2; File.Exists(backup); i++)
            backup = Path.Combine(BackupFolder, $"antes-de-importar {DateTime.Now:yyyy-MM-dd HH-mm-ss} ({i}).zip");
        ExportTo(backup, settings);
        PruneBackups();

        var root = Path.GetFullPath(BankStorage.Root);
        var staging = root + ".importando";
        if (Directory.Exists(staging))
            Directory.Delete(staging, true);
        Directory.CreateDirectory(staging);
        string? hunts = null, settingsJson = null;
        try
        {
            using (var zip = ZipFile.OpenRead(path))
            {
                long total = 0;
                foreach (var entry in zip.Entries)
                {
                    total += entry.Length;
                    if (total > MaxUnpackedBytes)
                        throw new InvalidDataException(Loc.T("O arquivo é grande demais para ser um backup do PKHeX Modern."));
                    if (entry.FullName == HuntsEntry)
                        hunts = ReadText(entry);
                    else if (entry.FullName == SettingsEntry)
                        settingsJson = ReadText(entry);
                    else if (entry.FullName.StartsWith(BankPrefix, StringComparison.Ordinal) && entry.Name.Length > 0)
                    {
                        var target = Path.GetFullPath(Path.Combine(staging, entry.FullName[BankPrefix.Length..]));
                        if (!target.StartsWith(staging + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                            throw NotPackage();
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        entry.ExtractToFile(target, true);
                    }
                }
            }
            var huntData = hunts is null ? new ShinyHuntData() : JsonSerializer.Deserialize<ShinyHuntData>(hunts) ?? new ShinyHuntData();

            // Troca a pasta do bank: a atual vira .antiga e só é apagada depois que a nova está no lugar.
            var old = root + ".antiga";
            if (Directory.Exists(old))
                Directory.Delete(old, true);
            if (Directory.Exists(root))
                Directory.Move(root, old);
            try
            {
                Directory.Move(staging, root);
            }
            catch
            {
                if (Directory.Exists(old) && !Directory.Exists(root))
                    Directory.Move(old, root);
                throw;
            }
            TryDelete(old);
            BankLinks.Reset();
            BankStorage.NotifyCollectionChanged();

            ShinyHuntStore.Save(huntData);
            if (settingsJson is not null)
                ApplySettings(settings, settingsJson);
            return backup;
        }
        finally
        {
            TryDelete(staging);
        }
    }

    private static string ReadText(ZipArchiveEntry entry)
    {
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }

    /// <summary>Copia do pacote cada preferência que ele tem, menos as que só valem no aparelho; grava.</summary>
    public static void ApplySettings(AppSettings settings, string json)
    {
        if (JsonNode.Parse(json) is not JsonObject node)
            return;
        foreach (var prop in typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanWrite || prop.SetMethod is not { IsPublic: true } || DeviceOnly.Contains(prop.Name)
                || prop.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>() is not null
                || !node.TryGetPropertyValue(prop.Name, out var value))
                continue;
            try { prop.SetValue(settings, value is null ? null : value.Deserialize(prop.PropertyType)); }
            catch { /* valor de outra versao: fica o atual */ }
        }
        settings.Save();
    }

    private static void PruneBackups()
    {
        try
        {
            foreach (var f in new DirectoryInfo(BackupFolder).GetFiles("antes-de-importar*.zip").OrderByDescending(f => f.CreationTimeUtc).ThenByDescending(f => f.Name).Skip(KeepBackups))
                f.Delete();
        }
        catch { /* ignora */ }
    }

    private static void TryDelete(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        catch { /* ignora */ }
    }
}
