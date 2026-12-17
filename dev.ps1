param(
    [ValidateSet('Run', 'Build', 'Stop', 'Status', 'Test')]
    [string]$Action = 'Run',
    [switch]$TakeOver
)

$ErrorActionPreference = 'Stop'
$repoPath = [IO.Path]::GetFullPath($PSScriptRoot)
$projectPath = Join-Path $repoPath 'battery-tray\BatteryTray.csproj'
$outputPath = Join-Path $repoPath '.dev\bin'
$dataPath = Join-Path $repoPath '.dev\data'
$devExe = Join-Path $outputPath 'battery-tray.exe'
$devDll = Join-Path $outputPath 'battery-tray.dll'
$installedExe = Join-Path $env:LOCALAPPDATA 'Programs\battery-tray\battery-tray.exe'
$previousDevMode = $env:BATTERY_TRAY_DEVELOPMENT
$previousDataPath = $env:BATTERY_TRAY_DATA_DIRECTORY

function Get-TrayProcesses {
    @(Get-CimInstance Win32_Process -Filter "Name = 'battery-tray.exe' OR Name = 'multi-tray.exe' OR Name = 'dotnet.exe'" |
        Where-Object { $_.Name -ne 'dotnet.exe' -or $_.CommandLine -match ('(?:^|[\s"])' + [regex]::Escape($devDll) + '(?:$|[\s"])') })
}

function Test-OwnedProcess($entry) {
    $entry.ExecutablePath -eq $devExe -or ($entry.Name -eq 'dotnet.exe' -and $entry.CommandLine -match
        ('(?:^|[\s"])' + [regex]::Escape($devDll) + '(?:$|[\s"])'))
}

function Stop-TrayProcess($entry, [string]$eventName, [bool]$allowForce) {
    $process = Get-Process -Id $entry.ProcessId -ErrorAction SilentlyContinue
    if ($null -eq $process) { return }
    $signalled = $false
    try {
        $signal = [Threading.EventWaitHandle]::OpenExisting($eventName)
        try { $signalled = $signal.Set() } finally { $signal.Dispose() }
    } catch [Threading.WaitHandleCannotBeOpenedException] { }
    if ($signalled -and $process.WaitForExit(10000)) { return }
    if (!$allowForce) { throw 'The running app did not exit normally. Use -TakeOver for this restart.' }
    # Caller checked the exact executable path; never stop unrelated processes by name.
    Stop-Process -Id $entry.ProcessId -Force -ErrorAction SilentlyContinue
    if (!$process.WaitForExit(10000)) { throw 'The previous tray process is still running.' }
}

try {
    $env:BATTERY_TRAY_DEVELOPMENT = '1'
    $env:BATTERY_TRAY_DATA_DIRECTORY = $dataPath
    $running = Get-TrayProcesses
    $owned = @($running | Where-Object { Test-OwnedProcess $_ })
    if ($Action -eq 'Status') {
        if ($running.Count -eq 0) { Write-Host 'No tray process is running.' }
        else { $running | Select-Object ProcessId, ExecutablePath, CommandLine | Format-List }
        return
    }
    foreach ($entry in $owned) {
        Stop-TrayProcess $entry 'Local\battery-tray.dev.exit' $TakeOver.IsPresent
    }
    if ($Action -eq 'Stop') { Write-Host 'Development instance stopped.'; return }

    $nativeExe = Join-Path $repoPath 'native\build\mouse-tray.exe'
    if (!(Test-Path -LiteralPath $nativeExe)) {
        Push-Location -LiteralPath $repoPath
        try {
            & cmd.exe /c native\build.bat
            if ($LASTEXITCODE -ne 0) { throw 'Native reader build failed.' }
        } finally { Pop-Location }
    }
    & dotnet build $projectPath -c Debug -o $outputPath --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Development build failed.' }
    if ($Action -eq 'Build') { Write-Host "Built: $devExe"; return }
    if ($Action -eq 'Test') {
        & dotnet (Join-Path $outputPath 'battery-tray.dll') --test-protocols
        if ($LASTEXITCODE -ne 0) { throw 'Protocol self-tests failed.' }
        return
    }

    # A shared mutex prevents two instances from polling the same receivers.
    foreach ($entry in (Get-TrayProcesses | Where-Object { !(Test-OwnedProcess $_) })) {
        if ($entry.ExecutablePath -ne $installedExe) {
            throw "Another tray instance is running at $($entry.ExecutablePath). Exit that instance first."
        }
        if (!$TakeOver) { throw 'The installed app is running. Use .\dev.ps1 -TakeOver for the first switch to development.' }
        Write-Host "Stopping installed instance: $($entry.ExecutablePath)"
        Stop-TrayProcess $entry 'Local\battery-tray.exit' $true
    }

    [IO.Directory]::CreateDirectory($dataPath) | Out-Null
    $devSettings = Join-Path $dataPath 'settings.json'
    $installedSettings = Join-Path $env:LOCALAPPDATA 'battery-tray\settings.json'
    if (!(Test-Path -LiteralPath $devSettings) -and (Test-Path -LiteralPath $installedSettings)) {
        try {
            $seed = Get-Content -LiteralPath $installedSettings -Raw | ConvertFrom-Json
            $seed | Add-Member -NotePropertyName autostart -NotePropertyValue $false -Force
            $seed | Add-Member -NotePropertyName capsule_position -NotePropertyValue 1 -Force
            $seed | Add-Member -NotePropertyName capsule_placement_version -NotePropertyValue 2 -Force
            [IO.File]::WriteAllText($devSettings, ($seed | ConvertTo-Json -Depth 10), [Text.UTF8Encoding]::new($false))
        } catch { Write-Warning 'Starting with default development settings.' }
    }
    $dotnetPath = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
    # Redirecting streams uses CreateProcess instead of ShellExecute and keeps startup diagnostics.
    $started = Start-Process -FilePath $dotnetPath -ArgumentList ('"' + $devDll + '"') -WorkingDirectory $repoPath `
        -WindowStyle Hidden -RedirectStandardOutput (Join-Path $repoPath '.dev\run-output.log') `
        -RedirectStandardError (Join-Path $repoPath '.dev\run-error.log') -PassThru
    if ($started.WaitForExit(3000)) { throw "Development instance exited with code $($started.ExitCode)." }
    Write-Host "Running development PID $($started.Id): $devDll"
    Write-Host "Development data: $dataPath"
    Write-Host 'Run .\dev.ps1 again after edits to rebuild and restart; no installer is needed.'
} finally {
    $env:BATTERY_TRAY_DEVELOPMENT = $previousDevMode
    $env:BATTERY_TRAY_DATA_DIRECTORY = $previousDataPath
}
