param(
    [string]$Configuration = "Release",
    [string]$KoikatsuDir = "",
    [string]$Version = ""
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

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

function Resolve-PackageVersion {
    param([string]$ExplicitVersion, [string]$Root)
    if (-not [string]::IsNullOrEmpty($ExplicitVersion)) { return $ExplicitVersion.Trim().TrimStart('v') }
    $propsPath = Join-Path $Root "Directory.Build.props"
    [xml]$xml = Get-Content -LiteralPath $propsPath -Raw
    $node = $xml.SelectSingleNode("//Version")
    if ($node -and -not [string]::IsNullOrEmpty($node.InnerText.Trim())) {
        return $node.InnerText.Trim()
    }
    return "2.0.0"
}

function New-VerifiedZip {
    param(
        [string]$Label,
        [string]$ZipPath,
        [System.Collections.Specialized.OrderedDictionary]$EntriesMap,
        [string[]]$ForbiddenPatterns,
        [string]$RequiredPrefix = ""
    )

    foreach ($kv in $EntriesMap.GetEnumerator()) {
        if (-not (Test-Path -LiteralPath $kv.Value)) {
            throw "[$Label] Required release file is missing: $($kv.Value) (for ZIP entry '$($kv.Key)')"
        }
    }

    if (Test-Path -LiteralPath $ZipPath) {
        Remove-Item -LiteralPath $ZipPath -Force
    }

    $zip = [System.IO.Compression.ZipFile]::Open($ZipPath, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($kv in $EntriesMap.GetEnumerator()) {
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $zip,
                $kv.Value,
                $kv.Key,
                [System.IO.Compression.CompressionLevel]::Optimal
            ) | Out-Null
        }
    } finally {
        $zip.Dispose()
    }

    $verifyZip = [System.IO.Compression.ZipFile]::OpenRead($ZipPath)
    try {
        $actualNames = @{}
        Write-Host "[pack-release] [$Label] Archive contents ($ZipPath):"
        foreach ($entry in $verifyZip.Entries) {
            $actualNames[$entry.FullName] = $entry.Length
            Write-Host ("  {0,-68} {1,8} B" -f $entry.FullName, $entry.Length)

            if (-not [string]::IsNullOrEmpty($RequiredPrefix) -and -not $entry.FullName.StartsWith($RequiredPrefix, [System.StringComparison]::Ordinal)) {
                throw "[$Label] Entry '$($entry.FullName)' violates required top-level prefix '$RequiredPrefix'"
            }
            foreach ($pat in $ForbiddenPatterns) {
                if ($entry.FullName -match $pat) {
                    throw "[$Label] Forbidden entry detected: '$($entry.FullName)' matched '$pat'"
                }
            }
        }

        $missing = @()
        foreach ($reqKey in $EntriesMap.Keys) {
            if (-not $actualNames.ContainsKey($reqKey) -or $actualNames[$reqKey] -le 0) {
                $missing += $reqKey
            }
        }
        if ($missing.Count -gt 0) {
            throw "[$Label] Missing or empty required ZIP entries: $($missing -join ', ')"
        }
        if ($verifyZip.Entries.Count -ne $EntriesMap.Count) {
            throw "[$Label] Unexpected entry count: got $($verifyZip.Entries.Count), expected $($EntriesMap.Count)"
        }
    } finally {
        $verifyZip.Dispose()
    }

    $zipSize = (Get-Item -LiteralPath $ZipPath).Length
    Write-Host "[pack-release] [$Label] VERIFICATION PASSED: $($EntriesMap.Count)/$($EntriesMap.Count) required entries present, 0 forbidden entries, total size $zipSize bytes."
}

$KoikatsuDir = Resolve-KoikatsuDir -ExplicitDir $KoikatsuDir -Root $RepoRoot
$Version = Resolve-PackageVersion -ExplicitVersion $Version -Root $RepoRoot

$SlnPath = Join-Path $RepoRoot "KoikatsuMCP.sln"
Write-Host "[pack-release] Building KoikatsuMCP.sln ($Configuration, --no-incremental)..."
dotnet build $SlnPath -c $Configuration --no-incremental --nologo -p:KoikatsuDir="$KoikatsuDir"
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build failed with exit code $LASTEXITCODE"
}

