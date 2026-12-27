# RFPlanner Offline Release Packager (Portable + Offline GUI Setup EXE)
# Keeps 100% of temporary/cache/staging artifacts inside <RepoRoot>\dist\ (zero C: temp extraction)
# and cleanly restores caller environment variables & solution NuGet assets on exit.
param(
    [string]$Version = '1.2.2',
    [switch]$SkipPublish,
    [switch]$KeepPublish
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$repoRoot = Split-Path -Parent $PSScriptRoot
$distRoot = Join-Path $repoRoot 'dist'
$pubDir = Join-Path $distRoot '_publish_win_x64'
$installStage = Join-Path $distRoot '_install_stage'
$nugetDir = Join-Path $distRoot '_nuget_cache'
$tmpDir = Join-Path $distRoot '_tmp'
$verCs = Join-Path $tmpDir 'SetupVersion.g.cs'
$portableDir = Join-Path $distRoot "RFPlanner_Portable_v${Version}_win-x64"
$portableZip = Join-Path $distRoot "RFPlanner_Portable_v${Version}_win-x64.zip"
$payloadZip = Join-Path $distRoot '_installer_payload.zip'
$setupExe = Join-Path $distRoot "RFPlanner_Setup_v${Version}_win-x64.exe"
$iconPath = Join-Path $repoRoot 'csharp\RFPlanner.App\Assets\RFPlanner.ico'
$setupCs = Join-Path $repoRoot 'tools\RFPlannerSetup.cs'
$setupManifest = Join-Path $repoRoot 'tools\RFPlannerSetup.manifest'
$licenseFile = Join-Path $repoRoot 'LICENSE'
$noticesFile = Join-Path $repoRoot 'THIRD_PARTY_NOTICES.md'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (-not (Test-Path $csc)) { throw "Missing .NET Framework 4.8 compiler: $csc" }
if (-not (Test-Path $iconPath)) { throw "Missing app icon: $iconPath" }
if (-not (Test-Path $licenseFile)) { throw "Missing LICENSE file: $licenseFile" }
if (-not (Test-Path $noticesFile)) { throw "Missing THIRD_PARTY_NOTICES.md file: $noticesFile" }

$origTemp = $env:TEMP
$origTmp = $env:TMP
$origNuget = $env:NUGET_PACKAGES
$origNugetHttp = $env:NUGET_HTTP_CACHE_PATH
$origNugetPlugins = $env:NUGET_PLUGINS_CACHE_PATH
$didPublish = $false

try {
    New-Item -ItemType Directory -Force -Path $distRoot, $tmpDir | Out-Null
    $env:TEMP = $tmpDir
    $env:TMP = $tmpDir
    $env:NUGET_HTTP_CACHE_PATH = Join-Path $tmpDir 'nuget-http'
    $env:NUGET_PLUGINS_CACHE_PATH = Join-Path $tmpDir 'nuget-plugins'

    $asmVer = if ($Version -match '^\d+\.\d+\.\d+$') { "$Version.0" } elseif ($Version -match '^\d+\.\d+\.\d+\.\d+$') { $Version } else { '1.0.0.0' }
    $verCode = @"
using System.Reflection;
[assembly: AssemblyVersion("$asmVer")]
[assembly: AssemblyFileVersion("$asmVer")]
[assembly: AssemblyInformationalVersion("$Version")]
"@
    [System.IO.File]::WriteAllText($verCs, $verCode, (New-Object System.Text.UTF8Encoding($false)))

    if (-not $SkipPublish -or -not (Test-Path (Join-Path $pubDir 'RFPlanner.exe'))) {
        Write-Host "[1/5] Publishing self-contained win-x64 app (v$Version)..."
        New-Item -ItemType Directory -Force -Path $nugetDir | Out-Null
        if (Test-Path $pubDir) { Remove-Item -Recurse -Force $pubDir }
        $env:NUGET_PACKAGES = $nugetDir
        dotnet publish (Join-Path $repoRoot 'csharp\RFPlanner.App\RFPlanner.App.csproj') `
            -c Release -r win-x64 --self-contained true `
            "-p:Version=$Version" "-p:AssemblyVersion=$asmVer" "-p:FileVersion=$asmVer" `
            -p:DebugType=none -p:DebugSymbols=false "-p:SatelliteResourceLanguages=en%3Bzh-Hans" `
            -o $pubDir --nologo
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }
        $didPublish = $true
    }

    $readmePortableEn = @"
RFPlanner v$Version Portable Edition (Windows x64 Offline)
==========================================================

1. Launch
   Run RFPlanner.exe directly from this folder. A self-contained .NET 10
   desktop runtime is bundled — no internet access, separate .NET install,
   or administrator privileges are required.

2. Language Support
   RFPlanner automatically follows your Windows display language
   (English / Simplified Chinese) and can be switched anytime via
   File -> Language.

3. Portable Data Layout
   Because portable.mode is present, all user data stays inside this folder:
   - projects\  : RF link project files (.rfp.json / .rfp)
   - library\   : Local SQLite component library & S2P attachments
   - exports\   : Exported Word / Excel / HTML / SVG / draw.io reports
   - samples\   : Built-in sample S2P files
   - config\    : UI theme (ui_prefs.json), language & unit preferences (user_settings.json)

4. License
   Licensed under GNU GPL v3.0 (Copyright (c) 2026 冥狐).
   See LICENSE and THIRD_PARTY_NOTICES.md included in this folder.
"@

    $readmePortable = @"
RFPlanner v$Version 绿色免安装便携版 (Windows x64 离线版)
=======================================================

1. 启动方式
   直接双击本目录内的 RFPlanner.exe 即可运行，内置完整 .NET 10 桌面运行库，
   无需联网、无需预先安装 .NET 环境、无需管理员权限。

2. 语言切换
   默认跟随 Windows 系统语言（简体中文 / English），也可在软件内
   “文件 -> 语言”菜单随时实时切换。

3. 绿色便携特性
   本目录包含 portable.mode 标识文件，软件的所有个人数据均保存在当前文件夹内，
   不会写入注册表或 C:\Users\...\AppData：
   - projects\  ：您的射频链路工程（.rfp.json / .rfp）
   - library\   ：本地 SQLite 器件库与 S2P 附件（首次启动自动初始化内置器件库）
   - exports\   ：导出的 Word / Excel / HTML / SVG / draw.io 报告与日志
   - samples\   ：内置 S2P 示例文件（相对路径保存，随目录迁移不断链）
   - config\    ：界面主题（ui_prefs.json）、语言与单位偏好（user_settings.json）

4. 整包迁移与开源协议
   直接将整个文件夹复制到 U 盘或另一台无网 Windows 10/11 (64位) 电脑即可使用。
   本软件遵循 GNU GPL v3.0 开源协议（Copyright © 2026 冥狐），详见同目录 LICENSE 与 THIRD_PARTY_NOTICES.md。
"@

    $readmeInstalledEn = @"
RFPlanner v$Version (Windows x64 Offline Edition)
=================================================

- Application : RFPlanner.exe (self-contained .NET 10 desktop runtime, fully offline)
- Language    : Follows Windows display language (English / Simplified Chinese); switch anytime via File -> Language
- Uninstaller : RFPlanner_Uninstall.exe (manifest-verified safe uninstall, also available in Windows Installed Apps)
- User Data   : %LOCALAPPDATA%\RFPlanner (projects / library / exports / samples)
                Preserved by default during upgrades and uninstallation.
- License     : GNU GPL v3.0 (Copyright (c) 2026 冥狐). See LICENSE and THIRD_PARTY_NOTICES.md.
"@

    $readmeInstalled = @"
RFPlanner v$Version (Windows x64 离线安装版)
============================================

- 主程序：RFPlanner.exe（内置完整 .NET 10 桌面运行库，支持完全离线运行）
- 语言支持：默认跟随系统语言（简体中文 / English），可在“文件 -> 语言”随时切换
- 卸载程序：RFPlanner_Uninstall.exe（按 install_manifest.txt 安全卸载，也可在 Windows 设置 -> 应用和功能 中卸载）
- 用户数据目录：%LOCALAPPDATA%\RFPlanner（包含 projects / library / exports / samples）
  升级或卸载软件时默认保留您的个人工程与器件库文件。
- 开源协议：GNU GPL v3.0（Copyright © 2026 冥狐），详见同目录 LICENSE 与 THIRD_PARTY_NOTICES.md。
"@

    Write-Host "[2/5] Assembling Portable Edition..."
    if (Test-Path $portableDir) { Remove-Item -Recurse -Force $portableDir }
    New-Item -ItemType Directory -Force -Path $portableDir | Out-Null
    Copy-Item -Path (Join-Path $pubDir '*') -Destination $portableDir -Recurse -Force
    Copy-Item -LiteralPath $licenseFile -Destination (Join-Path $portableDir 'LICENSE') -Force
    Copy-Item -LiteralPath $noticesFile -Destination (Join-Path $portableDir 'THIRD_PARTY_NOTICES.md') -Force
    New-Item -ItemType Directory -Force -Path (Join-Path $portableDir 'projects'), (Join-Path $portableDir 'exports'), (Join-Path $portableDir 'library'), (Join-Path $portableDir 'samples'), (Join-Path $portableDir 'config') | Out-Null
    $samplesSrc = Join-Path $repoRoot 'samples'
    if (Test-Path $samplesSrc) {
        Copy-Item -Path (Join-Path $samplesSrc '*.s2p') -Destination (Join-Path $portableDir 'samples') -Force -ErrorAction SilentlyContinue
    }
    $examplesSrc = Join-Path $repoRoot 'examples'
    if (Test-Path $examplesSrc) {
        New-Item -ItemType Directory -Force -Path (Join-Path $portableDir 'examples') | Out-Null
        Copy-Item -Path (Join-Path $examplesSrc '*.rfp.json') -Destination (Join-Path $portableDir 'examples') -Force -ErrorAction SilentlyContinue
    }
    [System.IO.File]::WriteAllText((Join-Path $portableDir 'portable.mode'), "portable=true`r`nversion=$Version`r`n", (New-Object System.Text.UTF8Encoding($false)))
    [System.IO.File]::WriteAllText((Join-Path $portableDir 'README.txt'), $readmePortableEn, (New-Object System.Text.UTF8Encoding($false)))
    [System.IO.File]::WriteAllText((Join-Path $portableDir '使用说明.txt'), $readmePortable, (New-Object System.Text.UTF8Encoding($false)))

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (Test-Path $portableZip) { Remove-Item -Force $portableZip }
    Write-Host "[3/5] Compressing Portable ZIP archive..."
    [System.IO.Compression.ZipFile]::CreateFromDirectory($portableDir, $portableZip, [System.IO.Compression.CompressionLevel]::Optimal, $true)

    Write-Host "[4/5] Building Offline GUI Installer + Uninstaller (v$Version)..."
    if (Test-Path $installStage) { Remove-Item -Recurse -Force $installStage }
    New-Item -ItemType Directory -Force -Path $installStage | Out-Null
    Copy-Item -Path (Join-Path $pubDir '*') -Destination $installStage -Recurse -Force
    Copy-Item -LiteralPath $licenseFile -Destination (Join-Path $installStage 'LICENSE') -Force
    Copy-Item -LiteralPath $noticesFile -Destination (Join-Path $installStage 'THIRD_PARTY_NOTICES.md') -Force
    New-Item -ItemType Directory -Force -Path (Join-Path $installStage 'samples') | Out-Null
    if (Test-Path $samplesSrc) {
        Copy-Item -Path (Join-Path $samplesSrc '*.s2p') -Destination (Join-Path $installStage 'samples') -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path $examplesSrc) {
        New-Item -ItemType Directory -Force -Path (Join-Path $installStage 'examples') | Out-Null
        Copy-Item -Path (Join-Path $examplesSrc '*.rfp.json') -Destination (Join-Path $installStage 'examples') -Force -ErrorAction SilentlyContinue
    }
    [System.IO.File]::WriteAllText((Join-Path $installStage 'README.txt'), $readmeInstalledEn, (New-Object System.Text.UTF8Encoding($false)))
    [System.IO.File]::WriteAllText((Join-Path $installStage '使用说明.txt'), $readmeInstalled, (New-Object System.Text.UTF8Encoding($false)))

    # Emit exact compiled-in relative file allowlist into SetupVersion.g.cs so even legacy missing-manifest uninstall
    # removes every exact shipped runtime/app file while NEVER deleting user DLLs or unrecognized files.
    $stagePrefix = ([System.IO.Path]::GetFullPath($installStage)).TrimEnd('\', '/') + '\'
    $ownedLines = New-Object System.Collections.Generic.List[string]
    foreach ($f in (Get-ChildItem -LiteralPath $installStage -Recurse -File | Sort-Object FullName)) {
        $rel = $f.FullName.Substring($stagePrefix.Length)
        $esc = $rel.Replace('\', '\\').Replace('"', '\"')
        $ownedLines.Add("            set.Add(""$esc"");")
    }
    $ownedLines.Add("            set.Add(""RFPlanner_Uninstall.exe"");")
    $ownedCode = @"

namespace RFPlanner.Setup
{
    internal static partial class Program
    {
        static partial void PopulateCompiledOwnedRelativePaths(System.Collections.Generic.HashSet<string> set)
        {
$($ownedLines -join "`r`n")
        }
    }
}
"@
    [System.IO.File]::WriteAllText($verCs, $verCode + $ownedCode, (New-Object System.Text.UTF8Encoding($false)))

    $uninstExe = Join-Path $installStage 'RFPlanner_Uninstall.exe'
    $cscRefs = @(
        '/r:System.dll',
        '/r:System.Core.dll',
        '/r:System.Drawing.dll',
        '/r:System.Windows.Forms.dll',
        '/r:System.IO.Compression.dll',
        '/r:System.IO.Compression.FileSystem.dll'
    )

    & $csc /nologo /target:winexe /optimize+ /platform:x64 /utf8output /define:UNINSTALLER_ONLY `
        "/win32icon:$iconPath" "/win32manifest:$setupManifest" `
        "/out:$uninstExe" @cscRefs $setupCs $verCs
    if ($LASTEXITCODE -ne 0) { throw "Failed compiling RFPlanner_Uninstall.exe (exit $LASTEXITCODE)" }

    if (Test-Path $payloadZip) { Remove-Item -Force $payloadZip }
    [System.IO.Compression.ZipFile]::CreateFromDirectory($installStage, $payloadZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

    if (Test-Path $setupExe) { Remove-Item -Force $setupExe }
    & $csc /nologo /target:winexe /optimize+ /platform:x64 /utf8output `
        "/win32icon:$iconPath" "/win32manifest:$setupManifest" `
        "/resource:$payloadZip,RFPlannerPayload.zip" `
        "/out:$setupExe" @cscRefs $setupCs $verCs
    if ($LASTEXITCODE -ne 0) { throw "Failed compiling RFPlanner_Setup EXE (exit $LASTEXITCODE)" }

    Write-Host "[5/5] Writing SHA256SUMS.txt and cleaning staging..."
    $checksums = @()
    foreach ($artifact in @($setupExe, $portableZip)) {
        $h = Get-FileHash -Algorithm SHA256 -LiteralPath $artifact
        $checksums += "$($h.Hash.ToLowerInvariant())  $(Split-Path -Leaf $artifact)"
    }
    [System.IO.File]::WriteAllText((Join-Path $distRoot 'SHA256SUMS.txt'), ($checksums -join "`r`n") + "`r`n", (New-Object System.Text.UTF8Encoding($false)))
}
finally {
    $env:NUGET_PACKAGES = $origNuget
    if ($didPublish) {
        # Restore standard solution obj\project.assets.json offline while TEMP/TMP/NuGet-HTTP caches remain inside $tmpDir (zero C: temp writes).
        dotnet restore (Join-Path $repoRoot 'csharp\RFPlanner.sln') --source $nugetDir --nologo | Out-Null
        if ($LASTEXITCODE -ne 0) {
            dotnet restore (Join-Path $repoRoot 'csharp\RFPlanner.sln') --nologo | Out-Null
        }
        if ($LASTEXITCODE -ne 0) {
            Write-Warning "Post-publish dotnet restore exited with code $LASTEXITCODE"
        }
    }
    $env:TEMP = $origTemp
    $env:TMP = $origTmp
    $env:NUGET_HTTP_CACHE_PATH = $origNugetHttp
    $env:NUGET_PLUGINS_CACHE_PATH = $origNugetPlugins
    $cleanList = @($installStage, $payloadZip, $nugetDir, $tmpDir)
    if (-not $SkipPublish -and -not $KeepPublish) { $cleanList = @($pubDir) + $cleanList }
    foreach ($clean in $cleanList) {
        if (Test-Path $clean) { Remove-Item -Recurse -Force $clean -ErrorAction SilentlyContinue }
    }
}

Write-Host "PACKAGE_COMPLETE:"
Get-ChildItem -LiteralPath $distRoot | Select-Object Name, @{N='SizeMB';E={if ($_.PSIsContainer) { 'DIR' } else { [math]::Round($_.Length/1MB,2) }}}, LastWriteTime | Format-Table -AutoSize
