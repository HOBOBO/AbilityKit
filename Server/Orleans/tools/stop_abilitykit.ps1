param(
    [string[]]$Profile,
    [string]$ProfileConfig = (Join-Path $PSScriptRoot 'abilitykit_launch_profiles.json'),
    [switch]$ListProfiles,
    [switch]$All,
    [int]$GatewayPort,
    [int]$SiloPort,
    [int]$SiloGatewayPort,
    [int]$TcpPort,
    [int]$GraceSeconds = 2,
    [ValidateSet('Status', 'Stop')]
    [string]$EditorAction
)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'abilitykit_process_utils.ps1')

function Get-ProfileValue($profile, [string]$name, $fallback) {
    if ($profile.PSObject.Properties.Name -contains $name -and $null -ne $profile.$name) {
        return $profile.$name
    }

    return $fallback
}

function Get-ProfileSilos($profileData, [int]$effectiveSiloPort, [int]$effectiveSiloGatewayPort) {
    if ($profileData.PSObject.Properties.Name -contains 'silos' -and $null -ne $profileData.silos) {
        return @($profileData.silos)
    }

    return @(
        [pscustomobject]@{
            role = Get-ProfileValue $profileData 'role' 'Shared'
            siloPort = $effectiveSiloPort
            siloGatewayPort = $effectiveSiloGatewayPort
        }
    )
}

function Get-StopTarget($profileName, $profileData) {
    $effectiveGatewayPort = if ($PSBoundParameters.ContainsKey('GatewayPort')) { $GatewayPort } else { Get-ProfileValue $profileData 'gatewayPort' 5001 }
    $effectiveSiloPort = if ($PSBoundParameters.ContainsKey('SiloPort')) { $SiloPort } else { Get-ProfileValue $profileData 'siloPort' 11111 }
    $effectiveSiloGatewayPort = if ($PSBoundParameters.ContainsKey('SiloGatewayPort')) { $SiloGatewayPort } else { Get-ProfileValue $profileData 'siloGatewayPort' 30000 }
    $effectiveTcpPort = if ($PSBoundParameters.ContainsKey('TcpPort')) { $TcpPort } else { Get-ProfileValue $profileData 'tcpPort' 4000 }
    $profileSilos = Get-ProfileSilos $profileData $effectiveSiloPort $effectiveSiloGatewayPort
    $siloPorts = @($profileSilos | ForEach-Object { @([int]$_.siloPort, [int]$_.siloGatewayPort) })

    [pscustomobject]@{
        ProfileName = $profileName
        InstanceName = Get-ProfileValue $profileData 'instanceName' $profileName
        GatewayPort = $effectiveGatewayPort
        SiloPort = $effectiveSiloPort
        SiloGatewayPort = $effectiveSiloGatewayPort
        TcpPort = $effectiveTcpPort
        Roles = @($profileSilos | ForEach-Object { $_.role })
        Ports = @(@($effectiveGatewayPort, $effectiveTcpPort) + $siloPorts | Sort-Object -Unique)
    }
}

function Get-EditorOwnedProcessTree($processes, $wrapper, [string]$project, [string]$appName) {
    $dotnet = @($processes | Where-Object {
        $_.ParentProcessId -eq $wrapper.ProcessId -and $_.CreationDate -ge $wrapper.CreationDate -and
        $_.Name -ieq 'dotnet.exe' -and $_.CommandLine -match ([regex]::Escape($project))
    })
    $projectDirectory = (Split-Path -Parent $project) + '\bin\'
    foreach ($cli in $dotnet) {
        $processes | Where-Object {
            $_.ParentProcessId -eq $cli.ProcessId -and $_.CreationDate -ge $cli.CreationDate -and
            $_.Name -ieq $appName -and $_.ExecutablePath -and
            $_.ExecutablePath.StartsWith($projectDirectory, [StringComparison]::OrdinalIgnoreCase)
        }
        $cli
    }
    $wrapper
}

