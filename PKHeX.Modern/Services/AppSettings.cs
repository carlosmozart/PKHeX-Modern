using System;
using System.IO;
using System.Text.Json;

namespace PKHeX.Modern.Services;

/// <summary>Preferencias do usuario, salvas em %APPDATA%\PKHeX.Modern\settings.json.</summary>
public sealed class AppSettings
{
    public string? LastSavePath { get; set; }
    /// <summary>Saves abertos por ultimo (mais recente primeiro), para o Inicio.</summary>
    public System.Collections.Generic.List<string> RecentSaves { get; set; } = [];
    /// <summary>Saves marcados com ★, na ordem em que foram marcados (caminhos: so valem neste aparelho).</summary>
    public System.Collections.Generic.List<string> FavoriteSaves { get; set; } = [];
    /// <summary>Ferramentas fixadas no Inicio (ViewModels.ToolIds); null = as sugeridas.</summary>
    public System.Collections.Generic.List<string>? FavoriteTools { get; set; }
    /// <summary>Guia de primeiros passos: <see cref="GuidePending"/>, "skipped" ou "done"; null = ja usava o app antes do guia.</summary>
    public string? GuideState { get; set; }
    public const string GuidePending = "pending", GuideSkipped = "skipped", GuideDone = "done";
    /// <summary>Editor com todas as abas. null = ja usava o app antes do editor basico (continua completo).</summary>
    public bool? AdvancedEditor { get; set; }
    /// <summary>Dicas curtas ja dispensadas (IDs).</summary>
    public System.Collections.Generic.List<string> HintsSeen { get; set; } = [];
    /// <summary>Saves em que o aviso de ROM modificada ja foi lido (Services/RomHack.cs).</summary>
    public System.Collections.Generic.List<string> RomHackSeen { get; set; } = [];
    public bool OpenLastSaveOnStartup { get; set; }
    /// <summary>Android: procurar os saves dos emuladores na memoria do aparelho (Services.EmulatorSaves).</summary>
    public bool EmulatorScan { get; set; }
    /// <summary>Ao clicar num Pokemon ilegal, perguntar se quer legalizar (desligado = so abre no editor).</summary>
    public bool AskLegalizeOnClick { get; set; } = true;
    public bool DarkTheme { get; set; } = true;
    /// <summary>Cor de destaque (chave de Theme.AccentTheme.Presets: red, cyan, blue...).</summary>
    public string? AccentColor { get; set; }
    /// <summary>Tema completo (chave de Theme.AppTheme.Presets: default, pss, pixel, za).</summary>
    public string? ThemeKey { get; set; }
    /// <summary>Box background intensity: normal, soft, disabled. Does not change the game's wallpaper.</summary>
    public int WallpaperIntensity { get; set; }
    /// <summary>Tamanho dos sprites nas grades (Theme.SpriteScale): 0 pequeno, 1 normal, 2 grande, 3 enorme.</summary>
    public int SpriteSize { get; set; } = 1;
    /// <summary>Brilho da cor do tipo nos cartões de Pokémon (Theme.SlotTypeColor).</summary>
    public bool SlotTypeColor { get; set; } = true;
    /// <summary>Animações curtas (pulo do slot, brilho ✦, Pokébola ao abrir, piscada da ★ dos shiny).</summary>
    public bool Animations { get; set; } = true;
    /// <summary>Visual de antes do “Modo jogo”, para desligar e voltar (null = modo jogo não foi ligado pelo app).</summary>
    public LookSnapshot? BeforeGameMode { get; set; }