$distDir = Join-Path $RepoRoot "dist"
New-Item -ItemType Directory -Force -Path $distDir | Out-Null

# 1. Game plugin release ZIP (strictly BepInEx/ top-level only — zero game-root clutter)
$pluginZipPath = Join-Path $distDir "KoikatsuMCP-v$Version.zip"
$pluginEntries = [ordered]@{
    "BepInEx/plugins/KoikatsuMCP/KoikatsuMCP.dll"                      = Join-Path $RepoRoot "src\KoikatsuMCP.Loader\bin\$Configuration\KoikatsuMCP.dll"
    "BepInEx/plugins/KoikatsuMCP/KoikatsuMCP.Contracts.dll"            = Join-Path $RepoRoot "src\KoikatsuMCP.Contracts\bin\$Configuration\KoikatsuMCP.Contracts.dll"
    "BepInEx/plugins/KoikatsuMCP/KoikatsuMCP.Core.dll"                 = Join-Path $RepoRoot "src\KoikatsuMCP.Core\bin\$Configuration\KoikatsuMCP.Core.dll"
    "BepInEx/plugins/KoikatsuMCP/blender_tools/import_kk_reference.py" = Join-Path $RepoRoot "blender_tools\import_kk_reference.py"
    "BepInEx/plugins/KoikatsuMCP/blender_tools/export_kk_part.py"      = Join-Path $RepoRoot "blender_tools\export_kk_part.py"
    "BepInEx/plugins/KoikatsuMCP/blender_tools/zipmod_builder.py"      = Join-Path $RepoRoot "blender_tools\zipmod_builder.py"
    "BepInEx/plugins/KoikatsuMCP/blender_tools/head_zipmod_builder.py" = Join-Path $RepoRoot "blender_tools\head_zipmod_builder.py"
    "BepInEx/plugins/KoikatsuMCP/blender_tools/requirements.txt"       = Join-Path $RepoRoot "blender_tools\requirements.txt"
}
$pluginForbidden = @(
    '(?i)\.pyc$',
    '(?i)\.pdb$',
    '(?i)__pycache__',
    '(?i)kk-mcp-dev',
    '(?i)com\.koikatsu\.mcp\.cfg$',
    '(?i)(^|/)bin/',
    '(?i)(^|/)obj/',
    '(?i)(^|/)src/',
    '(?i)Directory\.Build\.props',
    '(?i)(^|/)scripts/',
    '(?i)(^|/)skills/',
    '(?i)(^|/)README\.md$',
    '(?i)(^|/)LICENSE$'
)

New-VerifiedZip `
    -Label "plugin" `
    -ZipPath $pluginZipPath `
    -EntriesMap $pluginEntries `
    -ForbiddenPatterns $pluginForbidden `
    -RequiredPrefix "BepInEx/"

# 2. Optional AI client skills ZIP (4 user skills only, direct top-level kk-*/SKILL.md)
$skillsZipPath = Join-Path $distDir "KoikatsuMCP-skills-v$Version.zip"
$skillsEntries = [ordered]@{
    "kk-sculpt-loop/SKILL.md"  = Join-Path $RepoRoot "skills\kk-sculpt-loop\SKILL.md"
    "kk-lookdev-acc/SKILL.md"  = Join-Path $RepoRoot "skills\kk-lookdev-acc\SKILL.md"
    "kk-mesh-delta/SKILL.md"   = Join-Path $RepoRoot "skills\kk-mesh-delta\SKILL.md"
    "kk-blender-part/SKILL.md" = Join-Path $RepoRoot "skills\kk-blender-part\SKILL.md"
}
$skillsForbidden = @(
    '(?i)kk-mcp-dev',
    '(?i)\.dll$',
    '(?i)\.py$',
    '(?i)\.pyc$',
    '(?i)\.pdb$',
    '(?i)__pycache__',
    '(?i)(^|/)BepInEx/',
    '(?i)^skills/',
    '(?i)(^|/)README\.md$',
    '(?i)(^|/)LICENSE$',
    '(?i)com\.koikatsu\.mcp\.cfg$'
)

New-VerifiedZip `
    -Label "skills" `
    -ZipPath $skillsZipPath `
    -EntriesMap $skillsEntries `
    -ForbiddenPatterns $skillsForbidden

Write-Host "[pack-release] ALL RELEASE ARCHIVES BUILT & VERIFIED!"
