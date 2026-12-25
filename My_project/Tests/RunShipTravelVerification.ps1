param([string]$UnityEditor)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
if (!$UnityEditor) {
    $versionLine = Get-Content (Join-Path $projectRoot 'ProjectSettings/ProjectVersion.txt') | Select-Object -First 1
    $version = $versionLine.Split(':')[1].Trim()
    $UnityEditor = Join-Path $env:ProgramFiles "Unity/Hub/Editor/$version/Editor/Unity.exe"
}
$UnityEditor = (Resolve-Path -LiteralPath $UnityEditor).Path

# Собираем чистый проект в отдельном каталоге. Проект пользователя остаётся открытым.
$testRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('u01-travel-check-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path "$testRoot/Assets" | Out-Null
foreach ($folder in 'Packages','ProjectSettings') {
    Copy-Item -LiteralPath (Join-Path $projectRoot $folder) -Destination $testRoot -Recurse
}
Get-ChildItem -LiteralPath "$projectRoot/Assets" -Force |
    Where-Object { $_.Name -notin '_Recovery','_Recovery.meta' } |
    Copy-Item -Destination "$testRoot/Assets" -Recurse
New-Item -ItemType Directory -Path "$testRoot/Assets/Editor" -Force | Out-Null
foreach ($test in 'ShipTravelPlannerVerification.cs','ShipTravelAiVerification.cs') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $test) -Destination "$testRoot/Assets/Editor"
}
$logPath = Join-Path $testRoot 'verification.log'
$arguments = '-batchmode -nographics -projectPath "{0}" -executeMethod TravelForecastVerification.Run -logFile "{1}"' -f $testRoot, $logPath
Write-Output "Verification log: $logPath"
$process = Start-Process -FilePath $UnityEditor -ArgumentList $arguments -WindowStyle Hidden -PassThru
$process.WaitForExit()
$log = Get-Content -LiteralPath $logPath
$log | Select-String 'TRAVEL_CHECK_PASS|TRAVEL_AI_CHECK_PASS|VERIFICATION_'
if ($process.ExitCode -ne 0 -or !($log -match 'TRAVEL_VERIFICATION_PASS')) {
    $log | Select-Object -Last 40
    throw 'Travel verification failed.'
}
