$script:failureExitCode = 1
$script:noCommandMessage = 'Use-IntegrationRedis.ps1 was given no command to run'
$script:hostWithoutPortMessage = 'RedisHost is set in the environment without RedisPort'
$script:wslExecutable = 'wsl.exe'
$script:wslKeepAliveArguments = '--exec sleep infinity'
$script:hiddenWindowStyle = 'Hidden'
$script:developmentSettingsPath = 'Manuals\appsettings.Development.json'
$script:redisWaitSeconds = 60
$script:connectAttemptMilliseconds = 1000
$script:retryPauseSeconds = 1
$script:wslExitedFormat = 'WSL could not be started (wsl.exe exit {0}), and the integration tier needs its Redis'
$script:environmentRedisSilentFormat = 'nothing accepted a connection on {0}:{1} (RedisHost from the environment) within {2} seconds'
$script:wslRedisSilentFormat = 'WSL is running but nothing accepted a connection on {0}:{1} within {2} seconds'
$script:commandNameIndex = 0
$script:commandArgumentsSkip = 1

[string[]]$Command = @($args)
if (-not $Command.Count) {
    Write-Host $script:noCommandMessage
    exit $script:failureExitCode
}
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$fromEnvironment = -not [string]::IsNullOrWhiteSpace($env:RedisHost)
if ($fromEnvironment -and [string]::IsNullOrWhiteSpace($env:RedisPort)) {
    Write-Host $script:hostWithoutPortMessage
    exit $script:failureExitCode
}
$session = $null
if (-not $fromEnvironment) {
    $sessionStart = [Diagnostics.ProcessStartInfo]::new($script:wslExecutable, $script:wslKeepAliveArguments)
    $sessionStart.UseShellExecute = $true
    $sessionStart.WindowStyle = $script:hiddenWindowStyle
    $session = [Diagnostics.Process]::Start($sessionStart)
}
try {
    $settings = Get-Content -Raw (Join-Path $repo $script:developmentSettingsPath) | ConvertFrom-Json
    $redisHost = if ($fromEnvironment) { $env:RedisHost } else { $settings.RedisHost }
    $redisPort = if ($fromEnvironment) { $env:RedisPort } else { $settings.RedisPort }
    $available = $false
    $deadline = [DateTimeOffset]::UtcNow.AddSeconds($script:redisWaitSeconds)
    while (-not $available -and -not ($session -and $session.HasExited) -and [DateTimeOffset]::UtcNow -lt $deadline) {
        $client = [Net.Sockets.TcpClient]::new()
        try { $available = $client.ConnectAsync($redisHost, [int]$redisPort).Wait($script:connectAttemptMilliseconds) }
        catch [AggregateException] { Start-Sleep -Seconds $script:retryPauseSeconds }
        finally { $client.Dispose() }
    }
    if (-not $available) {
        if ($session -and $session.HasExited) { Write-Host ($script:wslExitedFormat -f $session.ExitCode) }
        elseif ($fromEnvironment) { Write-Host ($script:environmentRedisSilentFormat -f $redisHost, $redisPort, $script:redisWaitSeconds) }
        else { Write-Host ($script:wslRedisSilentFormat -f $redisHost, $redisPort, $script:redisWaitSeconds) }
        exit $script:failureExitCode
    }
    Set-Location -LiteralPath $repo
    $global:LASTEXITCODE = $null
    & $Command[$script:commandNameIndex] @($Command | Select-Object -Skip $script:commandArgumentsSkip)
    $commandExit = $global:LASTEXITCODE
}
finally {
    if ($session) {
        if (-not $session.HasExited) { $session.Kill($true) }
        $session.Dispose()
    }
}
if ($null -eq $commandExit) { exit $script:failureExitCode }
exit $commandExit
