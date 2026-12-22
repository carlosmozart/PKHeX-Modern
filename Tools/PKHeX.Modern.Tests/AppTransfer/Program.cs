using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using PKHeX.Core;
using PKHeX.Modern;
using PKHeX.Modern.Services;
using PKHeX.Modern.ViewModels;

// Exportar e importar tudo num arquivo (Services/AppTransfer.cs): Bank, caçadas e preferências entre dois aparelhos.
AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().SetupWithoutStarting();
var work = args[0]; int fails = 0;
void Check(string n, bool ok) { Console.WriteLine($"{(ok ? "OK" : "FAIL")} {n}"); if (!ok) fails++; }
void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
// Espera uma tarefa da tela processando a fila da interface (esperar direto travaria: a continuação vai para a fila)
void Wait(Task t) { for (int i = 0; i < 1000 && !t.IsCompleted; i++) { Pump(); System.Threading.Thread.Sleep(10); } Pump(); }

// Cada "aparelho" tem a própria pasta de dados (bank, backups e, ao lado, shiny-hunt.json e app-backups)
void UseDevice(string name)
{
    BankStorage.Root = Path.Combine(work, name, "bank");
    SaveBackup.Folder = Path.Combine(work, name, "backups");
    BankLinks.Reset();
}
PK9 Mon(ushort species, string nick) { var pk = new PK9 { Species = species, Nickname = nick, IsNicknamed = true }; pk.RefreshChecksum(); return pk; }
Dictionary<string, string> Files(string root) => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
    .ToDictionary(f => Path.GetRelativePath(root, f).Replace('\\', '/'), f => Convert.ToBase64String(File.ReadAllBytes(f)));
ShinyHunt Hunt(ushort species, long count) => new() { Species = species, Version = (int)GameVersion.SL, Count = count };

// Aparelho A: dois bancos, três caixas, três Pokémon, um anexado com variante, uma caçada e dois troféus
UseDevice("A");
BankStorage.CreateBank("Segundo");
BankStorage.CreateBox("Segundo", "Lendários");
var boxesA = BankStorage.GetBoxes(BankStorage.DefaultBank);
BankStorage.WriteSlot(boxesA[0], 0, Mon(25, "PIKA_A"));
var second = BankStorage.GetBoxes("Segundo");
BankStorage.WriteSlot(second[0], 3, Mon(150, "MEW2_A"));
BankStorage.WriteSlot(second[1], 29, Mon(249, "LUGIA_A"));
File.WriteAllText(Path.Combine(BankStorage.Root, "anexados.json"), "[{\"Id\":\"X\",\"SavePath\":\"C:/A/sv.sav\",\"Variants\":[\"pk8\"]}]");
Directory.CreateDirectory(Path.Combine(BankStorage.Root, ".variantes", "X"));
File.WriteAllText(Path.Combine(BankStorage.Root, ".variantes", "X", "pk8.pk8"), "variante");
ShinyHuntStore.Save(new ShinyHuntData { Current = Hunt(133, 4096), Trophies = [Hunt(1, 10), Hunt(4, 20)] });
var settingsA = new AppSettings
{
    ThemeKey = "pixel", AccentColor = "cyan", FontKey = "inter", UiLanguage = "es", DarkTheme = false, SpriteSize = 3,
    LegalMode = false, Hardcore = true, AskLegalizeOnClick = false, GameNamesInEnglish = true,
    LastSavePath = "C:/A/sv.sav", RecentSaves = ["C:/A/sv.sav"], SavesFolder = "C:/A/saves", ExternalBankFolders = ["C:/A/ext"],
    LockedBoxes = new(StringComparer.OrdinalIgnoreCase) { ["C:/A/sv.sav"] = [1] }, EmulatorScan = true,
};
var bankA = Files(BankStorage.Root);

