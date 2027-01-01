# RFPlanner UI Design Token, WCAG AA & Modularity Static Gate (PowerShell 5.1+)
# Checks:
#   1. Zero FontSize < 12 in XAML (and < 10 in C# canvas/helpers)
#   2. Zero static Brush FindResource/TryFindResource/Resources[...] calls in C# (breaks live Light/Dark switching)
#   3. Zero hardcoded hex colors outside Theme/*Palette.xaml
#   4. Zero hardcoded large negative Popup HorizontalOffset literals in XAML
#   5. Every C# source file in RFPlanner.App & RFPlanner.Core strictly < 1000 lines
#   6. Zero non-*TextBrush semantic foregrounds in XAML or C# (enforces Light-mode WCAG AA >= 4.5:1)
#   7. 100% key-for-key parity between LightPrecisionPalette.xaml and DarkPrecisionPalette.xaml
#   8. Release Version Parity (RFPlanner.App.csproj <-> tools/package-release.ps1)
#   9. Zero DropShadowEffect in Views XAML (preserves ClearType text sharpness)
#  10. CornerRadius discipline in Views XAML (no stray 5/7/9/10 literals; use 0/4/6/8 or Radius* tokens)

param(
    [string]$RepoRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'
$appDir  = Join-Path $RepoRoot 'csharp\RFPlanner.App'
$coreDir = Join-Path $RepoRoot 'csharp\RFPlanner.Core'

$failures = New-Object System.Collections.Generic.List[string]

function Add-Matches([string]$Category, $Matches) {
    foreach ($m in $Matches) {
        $rel = $m.Path.Replace($RepoRoot + '\', '')
        $failures.Add("[$Category] ${rel}:$($m.LineNumber) -> $($m.Line.Trim())")
    }
}

$xamlFiles = Get-ChildItem $appDir -Recurse -Filter '*.xaml' | Where-Object { $_.FullName -notmatch '\\(obj|bin)\\' }
$appCsFiles = Get-ChildItem $appDir -Recurse -Filter '*.cs' | Where-Object { $_.FullName -notmatch '\\(obj|bin)\\' }
$coreCsFiles = Get-ChildItem $coreDir -Recurse -Filter '*.cs' | Where-Object { $_.FullName -notmatch '\\(obj|bin)\\' }

# 1a. XAML FontSize < 12 (attributes and Style Setters)
$xamlSmallFont = $xamlFiles | Select-String -Pattern 'FontSize="(?:[0-9]|1[01])(\.[0-9]+)?"|Property="FontSize"[^>]*Value="(?:[0-9]|1[01])(\.[0-9]+)?"|Value="(?:[0-9]|1[01])(\.[0-9]+)?"[^>]*Property="FontSize"'
Add-Matches 'XAML-FontSize<12' $xamlSmallFont

# 1b. C# FontSize < 10, MakeText(..., < 10), or DrawCentered/DrawLeft(..., < 10)
$csSmallFont = $appCsFiles | Select-String -Pattern 'FontSize\s*=\s*[0-9](\.[0-9]+)?\b'
Add-Matches 'CS-FontSize<10' $csSmallFont
$makeTextRx = [regex]'MakeText\s*\([^;]{0,220}?,\s*([0-9](?:\.[0-9]+)?)\s*[,)]'
$drawTextHelperRx = [regex]'(?:DrawCentered|DrawLeft)\s*\([^;]{0,200}?,\s*[^,;]+,\s*[^,;]+,\s*([0-9](?:\.[0-9]+)?)\s*,'
foreach ($f in $appCsFiles) {
    $raw = Get-Content -LiteralPath $f.FullName -Raw
    foreach ($m in $makeTextRx.Matches($raw)) {
        $val = [double]$m.Groups[1].Value
        if ($val -lt 10.0) {
            $lineNo = ($raw.Substring(0, $m.Index) -split "`n").Count
            $rel = $f.FullName.Replace($RepoRoot + '\', '')
            $failures.Add("[CS-MakeText<10] ${rel}:$lineNo -> size=$val")
        }
    }
    foreach ($m in $drawTextHelperRx.Matches($raw)) {
        $val = [double]$m.Groups[1].Value
        if ($val -lt 10.0) {
            $lineNo = ($raw.Substring(0, $m.Index) -split "`n").Count
            $rel = $f.FullName.Replace($RepoRoot + '\', '')
            $failures.Add("[CS-DrawText<10] ${rel}:$lineNo -> size=$val")
        }
    }
}

# 2. Static Brush FindResource / TryFindResource / Resources[...] lookups
$staticBrushFind = $appCsFiles | Select-String -Pattern '\((SolidColor)?Brush\)\s*(?:Application\.Current\.)?(?:Try)?FindResource\(|(?:Try)?FindResource\([^)]+\)\s+as\s+(?:SolidColor)?Brush|\((SolidColor)?Brush\)\s*(?:Application\.Current\.)?Resources\['
Add-Matches 'Static-Brush-FindResource' $staticBrushFind

# 3. Hardcoded hex colors outside Palette files
$nonPaletteXaml = $xamlFiles | Where-Object { $_.Name -notlike '*Palette.xaml' }
$hardcodedHex = $nonPaletteXaml | Select-String -Pattern '"#[0-9A-Fa-f]{6,8}"'
Add-Matches 'Hardcoded-HexColor-XAML' $hardcodedHex

# 4. Hardcoded large negative Popup HorizontalOffset literals
$hardcodedPopupOffset = $nonPaletteXaml | Select-String -Pattern 'HorizontalOffset="-[1-9][0-9]{2,}"'
Add-Matches 'Hardcoded-PopupOffset' $hardcodedPopupOffset

# 5. Modularity: Every .cs file strictly < 1000 lines
$allCs = @($appCsFiles) + @($coreCsFiles)
$maxLines = 0
$maxFile = ''
foreach ($f in $allCs) {
    $lineCount = (Get-Content -LiteralPath $f.FullName).Count
    if ($lineCount -gt $maxLines) {
        $maxLines = $lineCount
        $maxFile = $f.FullName.Replace($RepoRoot + '\', '')
    }
    if ($lineCount -ge 1000) {
        $rel = $f.FullName.Replace($RepoRoot + '\', '')
        $failures.Add("[File>=1000-Lines] $rel has $lineCount lines (limit < 1000)")
    }
}

# 6. WCAG AA Semantic Text Foregrounds (*TextBrush instead of raw *Brush, statement-scoped)
$xamlBadTextFg = $nonPaletteXaml | Select-String -Pattern 'Foreground="\{(Dynamic|Static)Resource (Warning|Success|Danger|Accent)Brush\}"|<Setter[^>]*Property="Foreground"[^>]*Value="\{(Dynamic|Static)Resource (Warning|Success|Danger|Accent)Brush\}"|<Setter[^>]*Value="\{(Dynamic|Static)Resource (Warning|Success|Danger|Accent)Brush\}"[^>]*Property="Foreground"'
Add-Matches 'XAML-NonTextBrush-Foreground' $xamlBadTextFg
$csBadTextFg = $appCsFiles | Select-String -Pattern 'ForegroundResourceKey\s*=\s*"(Warning|Success|Danger|Accent)Brush"'
Add-Matches 'CS-NonTextBrush-Foreground' $csBadTextFg
$csFgRefRx = [regex]'ForegroundProperty\s*,[^;]{0,180}?"(Warning|Success|Danger|Accent)Brush"'
foreach ($f in $appCsFiles) {
    $raw = Get-Content -LiteralPath $f.FullName -Raw
    foreach ($m in $csFgRefRx.Matches($raw)) {
        $lineNo = ($raw.Substring(0, $m.Index) -split "`n").Count
        $rel = $f.FullName.Replace($RepoRoot + '\', '')
        $failures.Add("[CS-NonTextBrush-Foreground] ${rel}:$lineNo -> $($m.Groups[1].Value)Brush")
    }
}

# 7. Light <-> Dark Palette Key Parity
$lightPal = Join-Path $appDir 'Theme\LightPrecisionPalette.xaml'
$darkPal  = Join-Path $appDir 'Theme\DarkPrecisionPalette.xaml'
if ((Test-Path $lightPal) -and (Test-Path $darkPal)) {
    $keyRx = [regex]'x:Key="([^"]+)"'
    $lKeys = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
    $dKeys = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
    foreach ($m in $keyRx.Matches((Get-Content -LiteralPath $lightPal -Raw))) { [void]$lKeys.Add($m.Groups[1].Value) }
    foreach ($m in $keyRx.Matches((Get-Content -LiteralPath $darkPal -Raw))) { [void]$dKeys.Add($m.Groups[1].Value) }
    foreach ($k in $lKeys) { if (-not $dKeys.Contains($k)) { $failures.Add("[Palette-Parity] Key '$k' missing from DarkPrecisionPalette.xaml") } }
    foreach ($k in $dKeys) { if (-not $lKeys.Contains($k)) { $failures.Add("[Palette-Parity] Key '$k' missing from LightPrecisionPalette.xaml") } }
}

# 8. Release Version Parity (RFPlanner.App.csproj <-> tools/package-release.ps1)
$appCsproj = Join-Path $appDir 'RFPlanner.App.csproj'
$packager  = Join-Path $RepoRoot 'tools\package-release.ps1'
if ((Test-Path $appCsproj) -and (Test-Path $packager)) {
    $csprojRaw = Get-Content -LiteralPath $appCsproj -Raw
    $pkgRaw    = Get-Content -LiteralPath $packager -Raw
    $vCsproj   = [regex]::Match($csprojRaw, '<Version>([^<]+)</Version>').Groups[1].Value.Trim()
    $vPkg      = [regex]::Match($pkgRaw, '\[string\]\$Version\s*=\s*''([^'']+)''').Groups[1].Value.Trim()
    if (-not $vCsproj -or -not $vPkg -or $vCsproj -ne $vPkg) {
        $failures.Add("[Version-Parity] RFPlanner.App.csproj ($vCsproj) != tools/package-release.ps1 ($vPkg)")
    }
}

# 9. Zero DropShadowEffect in Workspace Views XAML (protects ClearType rendering on text subtrees)
$viewXamlFiles = $xamlFiles | Where-Object { $_.FullName -match '\\Views\\' -and $_.Name -notlike '*Dialog.xaml' }
$viewShadows = $viewXamlFiles | Select-String -Pattern '<DropShadowEffect\b'
Add-Matches 'XAML-DropShadow-In-View' $viewShadows

# 10. CornerRadius ladder discipline in Views XAML (use 0/4/6/8 or Radius* tokens; disallow stray 5/7/9/10)
$strayRadius = $viewXamlFiles | Select-String -Pattern 'CornerRadius="(?:3\.5|4\.5|5|7|9|10)"'
Add-Matches 'XAML-Stray-CornerRadius' $strayRadius

Write-Host "=== RFPlanner Static UI, WCAG AA & Modularity Gate ==="
Write-Host "Scanned: $($xamlFiles.Count) XAML files, $($allCs.Count) C# files (largest: $maxFile = $maxLines lines)"

if ($failures.Count -gt 0) {
    Write-Host "FAILED with $($failures.Count) violation(s):" -ForegroundColor Red
    foreach ($msg in $failures) {
        Write-Host "  - $msg" -ForegroundColor Red
    }
    exit 1
}

Write-Host "PASS: 0 violations across all 10 static gates." -ForegroundColor Green
exit 0
