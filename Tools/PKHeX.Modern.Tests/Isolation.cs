// Entra em todas as suítes pelo Directory.Build.targets. Os caminhos padrão do app são os da instalação oficial de quem
// roda os testes: antes do primeiro código da suíte, eles passam para uma pasta temporária. Assim, uma suíte que não
// desvie tudo (crash.log, timeline...) não escreve em %APPDATA%\PKHeX.Modern.
using System;
using System.IO;
using System.Runtime.CompilerServices;
using PKHeX.Modern.Services;

/// <summary>
/// Temporários que não são do app: “NOME.PK5.tmp”, que o antivírus deste Windows cria e apaga ao examinar um arquivo recém-gravado
/// (o app só usa “.pkhex-*.tmp”, SafeFile.TempPrefix). Ficam fora da contagem dos Pokémon, mas cada um é registrado.
/// </summary>
internal static class ForeignTemp
{
    private static readonly System.Collections.Generic.HashSet<string> Seen = [];
    public static int Count => Seen.Count;

    public static bool Is(string path)
    {
        if (!path.EndsWith(".PK5.tmp", StringComparison.Ordinal) || SafeFile.IsTemp(path)) return false;
        if (!Seen.Add(path)) return true;
        var file = new FileInfo(path);
        string what;
        try { what = file.Exists ? $"{file.Length} bytes, {file.Attributes}, criado {file.CreationTime:HH:mm:ss.fff}, original {(File.Exists(path[..^4]) ? "presente" : "ausente")}" : "já tinha sumido"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { what = "em uso por outro processo: " + e.GetType().Name; }
        Console.WriteLine($"AVISO temporário alheio ignorado: {Path.GetFileName(path)} ({what})");
        return true;
    }
}

internal static class TestIsolation
{
#pragma warning disable CA2255 // uso proposital: precisa rodar antes do Main da suíte
    [ModuleInitializer]
    internal static void Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "pkhex-modern-tests", $"perfil-{Environment.ProcessId}-{Guid.NewGuid():N}");
        CrashLog.Folder = root;
        SaveBackup.Folder = Path.Combine(root, "backups");
        BankStorage.Root = Path.Combine(root, "bank");
        AppSettings.FilePath = Path.Combine(root, "settings.json");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { } };
    }
#pragma warning restore CA2255
}
