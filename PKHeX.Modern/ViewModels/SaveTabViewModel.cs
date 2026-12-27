using PKHeX.Core;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

/// <summary>
/// Um save aberto numa aba. Guarda o estado que pertence ao save (o arquivo na memoria, desfazer/refazer,
/// alteracoes nao exportadas, caixa e pagina) para que trocar de aba nao perca nada. So uma aba fica ativa:
/// o <see cref="MainViewModel"/> carrega o estado dela nas paginas e devolve ao trocar.
/// </summary>
public sealed class SaveTabViewModel : ViewModelBase
{
    public SaveTabViewModel(SaveFile sav, string path)
    {
        Sav = sav;
        Path = path;
        History = new SlotHistory(sav);
        RomHack = Services.RomHack.Detect(sav);
    }

    /// <summary>Sinais de ROM modificada (null = parece o jogo original).</summary>
    public RomHackInfo? RomHack { get; private set; }

    public SaveFile Sav { get; private set; }
    /// <summary>Caminho do arquivo (ou "zip|entrada" para saves dentro de .zip).</summary>
    public string Path { get; }
    public SlotHistory History { get; private set; }

    /// <summary>Conta as mudancas feitas no app: diz se o save mudou depois que uma gravacao comecou.</summary>
    internal int Changes { get; set; }
    /// <summary>Gravacao num documento que ainda nao terminou.</summary>
    internal PreparedSave? Saving { get; set; }

    /// <summary>Tamanho do historico no ultimo salvar/abrir (o que vem depois sao alteracoes pendentes).</summary>
    public int HistoryAtSave { get; set; }
    /// <summary>Caixa e pagina abertas quando a aba deixou de ser a ativa.</summary>
    public int CurrentBox { get; set; }
    public PageViewModel? LastPage { get; set; }
    /// <summary>Linha do tempo do save (registrada ao ativar a aba pela primeira vez e depois de cada gravação).</summary>
    public System.Collections.Generic.IReadOnlyList<TimelineEntry>? Timeline { get; set; }

    private bool _isDirty;
    public bool IsDirty { get => _isDirty; set => Set(ref _isDirty, value); }

    private bool _isActive;
    public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }

    public string Game => CoreAdapter.GetGameName(Sav);
    private string? _fileName;
    /// <summary>Nome do arquivo; com outra aba igual, ganha a pasta (Services.SaveIdentity).</summary>
    public string FileName { get => _fileName ?? ZipSaves.DisplayName(Path); set { if (Set(ref _fileName, value)) Raise(nameof(Tooltip)); } }
    /// <summary>Ultima pagina de trabalho (o "Continuar" do Inicio).</summary>
    public PageViewModel? WorkPage { get; set; }
    public string Trainer => $"{Sav.OT} · TID {Sav.DisplayTID}";
    public GameArt? Art => GameArt.Get(Sav.Version);
    public string Tooltip => $"{Game} · {Trainer}\n{SaveIdentity.ShortPath(Path)}";

    public RelayCommand? SelectCommand { get; init; }
    public RelayCommand? CloseCommand { get; init; }

    /// <summary>Recarregado do disco (ex.: backup restaurado): descarta o estado em memoria.</summary>
    /// <remarks>Quem chama encerra antes o que estava a caminho do Bank (<see cref="BankVault.Closed"/>).</remarks>
    public void Replace(SaveFile sav)
    {
        RomHack = Services.RomHack.Detect(sav);
        Sav = sav;
        History = new SlotHistory(sav);
        HistoryAtSave = 0;
        IsDirty = false;
        foreach (var p in (string[])[nameof(Game), nameof(Trainer), nameof(Art), nameof(Tooltip)])
            Raise(p);
    }
}