var (zip, summary) = AppTransfer.Export(settingsA);
Check("resumo da exportação", summary is { Banks: 2, Boxes: 3, Pokemon: 3, Hunts: 3, HasSettings: true });
var packagePath = Path.Combine(work, "pacote.zip");
File.WriteAllBytes(packagePath, zip);
using (var z = ZipFile.OpenRead(packagePath))
{
    var names = z.Entries.Select(e => e.FullName).ToHashSet();
    Check("pacote tem manifesto, preferências, caçadas e bank", names.Contains("pkhex-modern.json") && names.Contains("settings.json") && names.Contains("shiny-hunt.json")
        && names.Contains("bank/anexados.json") && names.Contains("bank/.variantes/X/pk8.pk8") && names.Count(n => n.StartsWith("bank/") && n.EndsWith(".pk9")) == 3);
    var json = new StreamReader(z.GetEntry("settings.json")!.Open()).ReadToEnd();
    Check("preferências sem caminhos do aparelho", !json.Contains("C:/A") && !json.Contains("LastSavePath") && !json.Contains("RecentSaves") && !json.Contains("SavesFolder")
        && !json.Contains("ExternalBankFolders") && !json.Contains("LockedBoxes") && !json.Contains("EmulatorScan") && json.Contains("\"ThemeKey\": \"pixel\""));
}
var manifest = AppTransfer.Read(packagePath);
Check("manifesto lido", manifest.App == AppTransfer.AppName && manifest.Format == AppTransfer.Format && manifest.Version == UpdateChecker.CurrentText && manifest.Contents == summary);
Check("resumo em texto", AppTransfer.Describe(summary).SequenceEqual(["Bank: 3 Pokémon (caixas: 3, bancos: 2)", "Caçadas shiny: 3 (a atual e os troféus)", "Preferências: tema, cor, fonte, idioma e opções"]));

// Arquivos que não são pacote
string Error(Action a) { try { a(); return ""; } catch (InvalidDataException ex) { return ex.Message; } catch (Exception ex) { return "outra: " + ex.GetType().Name; } }
var notZip = Path.Combine(work, "nao-zip.zip"); File.WriteAllText(notZip, "texto");
var plainZip = Path.Combine(work, "outro.zip");
using (var z = ZipFile.Open(plainZip, ZipArchiveMode.Create)) using (var w = new StreamWriter(z.CreateEntry("main").Open())) w.Write("save");
var newer = Path.Combine(work, "novo.zip");
using (var z = ZipFile.Open(newer, ZipArchiveMode.Create)) using (var w = new StreamWriter(z.CreateEntry("pkhex-modern.json").Open()))
    w.Write(System.Text.Json.JsonSerializer.Serialize(manifest with { Format = 99 }));
Check("arquivo que não é zip recusado", Error(() => AppTransfer.Read(notZip)).StartsWith("Este arquivo não é um backup do PKHeX Modern"));
Check("zip sem manifesto recusado", Error(() => AppTransfer.Read(plainZip)).StartsWith("Este arquivo não é um backup do PKHeX Modern"));
Check("pacote de versão mais nova recusado", Error(() => AppTransfer.Read(newer)).Contains("versão mais nova"));

// Aparelho B: outro bank e outra caçada; importar substitui tudo e guarda o que havia
UseDevice("B");
BankStorage.WriteSlot(BankStorage.GetBoxes(BankStorage.DefaultBank)[0], 5, Mon(129, "VELHO_B"));
ShinyHuntStore.Save(new ShinyHuntData { Current = Hunt(129, 7) });
var settingsB = new AppSettings { LastSavePath = "D:/B/x.sav", RecentSaves = ["D:/B/x.sav"], SavesFolder = "D:/B/saves", EmulatorScan = false, UiLanguage = "pt-BR" };
var bankB = Files(BankStorage.Root);
var current = AppTransfer.Summarize(settingsB);
Check("resumo do aparelho", current is { Banks: 1, Boxes: 1, Pokemon: 1, Hunts: 1 });
var backup = AppTransfer.Import(packagePath, settingsB);
Check("bank igual ao do aparelho A", Files(BankStorage.Root) is var now && now.Count == bankA.Count && bankA.All(kv => now.TryGetValue(kv.Key, out var v) && v == kv.Value));
Check("Pokémon antigo saiu", !Files(BankStorage.Root).Keys.Any(k => k.Contains("Magikarp") || k.Contains("VELHO")) && BankStorage.ReadSlot(BankStorage.GetBoxes(BankStorage.DefaultBank)[0], 5) is null);
Check("sem pastas temporárias", !Directory.Exists(BankStorage.Root + ".importando") && !Directory.Exists(BankStorage.Root + ".antiga"));
var hunts = ShinyHuntStore.Load();
Check("caçadas do arquivo", hunts.Current is { Species: 133, Count: 4096 } && hunts.Trophies.Select(t => t.Species).SequenceEqual(new ushort[] { 1, 4 }));
Check("preferências aplicadas", settingsB is { ThemeKey: "pixel", AccentColor: "cyan", FontKey: "inter", UiLanguage: "es", DarkTheme: false, SpriteSize: 3, LegalMode: false, Hardcore: true, AskLegalizeOnClick: false, GameNamesInEnglish: true });
Check("caminhos do aparelho mantidos", settingsB is { LastSavePath: "D:/B/x.sav", SavesFolder: "D:/B/saves", EmulatorScan: false } && settingsB.RecentSaves.SequenceEqual(["D:/B/x.sav"])
    && settingsB.ExternalBankFolders.Count == 0 && settingsB.LockedBoxes.Count == 0);
