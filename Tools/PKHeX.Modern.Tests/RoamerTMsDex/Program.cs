using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using PKHeX.Core;
using PKHeX.Modern;
using PKHeX.Modern.Services;
using PKHeX.Modern.ViewModels;

AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).WithInterFont().SetupWithoutStarting();
var work=args[0];int fails=0;
BankStorage.Root=Path.Combine(work,"bank");SaveBackup.Folder=Path.Combine(work,"backups");
void Check(string n,bool ok){Console.WriteLine($"{(ok?"OK":"FAIL")} {n}");if(!ok)fails++;}
var frPath=Path.Combine(work,"fr.sav");
if(!File.Exists(frPath)){Console.WriteLine("PULADO: sem fr.sav");return 0;}
var fr=CoreAdapter.LoadSave(frPath)!;CoreAdapter.Activate(fr);

// Roamer: Entei da FireRed com IVs sorteados (antes vinha sempre com IVs zerados) e legal.
var entei=EncounterDatabase.SearchEncounters(fr,(ushort)Species.Entei,true).First(e=>RoamerIVs3.IsTruncated(e));
var made=Enumerable.Range(0,12).Select(_=>(PK3)EncounterDatabase.ToEntity(fr,entei,out string? _)!).ToList();
Check("roamer gerado",made.All(p=>p is PK3));
Check("roamer legal",made.All(p=>new LegalityAnalysis(p).Valid));
Check("IVs nao zerados",made.Count(p=>p.IV32==0)<=1&&made.Select(p=>p.IV32).Distinct().Count()>3);
Check("so 8 bits de IV (bug do jogo)",made.All(p=>(p.IV32&0x3FFFFFFF)<=0xFF));
var shinyCrit=EncounterCriteria.Unrestricted with{Shiny=Shiny.Always};
var shiny=EncounterDatabase.ToEntity(fr,entei,shinyCrit,out _)!;
Check("roamer shiny legal",shiny.IsShiny&&new LegalityAnalysis(shiny).Valid);

// Mochila: todos os TMs.
string? msg=null;var bag=new BagPageViewModel(s=>msg=s);bag.Load(fr);
Check("botao TMs habilitado",bag.GiveAllTMsCommand.CanExecute(null));
bag.GiveAllTMsCommand.Execute(null);var tmMsg=msg;Console.WriteLine(tmMsg);
var b=CoreAdapter.GetBag(fr);bag.SaveCommand.Execute(null);b=CoreAdapter.GetBag(fr);
var tm=b.Pouches.First(p=>p.Type==InventoryType.TMHMs);
Check("50 TMs e 8 HMs na Gen 3",tm.Items.Count(i=>i.Index!=0&&i.Count>0)>=58);
var tms=tm.Items.Where(i=>i.Index!=0).ToList();
Check("99 de cada TM, HMs com 1",tms.Count(i=>i.Count==99)==50&&tms.Count(i=>i.Count==1)==8);
Check("ordem numerica",tms.Select(i=>i.Index).SequenceEqual(tms.Select(i=>i.Index).OrderBy(x=>x)));
Check("mensagem",tmMsg is not null&&tmMsg.Contains("TM"));
// TM adicionado a mao: na Gen 3/4 vai para o save em ordem numerica (o jogo nao deixa reordenar; issue 112 da PKForge)
var fr2=CoreAdapter.LoadSave(frPath)!;var bag2=new BagPageViewModel(s=>msg=s);bag2.Load(fr2);
var pv=bag2.Pouches.First(p=>p.Type==InventoryType.TMHMs);
foreach(var it in pv.Items)it.Selected=pv.Options[0];
var ids=pv.Options.Where(o=>o.Id!=0).Select(o=>o.Id).OrderBy(x=>x).ToList();
void Put(int slot,int id){pv.Items[slot].Selected=pv.Options.First(o=>o.Id==id);pv.Items[slot].Count=1;}
Put(0,ids[9]);Put(1,ids[1]);Put(5,ids[0]);
bag2.SaveCommand.Execute(null);
var saved2=CoreAdapter.GetBag(fr2).Pouches.First(p=>p.Type==InventoryType.TMHMs).Items;
Check("TMs a mao em ordem no save",saved2.Take(3).Select(i=>i.Index).SequenceEqual(new[]{ids[0],ids[1],ids[9]})&&saved2.Skip(3).All(i=>i.Index==0||i.Count==0));
Check("tela mostra a ordem do save",bag2.Pouches.First(p=>p.Type==InventoryType.TMHMs).Items.Take(3).Select(i=>i.Selected?.Id).SequenceEqual(new int?[]{ids[0],ids[1],ids[9]}));
Check("mensagem da ordem",msg is not null&&msg.Contains("ordem numérica"));
bag2.SaveCommand.Execute(null);
Check("ja em ordem: mensagem normal",msg=="Mochila aplicada. Lembre-se de salvar.");
var bw=BlankSaveFile.Get(GameVersion.B);var bwBag=CoreAdapter.GetBag(bw);var bwTm=bwBag.Pouches.First(p=>p.Type==InventoryType.TMHMs);
bwTm.Items[0].Index=bwTm.GetAllItems()[5];bwTm.Items[0].Count=1;bwTm.Items[1].Index=bwTm.GetAllItems()[0];bwTm.Items[1].Count=1;
Check("Gen 5 nao reordena",!CoreAdapter.SortTMsLikeTheGame(bw,bwBag)&&bwTm.Items[0].Index==bwTm.GetAllItems()[5]);
var gen1=BlankSaveFile.Get(GameVersion.RD);var bag1=new BagPageViewModel(_=>{});bag1.Load(gen1);
Check("sem bolso de TMs: desabilitado",!bag1.GiveAllTMsCommand.CanExecute(null));

// Pokedex: so o save aberto.
var folder=Path.Combine(work,"folder");Directory.CreateDirectory(folder);
var settings=new AppSettings{SavesFolder=folder};
var em=Path.Combine(work,"em.sav");if(File.Exists(em))File.Copy(em,Path.Combine(folder,"em.sav"),true);
var dex=new PokedexPageViewModel(settings,(_,_)=>{});dex.Load(fr);
var t=dex.RefreshAsync();while(!t.IsCompleted)Dispatcher.UIThread.RunJobs();
var all=dex.Stats;
Check("tem save aberto",dex.HasOpenSave&&!dex.OnlyOpenSave);
dex.OnlyOpenSave=true;
Check("fonte = save aberto",dex.OnlyOpenSave&&dex.SourceIndex>0);
Check("estatistica muda",File.Exists(em)?dex.Stats!=all:true);
dex.OnlyOpenSave=false;Check("volta para tudo",dex.SourceIndex==0&&dex.Stats==all);
Console.WriteLine(fails==0?"TUDO OK":$"{fails} FALHA(S)");return fails==0?0:1;
