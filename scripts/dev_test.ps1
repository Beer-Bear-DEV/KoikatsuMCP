param(
    [string]$Configuration = "Release",
    [string]$KoikatsuDir = "",
    [int]$Port = 8765,
    [int]$StartupTimeoutSec = 120,
    [switch]$EnableHotReload,
    [switch]$SkipRestart,
    [switch]$KeepRunning
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$BuildScript = Join-Path $PSScriptRoot "build.ps1"
$SmokeScript = Join-Path $PSScriptRoot "smoke_test.py"

function Resolve-KoikatsuDir {
    param([string]$ExplicitDir, [string]$Root)
    if (-not [string]::IsNullOrEmpty($ExplicitDir)) { return $ExplicitDir }
    if (-not [string]::IsNullOrEmpty($env:KOIKATSU_DIR)) { return $env:KOIKATSU_DIR }
    $userProps = Join-Path $Root "Directory.Build.props.user"
    if (Test-Path $userProps) {
        [xml]$xml = Get-Content -LiteralPath $userProps -Raw
        $node = $xml.SelectSingleNode("//KoikatsuDir")
        if ($node -and -not [string]::IsNullOrEmpty($node.InnerText.Trim())) {
            return $node.InnerText.Trim()
        }
    }
    throw "KoikatsuDir is not configured. Pass -KoikatsuDir, set `$env:KOIKATSU_DIR, or copy Directory.Build.props.user.example to Directory.Build.props.user."
}

$KoikatsuDir = Resolve-KoikatsuDir -ExplicitDir $KoikatsuDir -Root $RepoRoot
$ExePath = Join-Path $KoikatsuDir "Koikatu.exe"
$BepInExCfg = Join-Path $KoikatsuDir "BepInEx\config\BepInEx.cfg"
$McpCfg = Join-Path $KoikatsuDir "BepInEx\config\com.koikatsu.mcp.cfg"
$LogPath = Join-Path $KoikatsuDir "BepInEx\LogOutput.log"
$BaseUrl = "http://127.0.0.1:$Port"

if (-not $SkipRestart) {
    $existing = Get-Process -Name "Koikatu" -ErrorAction SilentlyContinue
    if ($existing) {
        Write-Host "[dev-test] Stopping existing Koikatu.exe (PID: $($existing.Id -join ', '))..."
        $existing | Stop-Process -Force
        Start-Sleep -Seconds 2
    }

    & $BuildScript -Configuration $Configuration -KoikatsuDir $KoikatsuDir
    if ($EnableHotReload) {
        & $BuildScript -Configuration $Configuration -KoikatsuDir $KoikatsuDir -CoreOnly
    }

    # Ensure BepInEx disk logging is enabled so LogOutput.log can be verified
    if (Test-Path $BepInExCfg) {
        $cfgText = Get-Content $BepInExCfg -Raw
        if ($cfgText -match "(?ms)\[Logging\.Disk\].*?^Enabled\s*=\s*false") {
            Write-Host "[dev-test] Enabling [Logging.Disk] Enabled = true in BepInEx.cfg..."
            $cfgText = [regex]::Replace($cfgText, "(?ms)(\[Logging\.Disk\].*?^Enabled\s*=\s*)false", '${1}true')
            Set-Content -Path $BepInExCfg -Value $cfgText -NoNewline
        }
    }

    if ($EnableHotReload -and (Test-Path $McpCfg)) {
        $mcpText = Get-Content $McpCfg -Raw
        if ($mcpText -match "(?m)^EnableHotReload\s*=\s*false") {
            Write-Host "[dev-test] Enabling [Runtime] EnableHotReload = true in com.koikatsu.mcp.cfg..."
            $mcpText = [regex]::Replace($mcpText, "(?m)^(EnableHotReload\s*=\s*)false", '${1}true')
            Set-Content -Path $McpCfg -Value $mcpText -NoNewline
        }
    }

    if (Test-Path $LogPath) {
        Remove-Item $LogPath -Force -ErrorAction SilentlyContinue
    }

    Write-Host "[dev-test] Launching $ExePath ..."
    Start-Process -FilePath $ExePath -WorkingDirectory $KoikatsuDir
} else {
    Write-Host "[dev-test] SkipRestart requested: deploying Core and triggering hot-reload (requires [Runtime] EnableHotReload = true)..."
    & $BuildScript -Configuration $Configuration -KoikatsuDir $KoikatsuDir -CoreOnly
    try {
        Invoke-RestMethod -Method Post -Uri "$BaseUrl/admin/reload" -TimeoutSec 15 | Out-Null
    } catch {
        if ($_.Exception.Response -and [int]$_.Exception.Response.StatusCode -eq 403) {
            throw "SkipRestart hot-reload was rejected (HTTP 403). Set [Runtime] EnableHotReload = true in com.koikatsu.mcp.cfg and restart Koikatsu first."
        }
        throw
    }
}

Write-Host "[dev-test] Waiting for MCP server health at $BaseUrl/health (timeout ${StartupTimeoutSec}s)..."
$deadline = (Get-Date).AddSeconds($StartupTimeoutSec)
$ready = $false
while ((Get-Date) -lt $deadline) {
    try {
        $h = Invoke-RestMethod -Method Get -Uri "$BaseUrl/health" -TimeoutSec 3
        if ($h.ok) {
            Write-Host "[dev-test] Server UP! plugin=$($h.pluginVersion) core=$($h.coreVersion) tools=$($h.toolCount) scene=$($h.activeScene) inTitle=$($h.inTitleScene) insideMaker=$($h.insideMaker)"
            $ready = $true
            break
        }
    } catch {
        Start-Sleep -Seconds 2
    }
}

if (-not $ready) {
    throw "Timed out waiting for KoikatsuMCP health endpoint at $BaseUrl/health"
}

Write-Host "[dev-test] Running Python E2E smoke test suite..."
$smokeArgs = @($SmokeScript, "--url", $BaseUrl, "--koikatsu-dir", $KoikatsuDir)
if ($EnableHotReload -or $SkipRestart) {
    $smokeArgs += "--expect-hot-reload"
}
python @smokeArgs
$smokeExit = $LASTEXITCODE

if (Test-Path $LogPath) {
    Write-Host "[dev-test] Auditing BepInEx\LogOutput.log for KoikatsuMCP load & errors..."
    $mcpLines = Select-String -Path $LogPath -Pattern "KoikatsuMCP|com\.koikatsu\.mcp" | ForEach-Object { $_.Line }
    $mcpErrors = $mcpLines | Where-Object { $_ -match "\[Error\s*:|Exception|Failed" }
    Write-Host "--- KoikatsuMCP LogOutput.log excerpt ($($mcpLines.Count) lines) ---"
    $mcpLines | Select-Object -First 20 | ForEach-Object { Write-Host "  $_" }
    if ($mcpErrors.Count -gt 0) {
        Write-Host "--- DETECTED ERRORS IN LOG ---"
        $mcpErrors | ForEach-Object { Write-Host "  $_" }
        throw "Found $($mcpErrors.Count) KoikatsuMCP error(s) in BepInEx\LogOutput.log"
    }
    Write-Host "[dev-test] LogOutput.log audit PASSED (0 KoikatsuMCP errors)."
} else {
    Write-Warning "BepInEx\LogOutput.log not found at $LogPath"
}

if ($smokeExit -ne 0) {
    throw "Smoke tests failed with exit code $smokeExit"
}

if (-not $KeepRunning -and -not $SkipRestart) {
    Write-Host "[dev-test] Test complete. Leaving Koikatu.exe running if -KeepRunning was set; stopping now..."
    Get-Process -Name "Koikatu" -ErrorAction SilentlyContinue | Stop-Process -Force
}

Write-Host "[dev-test] ALL CHECKS PASSED!"
