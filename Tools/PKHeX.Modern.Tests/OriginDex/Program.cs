using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using PKHeX.Core;
using PKHeX.Modern;
using PKHeX.Modern.Services;
using PKHeX.Modern.ViewModels;

// Pokedex: Origin Dex (so conta o Pokemon obtido na geracao de estreia da especie ou da forma) e as categorias da
// lista "Formas e generos" (regionais, genero, outras, Alcremie). Saves e bank sinteticos.
AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont().With(PKHeX.Modern.Theme.FontFallbacks.Options(android: false)).SetupWithoutStarting();
int fails = 0;
void Check(string name, bool ok, string extra = "") { Console.WriteLine($"{(ok ? "OK" : "FAIL")} {name} {extra}"); if (!ok) fails++; }
void Pump(int n = 12) { for (int i = 0; i < n; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }
void Wait(Task task) { for (int i = 0; i < 4000 && !task.IsCompleted; i++) { Pump(1); System.Threading.Thread.Sleep(5); } task.GetAwaiter().GetResult(); }
var work = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "pkhex-origindex-" + Guid.NewGuid()); Directory.CreateDirectory(work);
BankStorage.Root = Path.Combine(work, "bank"); SaveBackup.Folder = Path.Combine(work, "backups");
CoreAdapter.SetLanguage("en");

// Geracao de estreia e categoria de cada forma
byte FormOf(ushort species, byte form) => form;
EntityContext ContextOf(ushort species, byte form) => PokedexService.GetForms(species).First(f => f.Form == form).Context;
int Origin(Species s, byte form) => PokedexService.GetFormOriginGeneration((ushort)s, form, PokedexService.GetGeneration((ushort)s));
DexFormCategory Cat(Species s, byte form) => PokedexService.GetCategory((ushort)s, FormOf((ushort)s, form), ContextOf((ushort)s, form));
Check("estreia: Bulbasaur Gen 1, Vulpix de Alola Gen 7, Unown C Gen 2", Origin(Species.Bulbasaur, 0) == 1 && Origin(Species.Vulpix, 1) == 7 && Origin(Species.Unown, 2) == 2);
Check("estreia: Growlithe de Hisui Gen 8, Tauros de Paldea Gen 9, Rotom Calor Gen 4, Basculin azul Gen 5",
    Origin(Species.Growlithe, 1) == 8 && Origin(Species.Tauros, 1) == 9 && Origin(Species.Rotom, 1) == 4 && Origin(Species.Basculin, 1) == 5,
    $"{Origin(Species.Growlithe, 1)} {Origin(Species.Tauros, 1)} {Origin(Species.Rotom, 1)} {Origin(Species.Basculin, 1)}");
Check("categorias: Vulpix de Alola, Meowth de Galar, Growlithe de Hisui e Wooper de Paldea são regionais",
    Cat(Species.Vulpix, 1) == DexFormCategory.Regional && Cat(Species.Meowth, 2) == DexFormCategory.Regional
    && Cat(Species.Growlithe, 1) == DexFormCategory.Regional && Cat(Species.Wooper, 1) == DexFormCategory.Regional);
Check("categorias: Meowstic fêmea é gênero; Alcremie, Unown e Pikachu de boné ficam nas suas",
    Cat(Species.Meowstic, 1) == DexFormCategory.Gender && Cat(Species.Alcremie, 1) == DexFormCategory.Alcremie
    && Cat(Species.Unown, 5) == DexFormCategory.Other && PokedexService.GetForms((ushort)Species.Pikachu).Where(f => f.Form > 0).All(f => PokedexService.GetCategory((ushort)Species.Pikachu, f.Form, f.Context) == DexFormCategory.Other)
    && Cat(Species.Bulbasaur, 0) == DexFormCategory.Base);

// Save aberto (Black): Bulbasaur, Pikachu e Snivy obtidos na Gen 5. Bank: um Bulbasaur da Gen 1 e um Vulpix de Alola do Sun.
T Mon<T>(T pk, Species species, GameVersion version, byte form = 0) where T : PKM
{
    pk.Species = (ushort)species; pk.Form = form; pk.Version = version; pk.CurrentLevel = 10;
    pk.OriginalTrainerName = "TEST"; pk.TID16 = 1; pk.Language = 2; pk.ClearNickname(); pk.RefreshChecksum();
    return pk;
}
var black = BlankSaveFile.Get(GameVersion.B);
black.SetBoxSlotAtIndex(Mon(new PK5(), Species.Bulbasaur, GameVersion.B), 0, 0);
black.SetBoxSlotAtIndex(Mon(new PK5(), Species.Pikachu, GameVersion.B), 0, 1);
black.SetBoxSlotAtIndex(Mon(new PK5(), Species.Snivy, GameVersion.B), 0, 2);
var bank = BankStorage.GetBanks()[0];
var box = BankStorage.GetBoxes(bank)[0];
var gen1 = Mon(new PK1(), Species.Bulbasaur, GameVersion.RD);
BankStorage.WriteSlot(box, 0, gen1);
BankStorage.WriteSlot(box, 1, Mon(new PK7(), Species.Vulpix, GameVersion.SN, 1));