    /// <summary>As quatro escolhas que o “Modo jogo” liga.</summary>
    public sealed record LookSnapshot(string? AccentColor, int WallpaperIntensity, bool SlotTypeColor, bool Animations);
    /// <summary>Fonte da interface (chave de Theme.AppTheme.Fonts: theme, inter, pixelify...); null = a do tema.</summary>
    public string? FontKey { get; set; }
    /// <summary>Pasta do Save Manager (null = pasta "saves" ao lado do exe).</summary>
    public string? SavesFolder { get; set; }
    public bool HideSaveSID { get; set; }
    /// <summary>Pastas de arquivos .pk* usadas como bancos externos (pagina Bank).</summary>
    public System.Collections.Generic.List<string> ExternalBankFolders { get; set; } = [];
    /// <summary>Caixas travadas por arquivo de save (caminho completo → indices das caixas). Ver Services.BoxLocks.</summary>
    public System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<int>> LockedBoxes { get; set; } = new(System.StringComparer.OrdinalIgnoreCase);
    /// <summary>Modo legal: o editor so oferece opcoes legais e nao deixa aplicar um Pokemon ilegal.</summary>
    public bool LegalMode { get; set; } = true;
    /// <summary>Modo Hardcore: nada de editar dados (desafios, RetroAchievements); mover, trocar e soltar Pokemon continuam.</summary>
    public bool Hardcore { get; set; }
    /// <summary>Verificar ao iniciar se saiu uma release nova no GitHub.</summary>
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>Ao achar uma versao nova, mostrar as notas e oferecer atualizar (vale ao reiniciar o app).</summary>
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Android: a 0.4.7/0.4.8 gravavam a verificacao desligada; na primeira abertura com atualizacao, religa uma vez.</summary>
    public bool AndroidUpdatesReady { get; set; }
    /// <summary>
    /// Idioma da interface (Services.Loc): "pt-BR", "en"... Vale ao reiniciar. Null = nunca escolhido: na primeira
    /// abertura o app usa o idioma do sistema (<see cref="Loc.Detect"/>) e grava a escolha.
    /// </summary>
    public string? UiLanguage { get; set; }
    /// <summary>
    /// Nomes do jogo (especies, golpes, itens, legalidade) sempre em ingles, mesmo num idioma que o PKHeX.Core tem
    /// (espanhol). Desligado (padrao), seguem o idioma da interface, como no PKHeX original. Vale ao reiniciar.
    /// </summary>
    public bool GameNamesInEnglish { get; set; }

    /// <summary>Arranjo da interface (<see cref="Services.InterfaceMode"/>): 0 automatica, 1 compacta, 2 por toque.</summary>
    public int InterfaceMode { get; set; }
    /// <summary>Largura do editor escolhida arrastando a borda dele (0 = automatica).</summary>
    public double EditorWidth { get; set; }
    /// <summary>Editor recolhido (só no arranjo com ele ao lado da pagina).</summary>
    public bool EditorCollapsed { get; set; }

    /// <summary>So grava em disco instancias carregadas via <see cref="Load"/> (testes usam instancias em memoria).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Persist { get; private set; }

    /// <summary>De onde vieram estas preferencias: decide o guia e o editor basico, sem confundir quem ja usava o app.</summary>
    public enum Source { Memory, NewInstall, Existing, Unreadable }
    [System.Text.Json.Serialization.JsonIgnore]
    public Source Origin { get; private set; }

    /// <summary>Arquivo das preferencias; os testes apontam para uma pasta temporaria.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public static string FilePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PKHeX.Modern", "settings.json");

    public static AppSettings Load()
    {
        if (!File.Exists(FilePath))
            return new() { Persist = true, Origin = Source.NewInstall, GuideState = GuidePending, AdvancedEditor = false };
        try
        {
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
            (s.Persist, s.Origin) = (true, Source.Existing);
            return s;
        }
        catch
        {
            // Arquivo corrompido: volta ao padrao, mas guarda uma copia antes que o proximo Save escreva por cima.
            try { File.Copy(FilePath, FilePath + ".unreadable", overwrite: true); } catch { /* sem copia */ }
            return new() { Persist = true, Origin = Source.Unreadable };
        }
    }

    public void Save()
    {
        if (!Persist)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            SafeFile.WriteText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // preferencias nao sao criticas
        }
    }
}
