using System;
using System.IO;
using System.Text.Json;
using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>Marcador "abrindo um save" (opening.json). So o nome do arquivo, nunca o caminho nem o treinador.</summary>
public sealed record OpenMarker(string File, long Size, DateTime Time, string Version, string Stage, string? Game = null, string? SaveType = null)
{
    /// <summary>Nome do jogo para o aviso (ou "jogo não identificado" se o app fechou antes de reconhecer o save).</summary>
    public string GameName => Game is not null && Enum.TryParse<GameVersion>(Game, out var v) && v != GameVersion.Any
        ? CoreAdapter.GetVersionName(v) : Loc.T("jogo não identificado");

    /// <summary>Linha do crash.log (sem o nome do arquivo: o diagnostico e compartilhado).</summary>
    public string LogLine => $"O app fechou ao abrir um save: {SaveType ?? "?"} ({Game ?? "jogo não identificado"}, {OpenGuard.FormatSize(Size)}, etapa {Stage}, versão {Version})";
}

/// <summary>
/// Sabe quando o app fechou no meio da abertura de um save. Antes de ler o save grava opening.json (pasta do
/// crash.log); depois de ler, atualiza com o jogo; depois que a tela desenha a aba nova, apaga. Se o arquivo ainda
/// existir na abertura seguinte, o app fechou (ANR, falta de memoria ou erro nativo, que o CrashLog nao pega).
/// Toda gravacao e remocao engole erros: o marcador nunca impede um save de abrir.
/// </summary>
public static class OpenGuard
{
    public const string StageLoading = "carregando";
    public const string StageActivating = "ativando";

    public static string FilePath => Path.Combine(CrashLog.Folder, "opening.json");

    private static OpenMarker? _current;

    /// <summary>Nome mostrado do save ("main" de um zip vira "arquivo.zip › main").</summary>
    public static string NameOf(string path) => ZipSaves.DisplayName(path);

    public static string FormatSize(long bytes) => bytes >= 1024 * 1024
        ? (bytes / (1024.0 * 1024)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB"
        : (bytes / 1024.0).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " KB";

    /// <summary>Antes de ler o save.</summary>
    public static void Begin(string path)
    {
        if (!CrashLog.Active)
            return;
        Write(new OpenMarker(NameOf(path), FileSize(path), DateTime.Now, UpdateChecker.CurrentText, StageLoading));
    }

    /// <summary>Tamanho do arquivo no disco (o do zip, para um save dentro dele); 0 se nao der para ler.</summary>
    public static long FileSize(string path)
    {
        try { return new FileInfo(ZipSaves.IsZipPath(path, out var zip, out _) ? zip : path).Length; }
        catch { return 0; }
    }

    /// <summary>Depois de ler: o jogo reconhecido e a etapa de ativar as paginas.</summary>
    public static void Loaded(SaveFile sav)
    {
        if (_current is { } m)
            Write(m with { Stage = StageActivating, Game = sav.Version.ToString(), SaveType = sav.GetType().Name, Size = m.Size > 0 ? m.Size : sav.Data.Length });
    }

    /// <summary>A abertura terminou (ou falhou sem fechar o app).</summary>
    public static void End()
    {
        _current = null;
        try { File.Delete(FilePath); }
        catch { /* ignora */ }
    }

    private static void Write(OpenMarker marker)
    {
        _current = marker;
        try
        {
            Directory.CreateDirectory(CrashLog.Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(marker));
        }
        catch { /* ignora */ }
    }

    /// <summary>
    /// Na inicializacao: o marcador que sobrou da ultima vez (o app fechou no meio da abertura). Grava a linha no
    /// crash.log. Marcador vazio ou corrompido e apagado em silencio (retorna null). Quem mostra o aviso chama End.
    /// </summary>
    public static OpenMarker? TakeLeftover()
    {
        try
        {
            if (!File.Exists(FilePath))
                return null;
            OpenMarker? marker = null;
            try { marker = JsonSerializer.Deserialize<OpenMarker>(File.ReadAllText(FilePath)); }
            catch { /* corrompido */ }
            if (marker is null || string.IsNullOrWhiteSpace(marker.File))
            {
                End();
                return null;
            }
            CrashLog.Info(marker.LogLine);
            return marker;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>O ultimo save e o mesmo que derrubou o app (nao abre sozinho dessa vez).</summary>
    public static bool Matches(OpenMarker marker, string? path) =>
        path is not null && string.Equals(NameOf(path), marker.File, StringComparison.OrdinalIgnoreCase);
}
