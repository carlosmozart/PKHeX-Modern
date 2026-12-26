using System;
using System.Threading.Tasks;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

public sealed partial class MainViewModel
{
    /// <summary>Aviso ao abrir um save que parece ser de uma ROM modificada: uma vez por arquivo (o Início continua mostrando).</summary>
    private async Task WarnRomHackAsync(SaveTabViewModel tab, string key)
    {
        if (tab.RomHack is null || Settings.RomHackSeen.Exists(p => string.Equals(p, key, StringComparison.OrdinalIgnoreCase)))
            return;
        while (Dialog is { } open) // ex.: "Shiny encontrado!": um aviso nao pode cancelar a pergunta que ja esta na tela
        {
            await open.Result;
            await Task.Yield();
        }
        if (_activeTab != tab)
            return; // trocou de save enquanto isso: avisa na proxima abertura
        if (!await ShowRomHackAsync())
            return;
        Settings.RomHackSeen.Add(key);
        if (Settings.RomHackSeen.Count > 50)
            Settings.RomHackSeen.RemoveAt(0);
        Settings.Save();
    }

    /// <summary>true = o usuario leu e fechou.</summary>
    private async Task<bool> ShowRomHackAsync() => _activeTab?.RomHack is { } info && await ConfirmAsync("Este save parece ser de uma ROM modificada",
        "O PKHeX só conhece os jogos originais. Aqui, espécies, golpes, itens e habilidades podem ter outros números, e a legalidade não vale. "
        + "Trabalhe com uma cópia do save e evite “Legalizar”: ele recria o Pokémon pelas regras do jogo original. Neste save, tocar num Pokémon não oferece Legalizar.",
        "Entendi", cancelText: "", details: info.Lines, icon: "⚠");
}
