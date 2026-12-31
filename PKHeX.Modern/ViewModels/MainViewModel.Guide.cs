using System.Collections.Generic;
using System.Linq;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

/// <summary>Um gesto (ou uma ação) e o que ele faz, com um desenho de <see cref="Controls.LineIcon"/>.</summary>
public sealed record GestureHint(string Icon, string Title, string Text);

// Primeiros passos, ajuda da tela e dicas curtas.
public sealed partial class MainViewModel
{
    // Guia
    private GuideViewModel? _guide;
    private bool _guideMinimized;
    /// <summary>Guia em andamento (aberto ou recolhido numa faixa).</summary>
    public GuideViewModel? Guide { get => _guide; private set { if (Set(ref _guide, value)) RaiseGuide(); } }
    public bool HasGuide => Guide is not null && !_guideMinimized;
    /// <summary>Recolhido: uma faixa em cima da pagina, para experimentar sem perder o lugar.</summary>
    public bool ShowGuideHint => Guide is not null && _guideMinimized && !IsHelpOpen;
    /// <summary>Convite no Inicio: quem ja usava o app antes do guia, ou fechou no meio dele.</summary>
    public bool ShowGuideInvite => Guide is null && !_inviteHidden && Settings.GuideState is not (AppSettings.GuideDone or AppSettings.GuideSkipped) && Settings.Persist;
    private bool _inviteHidden;
    public string GuideInviteText => Settings.GuideState is null
        ? "Novidade: um guia rápido, com quatro cartões, mostra como abrir, editar e salvar."
        : "Quer uma ajuda para começar? Quatro cartões mostram como abrir, editar e salvar.";

    public RelayCommand OpenGuideCommand => _openGuide ??= new RelayCommand(OpenGuide);
    public RelayCommand DismissGuideCommand => _dismissGuide ??= new RelayCommand(SkipGuide);
    public RelayCommand ResumeGuideCommand => _resumeGuide ??= new RelayCommand(() => { _guideMinimized = false; Guide?.RaiseAll(); RaiseGuide(); });
    private RelayCommand? _openGuide, _dismissGuide, _resumeGuide;

    /// <summary>Abre (ou reabre) o guia sem mexer no save, na pagina nem na edicao.</summary>
    public void OpenGuide()
    {
        IsMenuOpen = false;
        _guideMinimized = false;
        if (Guide is null) Guide = new GuideViewModel(this);
        else { Guide.Step = 0; RaiseGuide(); }
    }

    /// <summary>
    /// Primeira abertura: mostra o guia uma unica vez. Recuperacao de falha, arquivo recebido e qualquer pergunta aberta
    /// vem antes; nesses casos fica so o convite do Inicio.
    /// </summary>
    private void OfferGuide(bool somethingElseFirst)
    {
        if (Settings.GuideState != AppSettings.GuidePending)
            return;
        Settings.GuideState = "offered";
        Settings.Save();
        if (!somethingElseFirst && Dialog is null && !HasSave && !IsOpening && !IsHelpOpen)
            OpenGuide();
        else RaiseGuide();
    }

    /// <summary>Idioma trocado no meio do guia: ele volta na proxima abertura, ja no idioma novo.</summary>
    private void ReopenGuideAfterRestart()
    {
        if (Guide is null || Settings.GuideState is AppSettings.GuideDone or AppSettings.GuideSkipped) return;
        Settings.GuideState = AppSettings.GuidePending;
        Settings.Save();
    }

    public void FinishGuide() => EndGuide(AppSettings.GuideDone);
    public void SkipGuide() => EndGuide(AppSettings.GuideSkipped);
    private void EndGuide(string state)
    {
        if (Settings.GuideState != AppSettings.GuideDone) // rever e fechar nao desfaz o "concluido"
            Settings.GuideState = state;
        Settings.Save();
        _guideMinimized = false;
        _inviteHidden = true;
        Guide = null;
        RaiseGuide();
    }

