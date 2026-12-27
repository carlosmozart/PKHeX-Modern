using System;
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;

namespace PKHeX.Modern.Services;

/// <summary>
/// O motivo de uma falha em palavras comuns, para completar "Não foi possível salvar: ...". A mensagem do sistema (em
/// inglês, com caminhos) não vai para a tela: fica só o tipo do erro no crash.log, para o diagnóstico.
/// </summary>
public static class FriendlyError
{
    private static readonly ConditionalWeakTable<Exception, object> Logged = [];

    /// <summary>Motivo já traduzido, sem ponto final.</summary>
    public static string Text(Exception ex)
    {
        if (ex is AggregateException { InnerException: { } inner }) ex = inner;
        if (Logged.TryAdd(ex, "")) CrashLog.Stage("falha", ex);
        // Mensagens escritas pelo proprio app ja dizem o que houve e o que fazer
        if (ex is IOException or InvalidDataException or InvalidOperationException or PlatformNotSupportedException && IsOurs(ex))
            return Loc.T(ex.Message).TrimEnd('.');
        return Loc.T(ex switch
        {
            UnauthorizedAccessException => "sem permissão para usar este arquivo ou pasta",
            FileNotFoundException or DirectoryNotFoundException or DriveNotFoundException => "o arquivo ou a pasta não existe mais",
            PathTooLongException => "o caminho é longo demais para o sistema",
            IOException when IsDiskFull(ex) => "não há espaço livre no disco",
            IOException when IsInUse(ex) => "o arquivo está em uso por outro programa",
            HttpRequestException => "sem conexão com a internet",
            TimeoutException or OperationCanceledException => "a operação demorou demais ou foi interrompida",
            InvalidDataException => "o conteúdo do arquivo não é o esperado",
            IOException => "houve uma falha ao ler ou gravar o arquivo",
            _ => "aconteceu um erro inesperado",
        });
    }

    /// <summary>A falha aconteceu antes de o destino ser aberto: ele com certeza continua como estava.</summary>
    public static bool TargetIsIntact(Exception ex) => SafeFile.IsIntact(ex) || ex is UnauthorizedAccessException or DirectoryNotFoundException or DriveNotFoundException or PathTooLongException
        || IsInUse(ex) || ex is not IOException;

    private static bool IsOurs(Exception ex) => ex.Source == typeof(FriendlyError).Assembly.GetName().Name;
    // ERROR_DISK_FULL / ERROR_HANDLE_DISK_FULL no Windows; ENOSPC (28) no Unix
    private static bool IsDiskFull(Exception ex) => ex.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027) || (!OperatingSystem.IsWindows() && ex.HResult == 28);
    // ERROR_SHARING_VIOLATION / ERROR_LOCK_VIOLATION no Windows; EWOULDBLOCK no Unix (35 no macOS, 11 no Linux e no Android)
    private static bool IsInUse(Exception ex) => ex is IOException && (OperatingSystem.IsWindows()
        ? ex.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021)
        : ex.HResult == (OperatingSystem.IsMacOS() ? 35 : 11));
}
