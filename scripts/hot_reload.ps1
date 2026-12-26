param(
    [string]$Configuration = "Release",
    [string]$KoikatsuDir = "",
    [string]$HostUrl = "http://127.0.0.1:8765"
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$BuildScript = Join-Path $PSScriptRoot "build.ps1"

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

& $BuildScript -Configuration $Configuration -KoikatsuDir $KoikatsuDir -CoreOnly

Write-Host "[hot-reload] Triggering POST $HostUrl/admin/reload (requires [Runtime] EnableHotReload = true in com.koikatsu.mcp.cfg)..."
try {
    $resp = Invoke-RestMethod -Method Post -Uri "$HostUrl/admin/reload" -TimeoutSec 15
} catch {
    if ($_.Exception.Response -and [int]$_.Exception.Response.StatusCode -eq 403) {
        throw "Hot reload was rejected (HTTP 403). Enable developer hot-reload in BepInEx\config\com.koikatsu.mcp.cfg by setting [Runtime] EnableHotReload = true and restarting Koikatsu."
    }
    throw
}

Write-Host "[hot-reload] Result: $($resp | ConvertTo-Json -Compress)"
if (-not $resp.ok) {
    throw "Hot reload failed: $($resp.message)"
}

$health = Invoke-RestMethod -Method Get -Uri "$HostUrl/health" -TimeoutSec 10
Write-Host "[hot-reload] Health OK: coreVersion=$($health.coreVersion), generation=$($health.coreLoadCount), tools=$($health.toolCount), insideMaker=$($health.insideMaker)"
