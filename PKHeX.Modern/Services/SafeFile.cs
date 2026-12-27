using System;
using System.IO;
using System.Text;

namespace PKHeX.Modern.Services;

/// <summary>
/// Gravação que nunca deixa o destino pela metade: o conteúdo vai para um arquivo temporário na mesma pasta, é relido e
/// conferido, e só então troca de lugar com o anterior. Se algo falhar antes disso, o arquivo anterior continua inteiro.
/// </summary>
public static class SafeFile
{
    /// <summary>Começo do nome dos temporários (o ponto os tira das listas do Bank).</summary>
    public const string TempPrefix = ".pkhex-";
    public const string TempSuffix = ".tmp";

    public static string TempIn(string folder) => Path.Combine(folder, TempPrefix + Guid.NewGuid().ToString("N") + TempSuffix);
    public static bool IsTemp(string path) => Path.GetFileName(path) is { } n && n.StartsWith(TempPrefix, StringComparison.Ordinal) && n.EndsWith(TempSuffix, StringComparison.Ordinal);

    /// <summary>Testes: chamado entre os passos de cada gravação, para falhar ou encerrar o app ali.</summary>
    public static Action<string>? Checkpoint { get; set; }

    /// <summary>Grava e confere um temporário na pasta. Quem chama dá o nome definitivo com File.Move.</summary>
    public static string Stage(string folder, ReadOnlySpan<byte> data)
    {
        var temp = TempIn(folder);
        try
        {
            Checkpoint?.Invoke("temporário");
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(data);
                stream.Flush(flushToDisk: true);
            }
            if (!data.SequenceEqual(File.ReadAllBytes(temp)))
                throw new IOException("a gravação não foi confirmada pelo disco");
            return temp;
        }
        catch (Exception ex)
        {
            TryDelete(temp);
            MarkIntact(ex);
            throw;
        }
    }

    private const string Intact = "PKHeX.Modern.Intact";
    /// <summary>A falha foi ao preparar o arquivo novo: o anterior nem foi tocado.</summary>
    public static bool IsIntact(Exception ex) => ex.Data.Contains(Intact);
    public static void MarkIntact(Exception ex) => ex.Data[Intact] = true;

    /// <summary>
    /// Troca o conteúdo do arquivo inteiro ou não troca nada. <paramref name="inPlace"/>: se a pasta não aceitar arquivo novo
    /// ou outro programa segurar o nome, grava por cima do próprio arquivo (saves, que já têm backup), como antes.
    /// </summary>
    public static void Write(string path, ReadOnlySpan<byte> data, bool inPlace = false)
    {
        // Atalho simbólico (save sincronizado por outra pasta): grava no arquivo de verdade, sem trocar o atalho por uma cópia.
        if (File.Exists(path) && File.ResolveLinkTarget(path, true) is { } real)
            path = real.FullName;
        path = Path.GetFullPath(path);
        bool exists = File.Exists(path);
        if (exists)
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) { } // em uso ou só leitura: falha aqui, com o motivo certo
        string temp;
        try
        {
            temp = Stage(Path.GetDirectoryName(path)!, data);
        }
        catch (UnauthorizedAccessException) when (exists && inPlace)
        {
            Overwrite(path, data);
            return;
        }
        try
        {
            if (exists && !OperatingSystem.IsWindows())
                try { File.SetUnixFileMode(temp, File.GetUnixFileMode(path)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            Checkpoint?.Invoke("trocar");
            Retry(() => File.Move(temp, path, overwrite: true));
        }
        catch (Exception ex) when (exists && inPlace && ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(temp);
            Overwrite(path, data);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    public static void WriteText(string path, string text)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } folder)
            Directory.CreateDirectory(folder);
        Write(path, new UTF8Encoding(false).GetBytes(text));
    }

    private static void Overwrite(string path, ReadOnlySpan<byte> data)
    {
        File.WriteAllBytes(path, data);
        if (!data.SequenceEqual(File.ReadAllBytes(path)))
            throw new IOException("a gravação não foi confirmada pelo disco");
    }

    /// <summary>Antivírus, indexador ou sincronização seguram o arquivo por um instante: tenta mais algumas vezes.</summary>
    public static void Retry(Action action)
    {
        for (int i = 0; ; i++)
        {
            try { action(); return; }
            catch (Exception ex) when (i < 4 && ex is (IOException or UnauthorizedAccessException)) { System.Threading.Thread.Sleep(20 << i); }
        }
    }

    public static void TryDelete(string path)
    {
        try { if (File.Exists(path)) Retry(() => File.Delete(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
