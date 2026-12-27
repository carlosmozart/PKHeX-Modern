using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;
using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>
/// Saves dentro de arquivos .zip (ex.: backups do JKSV, que guardam "main", "SaveData.bin" etc. num zip).
/// Um save no zip e representado pelo caminho "arquivo.zip|entrada" (o "|" nao existe em caminhos do Windows),
/// para o resto do app tratar como qualquer outro caminho. Gravar troca so aquela entrada, com backup do zip antes.
/// </summary>
public static class ZipSaves
{
    public const char Separator = '|';
    /// <summary>Entradas maiores que isso sao ignoradas (o maior save conhecido tem poucos MB).</summary>
    private const long MaxEntrySize = 64 * 1024 * 1024;

    public static string Combine(string zip, string entry) => zip + Separator + entry;

    /// <summary>"backup.zip|main" -> ("backup.zip", "main").</summary>
    public static bool IsZipPath(string? path, out string zip, out string entry)
    {
        zip = entry = "";
        var i = path?.IndexOf(Separator) ?? -1;
        if (i <= 0)
            return false;
        zip = path![..i];
        entry = path[(i + 1)..];
        return entry.Length > 0;
    }

    /// <summary>Arquivo de verdade no disco: o proprio caminho ou, para um save no zip, o zip.</summary>
    public static string FileOf(string path) => IsZipPath(path, out var zip, out _) ? zip : path;

    /// <summary>O arquivo (ou o zip) ainda existe.</summary>
    public static bool Exists(string? path) => path is not null && File.Exists(FileOf(path));

    /// <summary>Nome para mostrar: "backup.zip › main" ou o nome do arquivo.</summary>
    public static string DisplayName(string path) => IsZipPath(path, out var zip, out var entry)
        ? $"{Path.GetFileName(zip)} › {entry}"
        : Path.GetFileName(path);

    /// <summary>Nome sugerido ao exportar (so o nome da entrada, ex.: "main").</summary>
    public static string? EntryFileName(string? path) => IsZipPath(path, out _, out var entry) ? Path.GetFileName(entry) : null;

    /// <summary>Le um save de dentro do zip (null se a entrada nao existir ou nao for um save).</summary>
    public static SaveFile? Load(string path)
    {
        if (!IsZipPath(path, out var zip, out var entryName))
            return null;
        try
        {
            using var archive = ZipFile.OpenRead(zip);
            if (archive.GetEntry(entryName) is not { } entry)
                return null;
            return TryRead(entry, path);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Os saves de um arquivo de verdade: o proprio arquivo (entrada "") ou, num .zip, cada save reconhecido dentro dele.
    /// Vazio quando nao ha nenhum save legivel.
    /// </summary>
    public static IReadOnlyList<(string Entry, SaveFile Sav)> ReadFile(string file)
    {
        if (!file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return CoreAdapter.LoadSave(file) is { } sav ? [("", sav)] : [];
        var list = new List<(string, SaveFile)>();
        foreach (var (path, zipped) in ReadAll(file))
        {
            SaveNameHint.Apply(zipped, path);
            list.Add((path[(file.Length + 1)..], zipped));
        }
        return list;
    }

    /// <summary>Todos os saves reconhecidos dentro de um zip, com o caminho "zip|entrada".</summary>
    public static IEnumerable<(string Path, SaveFile Sav)> ReadAll(string zip, CancellationToken token = default, Action<string>? readError = null)
    {
        var found = new List<(string, SaveFile)>();
        try
        {
            using var archive = ZipFile.OpenRead(zip);
            foreach (var entry in archive.Entries)
            {
                token.ThrowIfCancellationRequested();
                if (entry.FullName.EndsWith('/') || entry.Length == 0 || entry.Length > MaxEntrySize)
                    continue;
                var path = Combine(zip, entry.FullName);
                if (TryRead(entry, path) is { } sav)
                    found.Add((path, sav));
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            readError?.Invoke(zip + ": " + ex.Message);
        }
        return found;
    }

    private static SaveFile? TryRead(ZipArchiveEntry entry, string path)
    {
        if (entry.Length == 0 || entry.Length > MaxEntrySize)
            return null;
        var data = new byte[entry.Length];
        using (var stream = entry.Open())
            stream.ReadExactly(data);
        if (!SaveUtil.TryGetSaveFile(data, out var sav))
            return null;
        sav.Metadata.SetExtraInfo(path);
        SaveNameHint.Apply(sav, path);
        return sav;
    }

    /// <summary>Grava o save de volta na mesma entrada do zip (o resto do zip fica igual).</summary>
    public static void Write(SaveFile sav, string path) => SafeFile.Write(FileOf(path), Build(sav, path));

    /// <summary>O zip inteiro com o save novo na mesma entrada, já conferido (o arquivo no disco não muda).</summary>
    public static byte[] Build(SaveFile sav, string path)
    {
        if (!IsZipPath(path, out var zip, out var entryName))
            throw new ArgumentException("não é um save dentro de zip", nameof(path));
        var data = sav.Write().ToArray();
        using var stream = new MemoryStream();
        using (var file = File.OpenRead(zip)) file.CopyTo(stream);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            archive.GetEntry(entryName)?.Delete();
            var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
            entry.LastWriteTime = DateTimeOffset.Now;
            using var output = entry.Open();
            output.Write(data);
        }
        stream.Position = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true)) // confere antes de trocar
        {
            using var written = new MemoryStream();
            using (var input = archive.GetEntry(entryName)!.Open()) input.CopyTo(written);
            if (!written.ToArray().AsSpan().SequenceEqual(data)) throw new IOException("a gravação não foi confirmada pelo disco");
        }
        return stream.ToArray();
    }
}
