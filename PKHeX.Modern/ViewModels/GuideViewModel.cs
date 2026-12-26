using System;
using System.Collections.Generic;
using System.Linq;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

/// <summary>Uma instrucao do guia.</summary>
public sealed record GuidePoint(string Icon, string Title, string Text);

/// <summary>
/// Primeiros passos: quatro cartoes curtos, sem rede e sem tocar em nenhum save. O estado (pendente, pulado, concluido)
/// fica em <see cref="AppSettings.GuideState"/>; quem abre e fecha e o MainViewModel.Guide.
/// </summary>
public sealed class GuideViewModel : ViewModelBase
{
    public const int Count = 4;
    private readonly MainViewModel _app;

    public GuideViewModel(MainViewModel app)
    {
        _app = app;
        BackCommand = new RelayCommand(() => Step--, () => Step > 0);
        NextCommand = new RelayCommand(() => { if (IsLast) _app.FinishGuide(); else Step++; });
        SkipCommand = new RelayCommand(_app.SkipGuide);
        OpenSaveCommand = new RelayCommand(() => _app.PickSave?.Invoke());
        FindEmulatorsCommand = new RelayCommand(() => { _app.MinimizeGuide(2); _app.CurrentPageToSaves(); _app.SaveManager.SearchEmulatorsCommand.Execute(null); });
        ChooseFolderCommand = new RelayCommand(() => _app.PickSavesFolder?.Invoke());
        FeedbackCommand = new RelayCommand(() => _app.OpenFeedback());
    }

    private int _step;
    /// <summary>0 a 3.</summary>
    public int Step
    {
        get => _step;
        set
        {
            if (!Set(ref _step, Math.Clamp(value, 0, Count - 1))) return;
            RaiseAll();
        }
    }

    /// <summary>O save aberto e o tipo de toque mudam o texto e o ultimo botao.</summary>
    public void RaiseAll()
    {
        foreach (var p in (string[])[nameof(Title), nameof(Intro), nameof(Art), nameof(Points), nameof(StepText), nameof(IsLast), nameof(NextText), nameof(IsWelcome), nameof(IsOpenStep),
            nameof(ShowFinalOpen), nameof(ShowOpenButton), nameof(HintText), nameof(Dots)]) Raise(p);
        BackCommand.NotifyCanExecuteChanged();
    }

    public string StepText => $"{Step + 1} / {Count}";
    public IReadOnlyList<bool> Dots => [.. Enumerable.Range(0, Count).Select(i => i == Step)];
    public bool IsWelcome => Step == 0;
    public bool IsOpenStep => Step == 1;
    public bool IsLast => Step == Count - 1;
    public bool ShowFinalOpen => IsLast && !_app.HasSave;
    public bool ShowOpenButton => IsOpenStep || ShowFinalOpen;
    public string NextText => IsLast ? _app.HasSave ? "Continuar" : "Concluir" : "Avançar";
    public bool CanFindEmulators => _app.SaveManager.CanSearchEmulators;

    public string Title => Step switch
    {
        0 => "Boas-vindas ao PKHeX Modern",
        1 => "Abra seu jogo",
        2 => "Encontre e edite",
        _ => "Salve com segurança",
    };

    public string Intro => Step switch
    {
        0 => "Aqui você vê e edita os Pokémon, itens e dados dos seus saves. Se quiser, ajuste o idioma e a interface; os padrões já servem.",
        1 => "Use de preferência uma cópia do seu save. Nada é gravado no arquivo até você salvar.",
        2 => _app.IsTouchUI ? "Toque num Pokémon para ver o resumo e em Editar para mudar os dados." : "Clique num Pokémon para abrir o editor ao lado.",
        _ => "São dois passos: Aplicar leva a edição para o save aberto, e Salvar grava no arquivo.",
    };

    public string Art => Step switch { 0 => "trophy", 1 => "save", 2 => "box", _ => "backup" };

    public IReadOnlyList<GuidePoint> Points => Step switch
    {
        0 => [],
        1 =>
        [
            new("💾", "Save", "O arquivo com o seu progresso, como .sav, .dsv ou main. É ele que abre aqui."),
            new("🎮", "ROM", "O jogo em si, como .gba, .nds ou .nsp. O PKHeX não abre nem altera a ROM."),
        ],
        2 =>
        [
            new("📦", "Caixas e Equipe", _app.IsTouchUI ? "Deslize na grade para trocar de caixa. Segure um Pokémon até ele se destacar para arrastar."
                : "Arraste para mover ou trocar. Ctrl+clique marca vários, e Ctrl+F busca em todas as caixas."),
            new("🛡", "Modo legal", "Ligado, o editor só oferece opções que o jogo aceita e avisa quando algo ficaria ilegal."),
        ],
        _ =>
        [
            new("✓", "Aplicar e Salvar", "Enquanto aparecer “Falta salvar no arquivo”, a mudança ainda não chegou ao arquivo. “Salvar como” grava em outro lugar."),
            new("🛟", "Backups", "Antes de salvar por cima, o app guarda o arquivo anterior. Ele fica em Saves › Backups."),
            new("❔", "Precisa de ajuda?", "Abra a Ajuda pelo menu. Lá você também relata um erro ou sugere uma melhoria."),
        ],
    };

    /// <summary>Texto da faixa, com o guia recolhido.</summary>
    public string HintText => $"{StepText} · {Loc.T(Title)}: {Loc.T(Intro)}";

    // Boas-vindas: idioma e interface usam as mesmas opcoes do ⚙
    public MainViewModel App => _app;

    public RelayCommand BackCommand { get; }
    public RelayCommand NextCommand { get; }
    public RelayCommand SkipCommand { get; }
    public RelayCommand OpenSaveCommand { get; }
    public RelayCommand ChooseFolderCommand { get; }
    public RelayCommand FindEmulatorsCommand { get; }
    public RelayCommand FeedbackCommand { get; }
}