Check("backup do que havia", File.Exists(backup) && Path.GetDirectoryName(backup) == AppTransfer.BackupFolder && AppTransfer.Read(backup).Contents is { Pokemon: 1, Hunts: 1 });

// O backup volta: importar o pacote guardado traz o bank e a caçada de antes
AppTransfer.Import(backup, settingsB);
Check("backup importado de volta", Files(BankStorage.Root) is var back && bankB.All(kv => back.TryGetValue(kv.Key, out var v) && v == kv.Value) && back.Count == bankB.Count
    && ShinyHuntStore.Load() is { Current.Species: 129, Trophies.Count: 0 });

// Zip com caminho para fora da pasta: recusado sem tocar no bank
var evil = Path.Combine(work, "malicioso.zip");
File.Copy(packagePath, evil);
using (var z = ZipFile.Open(evil, ZipArchiveMode.Update)) using (var w = new StreamWriter(z.CreateEntry("bank/../../fora.txt").Open())) w.Write("x");
var beforeEvil = Files(BankStorage.Root);
Check("caminho para fora recusado", Error(() => AppTransfer.Import(evil, settingsB)).StartsWith("Este arquivo não é um backup"));
Check("bank intacto e nada fora da pasta", Files(BankStorage.Root).Count == beforeEvil.Count && !File.Exists(Path.Combine(work, "B", "fora.txt")) && !File.Exists(Path.Combine(work, "fora.txt"))
    && !Directory.Exists(BankStorage.Root + ".importando"));

// Só os 5 pacotes "antes de importar" mais novos ficam
for (int i = 0; i < 5; i++) AppTransfer.Import(packagePath, settingsB);
Check("guarda só 5 backups", Directory.GetFiles(AppTransfer.BackupFolder, "*.zip").Length == 5);

// Pela tela: exportar grava o arquivo; importar pergunta, mostra o que muda e as páginas releem
UseDevice("C");
ShinyHuntStore.Save(new ShinyHuntData());
var vm = new MainViewModel(new AppSettings { CheckForUpdates = false, UiLanguage = "pt-BR" });
Pump();
byte[]? saved = null; string? savedName = null;
vm.SaveTransferFile = (bytes, name) => { saved = bytes; savedName = name; return Task.FromResult(true); };
Wait(vm.ExportAppDataAsync());
Check("exportar pela tela", saved is { Length: > 0 } && savedName == AppTransfer.SuggestedFileName() && vm.Status.StartsWith("Dados do app exportados: Bank: 0 Pokémon"));
vm.PickTransferFile = () => Task.FromResult<string?>(notZip);
var bad = vm.ImportAppDataAsync(); Pump();
Check("arquivo errado avisa", vm.Dialog?.Message.StartsWith("Este arquivo não é um backup") == true);
vm.Dialog?.Complete(false); Wait(bad);
vm.PickTransferFile = () => Task.FromResult<string?>(packagePath);
var cancel = vm.ImportAppDataAsync(); Pump();
Check("pergunta antes, com o que muda", vm.Dialog is { } d && d.Title == "Importar dados do app?" && d.Details.Contains("📥 Bank: 3 Pokémon (caixas: 3, bancos: 2)")
    && d.Details.Contains("🗑 Bank: 0 Pokémon (caixas: 0, bancos: 0)") && d.Message.Contains(manifest.Version));
vm.Dialog?.Complete(false); Wait(cancel);
Check("cancelar não muda nada", !Directory.Exists(AppTransfer.BackupFolder) && AppTransfer.Summarize(vm.Settings) is { Pokemon: 0, Hunts: 0 } && !vm.ShinyHunt.HasHunt);
var import = vm.ImportAppDataAsync(); Pump();
vm.Dialog?.Complete(true);
Wait(import);
Check("importar pela tela", import.IsCompletedSuccessfully && vm.Status.StartsWith("Dados importados.") && vm.Status.Contains("Feche e abra o app"));
Check("Bank relido", vm.Bank.Banks.Contains("Segundo") && vm.Bank.Banks.Count == 2);
Check("caçada relida", vm.ShinyHunt.HasHunt && ShinyHuntStore.Load().Current?.Species == 133);
Check("modo legal e Hardcore pela tela", !vm.LegalMode && vm.Hardcore && vm.Settings.ThemeKey == "pixel");

Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHA(S)");
return fails == 0 ? 0 : 1;