function Invoke-EditorServerAction([string]$action, $target) {
    $root = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).ProviderPath
    $logs = Join-Path $root 'local\Logs\moba-local-server'
    $processes = @(Get-CimInstance Win32_Process)
    $owned = @()
    $ownedRuns = @()
    foreach ($role in @('Gateway', 'Host')) {
        $app = "AbilityKit.Orleans.$role"
        $project = Join-Path $root "Server\Orleans\src\$app\$app.csproj"
        $leaf = if ($role -eq 'Gateway') { 'gateway\.log' } else { 'host-[^\\"\s]+-\d+\.log' }
        $logPattern = 'Tee-Object -FilePath "(' + [regex]::Escape($logs) + '\\\d{8}-\d{6}-[a-f0-9]{8})\\dev\\' + $leaf + '"'
        $launchPattern = 'dotnet run --project "' + [regex]::Escape($project) + '"'
        foreach ($wrapper in $processes) {
            if ($wrapper.Name -ine 'powershell.exe' -or $wrapper.CommandLine -notmatch $launchPattern -or
                $wrapper.CommandLine -notmatch $logPattern) { continue }
            $run = $Matches[1]
            if (-not (Test-Path -LiteralPath $run -PathType Container)) { continue }
            $ownedRuns += $run
            $owned += @(Get-EditorOwnedProcessTree $processes $wrapper $project "$app.exe")
        }
    }

    if ($action -eq 'Stop') {
        foreach ($entry in $owned) {
            if (-not $entry.ExecutablePath -or -not $entry.CommandLine -or -not $entry.CreationDate) {
                throw "Could not determine the identity of editor process $($entry.ProcessId)."
            }
            $identity = [pscustomobject]@{
                processId = $entry.ProcessId
                creationTimeUtc = ([DateTime]$entry.CreationDate).ToUniversalTime().ToString('O')
                executablePath = $entry.ExecutablePath
                commandLine = $entry.CommandLine
            }
            $result = Stop-AbilityKitOwnedProcess -ExpectedIdentity $identity -Role $entry.Name
            if ($result.status -notin @('terminated', 'already-exited')) {
                throw "Could not stop editor process $($entry.ProcessId): $($result.status)."
            }
        }
    }

    $listeners = @(Get-NetTCPConnection -State Listen | Where-Object { $_.LocalPort -in $target.Ports })
    $ownedPids = @($owned | ForEach-Object { $_.ProcessId })
    $ownedPorts = @($listeners | Where-Object { $action -eq 'Status' -and $_.OwningProcess -in $ownedPids } |
        ForEach-Object { $_.LocalPort } | Sort-Object -Unique)
    $otherPorts = @($listeners | Where-Object { $action -eq 'Stop' -or $_.OwningProcess -notin $ownedPids } |
        ForEach-Object { $_.LocalPort } | Sort-Object -Unique)
    $ready = $false
    if ($ownedPorts -contains $target.GatewayPort -and $ownedPorts -contains $target.TcpPort -and
        $ownedPorts -contains $target.SiloGatewayPort) {
        $ready = Wait-AbilityKitHttpEndpoint -Uri "http://127.0.0.1:$($target.GatewayPort)/health/ready" -TimeoutSeconds 2
    }
    [pscustomobject]@{
        state = if ($action -eq 'Stop' -or $owned.Count -eq 0) { 'Stopped' } elseif ($ready) { 'Ready' } else { 'NotReady' }
        stopped = if ($action -eq 'Stop') { $owned.Count } else { 0 }
        tcpPort = $target.TcpPort
        httpPort = $target.GatewayPort
        ownedPorts = $ownedPorts -join ', '
        otherPorts = $otherPorts -join ', '
        run = [string]($ownedRuns | Sort-Object -Descending | Select-Object -First 1)
    } | ConvertTo-Json -Compress
}

if (-not (Test-Path $ProfileConfig)) {
    throw "Launch profile config was not found: $ProfileConfig"
}

$config = Get-Content $ProfileConfig -Raw | ConvertFrom-Json
$profileNames = @($config.profiles.PSObject.Properties.Name)

if ($EditorAction) {
    Invoke-EditorServerAction $EditorAction (Get-StopTarget 'dev' $config.profiles.dev)
    return
}

if ($ListProfiles) {
    Write-Host 'Available AbilityKit stop profiles:' -ForegroundColor Cyan
    foreach ($profileName in $profileNames) {
        $profileData = $config.profiles.$profileName
        $target = Get-StopTarget $profileName $profileData
        Write-Host "  $profileName" -ForegroundColor Green
        Write-Host "    $($profileData.description)" -ForegroundColor Gray
        Write-Host "    HTTP: $($target.GatewayPort), TCP: $($target.TcpPort), Silo: $($target.SiloPort), Orleans Gateway: $($target.SiloGatewayPort), Roles: $($target.Roles -join ', ')" -ForegroundColor Gray
    }

    return
}

if ($All) {
    $Profile = $profileNames
}
elseif (-not $Profile -or $Profile.Count -eq 0) {
    $Profile = @($config.defaultProfile)
}

$targets = foreach ($profileName in $Profile) {
    if ($profileNames -notcontains $profileName) {
        throw "Unknown launch profile '$profileName'. Use -ListProfiles to see available profiles."
    }

    Get-StopTarget $profileName $config.profiles.$profileName
}

$ports = @($targets | ForEach-Object { $_.Ports } | Sort-Object -Unique)
$commandPatterns = @(
    'AbilityKit.Orleans.Host.csproj',
    'AbilityKit.Orleans.Gateway.csproj'
)

Write-Host "Stopping AbilityKit profile(s): $($targets.ProfileName -join ', ')" -ForegroundColor Cyan
foreach ($target in $targets) {
    Write-Host "  $($target.ProfileName): HTTP $($target.GatewayPort), TCP $($target.TcpPort), Silo $($target.SiloPort), Orleans Gateway $($target.SiloGatewayPort), Roles $($target.Roles -join ', ')" -ForegroundColor Gray
}

Stop-AbilityKitServices -Ports $ports -CommandPatterns $commandPatterns -GraceSeconds $GraceSeconds

Write-Host 'AbilityKit local environment stopped.' -ForegroundColor Green
