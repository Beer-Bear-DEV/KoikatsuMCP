param(
    [string]$Configuration = "Release",
    [string]$KoikatsuDir = "",
    [switch]$CoreOnly
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot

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
$SlnPath = Join-Path $RepoRoot "KoikatsuMCP.sln"
$CoreProj = Join-Path $RepoRoot "src\KoikatsuMCP.Core\KoikatsuMCP.Core.csproj"

$PluginsRoot = Join-Path $KoikatsuDir "BepInEx\plugins"
$PluginTargetDir = Join-Path $PluginsRoot "KoikatsuMCP"
$BlenderToolsTargetDir = Join-Path $PluginTargetDir "blender_tools"
$ScriptsDir = Join-Path $KoikatsuDir "BepInEx\scripts"

if (-not (Test-Path $PluginsRoot)) { throw "BepInEx plugins directory not found: $PluginsRoot" }

$coreDll = Join-Path $RepoRoot "src\KoikatsuMCP.Core\bin\$Configuration\KoikatsuMCP.Core.dll"

if ($CoreOnly) {
    Write-Host "[build] Building KoikatsuMCP.Core ($Configuration)..."
    dotnet build $CoreProj -c $Configuration -p:KoikatsuDir="$KoikatsuDir" --nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }

    if (-not (Test-Path $ScriptsDir)) { New-Item -ItemType Directory -Force -Path $ScriptsDir | Out-Null }
    Copy-Item $coreDll (Join-Path $ScriptsDir "KoikatsuMCP.Core.dll") -Force
    Write-Host "[deploy] Deployed KoikatsuMCP.Core.dll -> $ScriptsDir (developer hot-reload target; requires [Runtime] EnableHotReload = true)"

    if (Test-Path $PluginTargetDir) {
        Copy-Item $coreDll (Join-Path $PluginTargetDir "KoikatsuMCP.Core.dll") -Force
        Write-Host "[deploy] Synced KoikatsuMCP.Core.dll -> $PluginTargetDir"
    }
} else {
    Write-Host "[build] Building KoikatsuMCP solution ($Configuration)..."
    dotnet build $SlnPath -c $Configuration -p:KoikatsuDir="$KoikatsuDir" --nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }

    New-Item -ItemType Directory -Force -Path $PluginTargetDir | Out-Null
    New-Item -ItemType Directory -Force -Path $BlenderToolsTargetDir | Out-Null

    $contractsDll = Join-Path $RepoRoot "src\KoikatsuMCP.Contracts\bin\$Configuration\KoikatsuMCP.Contracts.dll"
    $loaderDll = Join-Path $RepoRoot "src\KoikatsuMCP.Loader\bin\$Configuration\KoikatsuMCP.dll"

    Copy-Item $contractsDll (Join-Path $PluginTargetDir "KoikatsuMCP.Contracts.dll") -Force
    Copy-Item $loaderDll (Join-Path $PluginTargetDir "KoikatsuMCP.dll") -Force
    Copy-Item $coreDll (Join-Path $PluginTargetDir "KoikatsuMCP.Core.dll") -Force

    $blenderFiles = @("import_kk_reference.py", "export_kk_part.py", "zipmod_builder.py", "head_zipmod_builder.py", "requirements.txt")
    foreach ($bf in $blenderFiles) {
        $srcFile = Join-Path (Join-Path $RepoRoot "blender_tools") $bf
        if (Test-Path $srcFile) {
            Copy-Item $srcFile (Join-Path $BlenderToolsTargetDir $bf) -Force
        }
    }

    Write-Host "[deploy] Deployed 3 DLLs + blender_tools -> $PluginTargetDir"
}
