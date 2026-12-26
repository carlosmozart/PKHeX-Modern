using System.Runtime.InteropServices;

namespace PKHeX.Modern.Services;

/// <summary>
/// Modelos de texto para relatar um erro ou sugerir algo, no idioma da interface. Só versão, sistema e o nome da tela:
/// nada de caminho, arquivo, treinador, IDs, dados do save ou mensagem de erro (o diagnóstico é outra ação, à parte).
/// </summary>
public static class FeedbackTemplates
{
    /// <summary>"Windows", "Android"...: o sistema, sem o nome do computador.</summary>
    public static string Platform =>
        System.OperatingSystem.IsAndroid() ? "Android" : System.OperatingSystem.IsMacOS() ? "macOS"
        : System.OperatingSystem.IsLinux() ? "Linux" : System.OperatingSystem.IsWindows() ? "Windows" : "?";

    public static string Bug(string screen) => string.Join("\n",
        "### " + Loc.T("Relato de erro"),
        "- " + Loc.T("Versão") + ": " + UpdateChecker.CurrentText,
        "- " + Loc.T("Sistema") + ": " + $"{Platform} ({RuntimeInformation.OSArchitecture})",
        "- " + Loc.T("Tela") + ": " + Loc.T(screen),
        "",
        "**" + Loc.T("Passos para repetir") + "**", "1. ", "2. ", "",
        "**" + Loc.T("O que eu esperava") + "**", "", "",
        "**" + Loc.T("O que aconteceu") + "**", "");

    public static string Idea() => string.Join("\n",
        "### " + Loc.T("Sugestão de melhoria"),
        "- " + Loc.T("Versão") + ": " + UpdateChecker.CurrentText,
        "- " + Loc.T("Sistema") + ": " + Platform,
        "",
        "**" + Loc.T("Que tarefa eu queria fazer") + "**", "", "",
        "**" + Loc.T("O que facilitaria") + "**", "");
}
