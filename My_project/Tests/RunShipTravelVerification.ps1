param(
    [string]$UnityEditor,
    [ValidateSet('Travel','Thinker','Turn','Galaxy','Economy','Settlement','Supply','SupplyChain','Extended','Scenes','Overview')]
    [string]$Suite = 'Travel',
    [switch]$HalfStock
)
$ErrorActionPreference = 'Stop'
if ($HalfStock -and $Suite -notin 'Supply','SupplyChain') { throw 'HalfStock применяется только к проверкам снабжения' }
$projectRoot = Split-Path $PSScriptRoot -Parent
$workspace = Join-Path (Split-Path $projectRoot -Parent) '.tests'
$testRoot = Join-Path $workspace 'Unity'
if (!$UnityEditor) {
    $versionLine = Get-Content (Join-Path $projectRoot 'ProjectSettings/ProjectVersion.txt') | Select-Object -First 1
    $version = $versionLine.Split(':')[1].Trim()
    $UnityEditor = Join-Path $env:ProgramFiles "Unity/Hub/Editor/$version/Editor/Unity.exe"
}
$UnityEditor = (Resolve-Path -LiteralPath $UnityEditor).Path

# Проверки используют одну копию. Ссылки на каталоги за её пределами недопустимы.
function Assert-TestPath([string]$Path) {
    if ((Get-Item -LiteralPath $Path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Обнаружена ссылка в пути проверки $Path"
    }
}

# Учитываем изменения рабочего дерева, включая файлы, ещё не добавленные в Git.
function Get-ProjectFiles([string]$Root) {
    $items = @{}
    $pending = [Collections.Generic.Stack[string]]::new()
    foreach ($folder in 'Assets','Packages','ProjectSettings') { $pending.Push($folder) }
    while ($pending.Count) {
        $relative = $pending.Pop()
        $path = Join-Path $Root $relative
        if (!(Test-Path -LiteralPath $path)) { continue }
        Assert-TestPath $path
        $items[$relative] = $null
        foreach ($entry in ([IO.DirectoryInfo]::new($path)).EnumerateFileSystemInfos()) {
            $name = Join-Path $relative $entry.Name
            if ($Root -eq $projectRoot -and $name -in 'Assets\_Recovery','Assets\_Recovery.meta') { continue }
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Обнаружена ссылка $name" }
            if ($entry -is [IO.DirectoryInfo]) { $pending.Push($name) }
            else { $items[$name] = $entry }
        }
    }
    return $items
}

function Sync-TestProject {
    $source = Get-ProjectFiles $projectRoot
    foreach ($folder in 'Assets','Packages','ProjectSettings') {
        if (!$source.ContainsKey($folder)) { throw "В проекте отсутствует $folder" }
    }
    $source['Assets\Editor'] = $null
    foreach ($test in 'ShipTravelPlannerVerification.cs','ShipTravelAiVerification.cs') {
        $source["Assets\Editor\$test"] = Get-Item -LiteralPath (Join-Path $PSScriptRoot $test)
    }

    # Обновляем только три входных каталога. Library и прочие кэши Unity сохраняются.
    $existing = Get-ProjectFiles $testRoot
    $removed = 0
    foreach ($name in ($existing.Keys | Sort-Object -Descending)) {
        if ($source.ContainsKey($name)) { continue }
        # Unity создаёт свои метаданные для тестовых скриптов.
        if ($name.EndsWith('.meta') -and $source.ContainsKey($name.Substring(0, $name.Length - 5))) { continue }
        $path = Join-Path $testRoot $name
        if ($null -eq $existing[$name]) { [IO.Directory]::Delete($path, $false) }
        else { Remove-Item -LiteralPath $path -Force }
        $removed++
    }
    $copied = 0
    foreach ($name in ($source.Keys | Sort-Object)) {
        $file = $source[$name]
        $path = Join-Path $testRoot $name
        if ($null -eq $file) {
            [void][IO.Directory]::CreateDirectory($path)
            continue
        }
        $old = $existing[$name]
        if ($old -and $file.Length -eq $old.Length -and
            (Get-FileHash -LiteralPath $file.FullName).Hash -eq (Get-FileHash -LiteralPath $path).Hash) { continue }
        Copy-Item -LiteralPath $file.FullName -Destination $path -Force
        $copied++
    }
    Write-Output "Unity project: $testRoot (copied=$copied removed=$removed)"
}

$checks = @{
    Travel   = @('TravelForecastVerification.Run','TRAVEL_VERIFICATION_PASS')
    Thinker  = @('_Project.Scripts.Editor.ThinkerVerification.Run','THINKER_VERIFICATION_PASS')
    Turn     = @('_Project.Scripts.Editor.TurnControllerVerification.Run','TURN_VERIFICATION_PASS')
    Galaxy   = @('_Project.Scripts.Editor.GalaxyTurnVerification.Run','GALAXY_VERIFICATION_PASS')
    Economy  = @('_Project.Scripts.Editor.GalaxyEconomyVerification.Run','ECONOMY_VERIFICATION_PASS')
    Settlement = @('_Project.Scripts.Editor.SettlementVerification.Run','SETTLEMENT_VERIFICATION_PASS')
    Supply   = @('_Project.Scripts.Editor.SectorSupplyVerification.Run','SUPPLY_VERIFICATION_PASS')
    SupplyChain = @('_Project.Scripts.Editor.SectorSupplyVerification.RunChain','SUPPLY_CHAIN_PASS')
    Extended = @('_Project.Scripts.Editor.GalaxyTurnVerification.RunExtended','GALAXY_VERIFICATION_PASS')
    Scenes   = @('_Project.Scripts.Editor.SceneTurnVerification.Run','SCENE_VERIFICATION_PASS')
    Overview = @('_Project.Scripts.Editor.SceneTurnVerification.RunOverview','OVERVIEW_VERIFICATION_PASS')
}
$method, $success = $checks[$Suite]
[void][IO.Directory]::CreateDirectory($workspace)
Assert-TestPath $workspace

# Файловая блокировка не позволяет второму процессу вносить правки во время проверки.
$lockPath = Join-Path $workspace 'runner.lock'
if (Test-Path -LiteralPath $lockPath) { Assert-TestPath $lockPath }
try { $lock = [IO.File]::Open($lockPath, 'OpenOrCreate', 'ReadWrite', 'None') }
catch [IO.IOException] { throw "Не удалось занять тестовую копию. Возможно, другая проверка ещё выполняется. $($_.Exception.Message)" }
try {
    $marker = Join-Path $testRoot '.u01-test-copy'
    if (!(Test-Path -LiteralPath $testRoot)) {
        New-Item -ItemType Directory -Path $testRoot | Out-Null
        New-Item -ItemType File -Path $marker | Out-Null
    }
    Assert-TestPath $testRoot
    if (!(Test-Path -LiteralPath $marker -PathType Leaf)) { throw "Папка не создана для тестов $testRoot" }
    # При ошибке пакетного запуска Unity оставляет файл, но освобождает блокировку.
    $unityLock = Join-Path $testRoot 'Temp/UnityLockfile'
    if (Test-Path -LiteralPath $unityLock) {
        Assert-TestPath (Join-Path $testRoot 'Temp')
        Assert-TestPath $unityLock
        try { [IO.File]::Open($unityLock, 'Open', 'ReadWrite', 'None').Dispose() }
        catch [IO.IOException] { throw "Тестовый проект открыт в Unity" }
    }

    # Проверяем возможность удалить собственный файл до синхронизации.
    $probe = Join-Path $testRoot ([IO.Path]::GetRandomFileName())
    New-Item -ItemType File -Path $probe | Out-Null
    Remove-Item -LiteralPath $probe
    Sync-TestProject

    $logPath = Join-Path $workspace "$Suite.log"
    if (Test-Path -LiteralPath $logPath) {
        Assert-TestPath $logPath
        Remove-Item -LiteralPath $logPath
    }
    $arguments = '-batchmode -nographics -projectPath "{0}" -executeMethod {1} -logFile "{2}"' -f $testRoot, $method, $logPath
    if ($Suite -in 'Supply','SupplyChain') {
        # Пробная квота заводов берётся из рабочего Jobs только для проверки в редакторе.
        $catalog = Get-Content -LiteralPath (Join-Path $projectRoot 'Docs/04 Контент/Jobs.json') -Encoding UTF8 -Raw | ConvertFrom-Json
        $supply = @($catalog.jobs | Where-Object {
            $_.behavior -eq 'Supply' -and $_.scope -eq 'Station' -and $_.productionSite -eq 'Factory'
        })
        if ($supply.Count -ne 1 -or $supply[0].rounding -ne 'ceil' -or [int]$supply[0].modulesPerShip -le 0) {
            throw 'Нужна одна квота Supply для заводов с округлением вверх'
        }
        $arguments += ' -factoryModulesPerShip ' + [int]$supply[0].modulesPerShip
        if ($HalfStock) { $arguments += ' -halfStock' }
    }
    # Проверки в Play Mode сами завершают редактор после выполнения.
    if ($Suite -notin 'Travel','Scenes','Overview') { $arguments += ' -quit' }
    Write-Output "Verification log: $logPath"
    $process = Start-Process -FilePath $UnityEditor -ArgumentList $arguments -WindowStyle Hidden -PassThru
    $process.WaitForExit()
    $log = Get-Content -LiteralPath $logPath -Encoding UTF8
    $log | Select-String 'TRAVEL_CHECK_PASS|TRAVEL_AI_CHECK_PASS|VERIFICATION_|GALAXY_|EDITOR_CAMERA_PASS|SUPPLY_CHAIN_PASS|^SETTLEMENT_'
    # Две системы ввода могут пересечься при загрузке и разойтись до проверки следующего кадра.
    if ($Suite -in 'Scenes','Overview' -and ($log -match 'There can be only one active Event System')) {
        throw "При переключении карт одновременно активировались две системы ввода. Журнал $logPath"
    }
    if ($process.ExitCode -ne 0 -or !($log -match $success)) {
        $log | Select-Object -Last 40
        throw "Проверка $Suite завершилась с ошибкой."
    }
}
finally { $lock.Dispose() }
