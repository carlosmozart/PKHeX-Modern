using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace PKHeX.Modern.Services;

/// <summary>
/// Rede de seguranca: erros nao tratados vao para %APPDATA%\PKHeX.Modern\crash.log e,
/// quando acontecem na thread da interface, viram uma mensagem na barra de status em vez de fechar o app.
/// </summary>
public static class CrashLog
{
    /// <summary>Pasta do crash.log e do marcador de abertura (OpenGuard); os testes apontam para uma pasta temporaria.</summary>
    public static string Folder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PKHeX.Modern");
    public static string FilePath => Path.Combine(Folder, "crash.log");

    /// <summary>
    /// Ligado pelo Install (o app de verdade). Sem ele, as linhas informativas e o marcador de abertura nao sao
    /// gravados: as suites headless nao sujam o crash.log nem deixam um opening.json na pasta do usuario.
    /// </summary>
    public static bool Active { get; set; }

    /// <summary>Instala os handlers. <paramref name="report"/> recebe a mensagem curta para a interface.</summary>
    public static void Install(Action<string> report)
    {
        Active = true;
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            if (e.Exception is BoxLockedException)
            {
                e.Handled = true; // caixa travada: o aviso ja foi para a barra de status
                return;
            }
            Write(e.Exception);
            e.Handled = true; // o app continua aberto
            report($"Erro inesperado: {e.Exception.Message} (detalhes em {FilePath})");
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            if (e.Exception.InnerException is not BoxLockedException)
                Write(e.Exception);
            e.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                Write(ex);
        };
    }

    /// <summary>
    /// Linha informativa (nao e erro), ex.: etapas lentas ao abrir um save. Formato "[data] [info] texto", que o
    /// DiagnosticReport mantem. Nunca ponha caminho, nome de arquivo ou do treinador no texto.
    /// </summary>
    public static void Info(string text)
    {
        if (!Active)
            return;
        try
        {
            Directory.CreateDirectory(Folder);
            File.AppendAllText(FilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [info] {text}{Environment.NewLine}");
        }
        catch
        {
            // sem onde gravar: ignora
        }
    }

    /// <summary>Falha esperada e ja tratada: so a etapa e o tipo do erro, sem mensagem (que pode citar caminho ou dados do save).</summary>
    public static void Stage(string stage, Exception ex) => Info($"{stage}: {ex.GetType().Name}");

    public static void Write(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.AppendAllText(FilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // sem onde gravar: ignora
        }
    }
}
