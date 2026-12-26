using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using PKHeX.Modern.Services;
using PKHeX.Modern.ViewModels;

namespace PKHeX.Modern.Controls;

/// <summary>"?" de uma tela: abre a Ajuda no tópico dela (HelpContent, por ID). Voltar devolve a tela como estava.</summary>
public sealed class HelpButton : Button
{
    protected override Type StyleKeyOverride => typeof(Button);

    public static readonly StyledProperty<string> TopicProperty = AvaloniaProperty.Register<HelpButton, string>(nameof(Topic), "");
    public string Topic { get => GetValue(TopicProperty); set => SetValue(TopicProperty, value); }

    public HelpButton()
    {
        Classes.AddRange(["ghost", "small", "helpButton"]);
        Content = "?";
        var name = Loc.T("Ajuda desta tela");
        AutomationProperties.SetName(this, name);
        ToolTip.SetTip(this, name);
    }

    protected override void OnClick()
    {
        base.OnClick();
        this.GetVisualAncestors().OfType<Control>().Select(c => c.DataContext).OfType<MainViewModel>().FirstOrDefault()?.OpenHelpTopic(Topic);
    }
}
