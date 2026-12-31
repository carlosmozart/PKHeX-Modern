# Testes de regressao headless do PKHeX.Modern.
# Cada teste roda numa pasta temporaria com COPIAS dos saves de ../../saves (os originais nunca sao alterados).
# Uso: powershell -File Tools/PKHeX.Modern.Tests/run-tests.ps1 [Nome...]   (sem nomes = todos)
param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Only)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$saves = Join-Path $root 'saves'
if ($env:PKHEX_TEST_SAVES) { $saves = $env:PKHEX_TEST_SAVES }
# nome usado pelo teste -> arquivo em saves/
$suites = [ordered]@{
    'CollectionSources' = @{}
    'DuplicateAudit' = @{}
    'LivingDexApply' = @{}
    'RoamerTMsDex' = @{ 'fr.sav' = 'fire red.sav'; 'em.sav' = 'Pokemon Emerald Version.sav' }
    'SmallTools' = @{ 'fr.sav' = 'fire red.sav'; 'or.sav' = 'Omega Ruby.sav' }
    'EmulatorSaves' = @{ 'fr.sav' = 'fire red.sav'; 'hg.sav' = 'Pokemon Heart Gold Version.sav'; 'moon.sav' = 'moon.sav' }
    'ShowdownLegal' = @{ 'fr.sav' = 'fire red.sav'; 'sv.sav' = 'Scarlet'; 'hg.sav' = 'Pokemon Heart Gold Version.sav'; 'sh.sav' = 'shield' }
    'GameStage4' = @{ 'em.sav' = 'Pokemon Emerald Version.sav'; 'hg.sav' = 'Pokemon Heart Gold Version.sav'; 'or.sav' = 'Omega Ruby.sav'; 'ru.sav' = 'Ruby.sav'; 'sa.sav' = 'Sapphire.sav' }
    'UnlockShortcuts' = @{ 'y.sav' = 'Pokemon Y'; 'moon.sav' = 'moon.sav'; 'um.sav' = 'Pok?mon Ultra Moon' }
    'DexComplete' = @{ 'red.sav' = 'POKEMON RED-0.sav'; 'cr.sav' = 'Pokemon Crystal Version.sav'; 'em.sav' = 'Pokemon Emerald Version.sav'; 'hg.sav' = 'Pokemon Heart Gold Version.sav'; 'bw.sav' = 'Pokemon - Black Version.sav'; 'y.sav' = 'Pokemon Y'; 'moon.sav' = 'moon.sav'; 'sh.sav' = 'shield'; 'sv.sav' = 'Scarlet'; 'za.sav' = 'ZA.sav' }
    'TrainerExtras' = @{ 'red.sav' = 'POKEMON RED-0.sav'; 'cr.sav' = 'Pokemon Crystal Version.sav'; 'em.sav' = 'Pokemon Emerald Version.sav'; 'fr.sav' = 'fire red.sav'; 'hg.sav' = 'Pokemon Heart Gold Version.sav'; 'bw.sav' = 'Pokemon - Black Version.sav'; 'y.sav' = 'Pokemon Y'; 'or.sav' = 'Omega Ruby.sav'; 'moon.sav' = 'moon.sav'; 'sh.sav' = 'shield' }
    'Evolution' = @{}
    'BoxReport' = @{}
    'EditorAnalysis' = @{ 'sv.sav' = 'Scarlet' }
    'BackupMetadata' = @{}
    'ShowdownTeam' = @{}
    'Touch' = @{}
    'Gestures' = @{}
    'BallPicker' = @{}
    'ThemePicker' = @{}
    'Showcase' = @{ 'sv.sav' = 'Scarlet' }
    'Palette' = @{}
    'Timeline' = @{}
    'Motion' = @{}
    'BankDetails' = @{}
    'ChangePreview' = @{}
    'LegalityGroups' = @{}
    'Diagnostics' = @{}
    'LivingDex' = @{}
    'Fashion' = @{ 'sv.sav' = 'Scarlet' }
    'Donuts' = @{ 'za.sav' = 'ZA.sav' }
    'Roamers' = @{ 'em.sav' = 'Pokemon Emerald Version.sav'; 'sa.sav' = 'Sapphire.sav'; 'fr.sav' = 'fire red.sav'; 'y.sav' = 'Pokemon Y' }
    'Clock' = @{ 'em.sav' = 'Pokemon Emerald Version.sav'; 'sa.sav' = 'Sapphire.sav' }
    'GameHistory' = @{ 'em.sav' = 'Pokemon Emerald Version.sav'; 'or.sav' = 'Omega Ruby.sav'; 'sh.sav' = 'shield'; 'sv.sav' = 'Scarlet' }
    'LegalizeClick' = @{}
    'UpdateAnim' = @{}
    'Raids' = @{ 'sh.sav' = 'shield'; 'sv.sav' = 'Scarlet' }
    'Qr' = @{ 'moon.sav' = 'moon.sav' }
    'Daycare' = @{ 'cr.sav' = 'Pokemon Crystal Version.sav'; 'em.sav' = 'Pokemon Emerald Version.sav'; 'bw.sav' = 'Pokemon - Black Version.sav' }
    'WonderCards' = @{ 'hg.sav' = 'Pokemon Heart Gold Version.sav'; 'bw.sav' = 'Pokemon - Black Version.sav'; 'or.sav' = 'Omega Ruby.sav' }
    'BoxFolders' = @{ 'fr.sav' = 'fire red.sav'; 'moon.sav' = 'moon.sav' }
    'HiddenPower' = @{ 'fr.sav' = 'fire red.sav'; 'y.sav' = 'Pokemon Y'; 'cr.sav' = 'Pokemon Crystal Version.sav' }
    'Pokerus' = @{ 'fr.sav' = 'fire red.sav'; 'moon.sav' = 'moon.sav' }
    'Android' = @{}
    'Restart' = @{}
    # Sprites do porte x PKHeX original (System.Drawing), pixel a pixel; le os saves de saves/ direto, so em memoria
    'SpriteParity' = @{}
    'SaveFocus' = @{}
    'Search' = @{}
    'EncounterBrowse' = @{}
    'Batch' = @{}
    'Game' = @{ 'red.sav' = 'POKEMON RED-0.sav'; 'cr.sav' = 'Pokemon Crystal Version.sav'; 'fr.sav' = 'fire red.sav'; 'hg.sav' = 'Pokemon Heart Gold Version.sav'; 'bw.sav' = 'Pokemon - Black Version.sav'; 'y.sav' = 'Pokemon Y'; 'moon.sav' = 'moon.sav'; 'em.sav' = 'Pokemon Emerald Version.sav' }
    'NameHint' = @{ 'r.sav' = 'Ruby.sav'; 'red.sav' = 'POKEMON RED-0.sav'; 'fr.sav' = 'fire red.sav'; 'cr.sav' = 'Pokemon Crystal Version.sav' }
    'Home' = @{}
    'HardcoreNuzlocke' = @{}
    'ShinyHunt' = @{}
    'BoxTabs' = @{}
    'SidebarSaves' = @{}
    'Fonts' = @{}
    'Symbols' = @{}
    'TeamTypes' = @{}
    'BackupCompare' = @{}
    'OriginDex' = @{}
    'Compare' = @{}
    'OpenGuard' = @{}
    'AppTransfer' = @{}
    'GameEvents' = @{ 'sv.sav' = 'Scarlet'; 'red.sav' = 'POKEMON RED-0.sav'; 'yw.sav' = 'Yellow.sav'; 'za.sav' = 'ZA.sav'; 'sa.sav' = 'Sapphire.sav'; 'hg.sav' = 'Pokemon Heart Gold Version.sav'; 'or.sav' = 'Omega Ruby.sav'; 'fr.sav' = 'fire red.sav'; 'moon.sav' = 'moon.sav'; 'em.sav' = 'Pokemon Emerald Version.sav' }
    'Language' = @{}
    'LanguageEs' = @{}
    'LanguageZh' = @{}
    'PartyGaps' = @{ 'fr.sav' = 'fire red.sav' }
    'RomHack' = @{ 'fr.sav' = 'fire red.sav'; 'sa.sav' = 'Sapphire.sav'; 'ru.sav' = 'Ruby.sav'; 'em.sav' = 'Pokemon Emerald Version.sav'; 'hg.sav' = 'Pokemon Heart Gold Version.sav'; 'bl.sav' = 'Pokemon - Black Version.sav'; 'cr.sav' = 'Pokemon Crystal Version.sav'; 'red.sav' = 'POKEMON RED-0.sav'; 'or.sav' = 'Omega Ruby.sav' }
    'Friendship' = @{}
    'Feebas' = @{}
    'SaveAndGifts' = @{}
    'Updates' = @{}
    'SaveCompare' = @{ 'sh.sav' = 'shield'; 'hg.sav' = 'Pokemon Heart Gold Version.sav' }
    'SaveManager' = @{}
    'Adaptive' = @{}
    'Memory' = @{}
    'FirstSteps' = @{ 'y.sav' = 'Yellow.sav' }
    'Transfers' = @{}
    'BankSafety' = @{}
    'SaveSafety' = @{}
    'Layout'   = @{ 'fr.sav' = 'fire red.sav'; 'hg.sav' = 'Pokemon Heart Gold Version.sav'; 'sh.sav' = 'shield' }
    'Shiny'    = @{ 's.sav' = 'Sapphire.sav'; 'sh.sav' = 'shield' }
    'Forms'    = @{ 'sa.sav' = 'Sapphire.sav'; 'sh.sav' = 'shield'; 'em.sav' = 'Pokemon Emerald Version.sav'; 'sv.sav' = 'Scarlet' }
    'Yellow'   = @{ 'y.sav' = 'Yellow.sav' }
    'Tabs'     = @{ 'fr.sav' = 'fire red.sav'; 'hg.sav' = 'Pokemon Heart Gold Version.sav'; 'em.sav' = 'Pokemon Emerald Version.sav' }
    'Variants' = @{ 'fr.sav' = 'fire red.sav' }
    'Fixes'    = @{ 's.sav' = 'Sapphire.sav'; 'sh0.sav' = 'shield' }
}
$failed = @()
foreach ($name in $suites.Keys) {
    if ($Only -and $Only -notcontains $name) { continue }
    if ($name -eq 'SpriteParity' -and [Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
        Write-Host '[SpriteParity] pulado: requer Windows (System.Drawing)' -ForegroundColor Yellow
        continue
    }
    $work = Join-Path ([IO.Path]::GetTempPath()) ("pkhex-modern-tests\" + $name + '-' + [guid]::NewGuid())
    New-Item -ItemType Directory -Force $work | Out-Null
    try {
        $missing = $false
        foreach ($kv in $suites[$name].GetEnumerator()) {
            $src = Join-Path $saves $kv.Value
            if (-not (Test-Path $src)) { Write-Host "[$name] pulado: falta saves\$($kv.Value)" -ForegroundColor Yellow; $missing = $true; break }
            Copy-Item $src (Join-Path $work $kv.Key)
        }
        if ($missing) { continue }
        Write-Host "== $name ($work)" -ForegroundColor Cyan
        $proj = Join-Path $PSScriptRoot "$name\$name.csproj"
        $testArgs = @($work)
        if ($name -eq 'SpriteParity') { $testArgs += $saves }
        $restoreArgs = @()
        if ($env:PKHEX_TEST_NO_RESTORE -eq '1') { $restoreArgs = @('--no-restore') }
        dotnet run @restoreArgs -c Release --project $proj -- @testArgs | Where-Object { $_ -notmatch 'warning' }
        if ($LASTEXITCODE -ne 0) { $failed += $name }
    }
    finally {
        # Apaga a pasta temporaria do teste (antes elas se acumulavam em %TEMP%). PKHEX_TEST_KEEP=1 mantem para depurar.
        if ($env:PKHEX_TEST_KEEP -eq '1') { Write-Host "[$name] pasta mantida: $work" -ForegroundColor DarkGray }
        else { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
    }
}
if ($failed.Count) { Write-Host "FALHARAM: $($failed -join ', ')" -ForegroundColor Red; exit 1 }
Write-Host 'Todos os testes passaram.' -ForegroundColor Green