    /// <summary>Recolhe o guia numa faixa, no passo dado.</summary>
    public void MinimizeGuide(int step)
    {
        if (Guide is not { } guide) return;
        guide.Step = step;
        _guideMinimized = true;
        guide.RaiseAll();
        RaiseGuide();
    }

    /// <summary>Um save abriu com o guia na tela: o guia vira a dica do passo seguinte.</summary>
    private void GuideSawSave()
    {
        if (Guide is { } guide) MinimizeGuide(System.Math.Max(2, guide.Step));
    }

    private void RaiseGuide()
    {
        foreach (var p in (string[])[nameof(HasGuide), nameof(ShowGuideHint), nameof(ShowGuideInvite), nameof(GuideInviteText)]) Raise(p);
        RefreshHint();
    }

    /// <summary>Vai para a lista de saves (sem save aberto, ela ja e a tela).</summary>
    public void CurrentPageToSaves() { IsHelpOpen = false; if (HasSave) CurrentPage = SaveManager; }

    // Ajuda da tela
    /// <summary>Abre a Ajuda no topico (HelpContent, ID estavel); Voltar devolve a mesma pagina, do jeito que estava.</summary>
    public RelayCommand HelpTopicCommand => _helpTopic ??= new RelayCommand(p => { if (p is string topic) OpenHelpTopic(topic); });
    private RelayCommand? _helpTopic;
    public void OpenHelpTopic(string topic)
    {
        Help.Topic = topic;
        IsHelpOpen = true;
    }
    public RelayCommand PageHelpCommand => _pageHelp ??= new RelayCommand(() => OpenHelpTopic(HasSave ? HelpContent.TopicFor(ToolIds.Of(CurrentPage)) : HelpContent.Saves));
    private RelayCommand? _pageHelp;

    // Dicas curtas: uma por pagina, so para quem comecou com o guia; dispensar vale para sempre
    /// <summary>A dica que está na tela (vazio = nenhuma). "Entendi" registra esta, e não a que valeria no momento do clique.</summary>
    public string HintId { get; private set; } = "";
    private void RefreshHint()
    {
        var id = HasSave && Settings.GuideState is not null && Guide is null && !IsHelpOpen ? ToolIds.Of(CurrentPage) switch
        {
            ToolIds.Boxes => TeachesTouch ? "boxes-touch" : "boxes-mouse",
            ToolIds.Bank => "bank",
            _ => "",
        } : "";
        if (Settings.HintsSeen.Contains(id)) id = "";
        if (id == HintId) return;
        HintId = id;
        foreach (var p in (string[])[nameof(HintId), nameof(Hints), nameof(HasHint)]) Raise(p);
    }
    /// <summary>Só os gestos que existem neste aparelho e nesta página. A lista completa fica em Ajuda › Gestos.</summary>
    public IReadOnlyList<GestureHint> Hints => HintId switch
    {
        "boxes-touch" =>
        [
            new("tap", "Toque", "abre o Pokémon"),
            new("drag", "Segure e arraste", "move o Pokémon"),
            new("swipe", "Deslize na grade", "troca de caixa"),
            new("multi", "Selecionar", "marca vários"),
        ],
        "boxes-mouse" =>
        [
            new("mouse", "Clique", "abre o Pokémon"),
            new("drag", "Arraste", "move o Pokémon"),
            new("multi", "Ctrl+clique", "marca vários"),
            new("▦", "Nome da caixa", "mostra todas"),
        ],
        "bank" =>
        [
            new("🏦", "Bank", "guarda Pokémon fora do save"),
            new("move", "Mover", "tira do lugar de origem"),
            new("copy", "Copiar", "deixa o original onde está"),
        ],
        _ => [],
    };
    public bool HasHint => HintId.Length > 0;
    public RelayCommand DismissHintCommand => _dismissHint ??= new RelayCommand(() =>
    {
        if (!HasHint) return;
        Settings.HintsSeen.Add(HintId);
        Settings.Save();
        RefreshHint();
    });
    private RelayCommand? _dismissHint;
}