var page = new PokedexPageViewModel(new AppSettings { SavesFolder = Path.Combine(work, "vazia") }, (_, _) => { });
page.Load(black);
Wait(page.RefreshAsync());
DexCardViewModel Card(Species s, byte form = 0) => page.Cards.First(c => c.Entry.Species == (ushort)s && c.Entry.Form == form && c.Entry.Gender <= 0);
int Scope() => int.Parse(Regex.Match(page.Stats, @"Living dex \d+/(\d+)").Groups[1].Value);

Check("sem Origin Dex: o Bulbasaur conta duas vezes e o Pikachu conta", Card(Species.Bulbasaur).OwnedCount == 2 && Card(Species.Pikachu).IsOwned, page.Stats);
page.OriginOnly = true; Pump();
Check("Origin Dex: só o Bulbasaur da Gen 1 conta", Card(Species.Bulbasaur).OwnedCount == 1 && Card(Species.Bulbasaur).OtherOriginCount == 1);
Check("Origin Dex: Pikachu da Gen 5 não conta (falta um da Gen 1)", !Card(Species.Pikachu).IsOwned && Card(Species.Pikachu).IsCaught
    && Card(Species.Pikachu).StatusText.Contains("outra geração") && Card(Species.Pikachu).StatusText.Contains("Gen 1"), Card(Species.Pikachu).StatusText);
Check("Origin Dex: Snivy do Black conta (estreou na Gen 5)", Card(Species.Snivy).IsOwned);
Check("Origin Dex: resumo conta só os nativos (Bulbasaur e Snivy)", page.Stats.StartsWith("Living dex 2/1025 "), page.Stats);
page.Selected = Card(Species.Bulbasaur); Pump();
Check("onde estão: o nativo primeiro, o outro com a geração em que foi obtido",
    page.Locations.Count == 2 && !page.Locations[0].Where.Contains("obtido na Gen") && page.Locations[1].Where.Contains("obtido na Gen 5"),
    string.Join(" | ", page.Locations.Select(l => l.Where)));
page.StatusIndex = 2; Pump(); // Faltando (living dex)
Check("filtro Faltando segue o Origin Dex", page.VisibleCards.Contains(Card(Species.Pikachu)) && !page.VisibleCards.Contains(Card(Species.Snivy)));
page.StatusIndex = 0;
page.OriginOnly = false; Pump();
Check("desligar o Origin Dex volta a contar tudo", Card(Species.Pikachu).IsOwned && Card(Species.Bulbasaur).OwnedCount == 2 && page.Stats.StartsWith("Living dex 4/1025 "));

// Formas e generos: Vulpix de Alola do Sun conta no Origin Dex; categorias tiram as entradas da contagem
page.ShowForms = true; page.OriginOnly = true; Pump();
Check("Origin Dex nas formas: Vulpix de Alola do Sun conta", Card(Species.Vulpix, 1).IsOwned && Card(Species.Vulpix, 1).Entry.Category == DexFormCategory.Regional);
int all = Scope();
int Count(DexFormCategory c) => page.Cards.Count(x => x.Entry.Category == c);
page.IncludeRegional = false; Pump();
Check("sem formas regionais: saem da lista e da contagem", Scope() == all - Count(DexFormCategory.Regional) && !page.VisibleCards.Contains(Card(Species.Vulpix, 1)),
    $"{all} → {Scope()} (regionais {Count(DexFormCategory.Regional)})");
page.IncludeAlcremie = false; Pump();
Check("sem os cremes da Alcremie: saem 8", Count(DexFormCategory.Alcremie) == 8 && Scope() == all - Count(DexFormCategory.Regional) - 8, $"{Count(DexFormCategory.Alcremie)}");
page.IncludeGender = false; page.IncludeOtherForms = false; Pump();
Check("só as formas normais: uma por espécie", Scope() == page.Cards.Count(x => x.Entry.Category == DexFormCategory.Base) && Scope() == PokedexService.MaxSpecies,
    $"{Scope()}");
page.IncludeRegional = page.IncludeAlcremie = page.IncludeGender = page.IncludeOtherForms = true; Pump();
Check("todas as categorias de volta", Scope() == all);
Check("a lista por espécie não muda com as categorias", (page.ShowForms = false) == false && Scope() == PokedexService.MaxSpecies);

Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHAS");
return fails == 0 ? 0 : 1;
