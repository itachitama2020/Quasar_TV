param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'release'))

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$project = Join-Path $PSScriptRoot 'WinMira.csproj'
& (Join-Path $framework 'MSBuild.exe') $project /t:Rebuild /nologo /v:minimal
if ($LASTEXITCODE -ne 0) { throw 'Quasar_TV failed to build.' }

$output = (New-Item -ItemType Directory -Path $OutputDirectory -Force).FullName
$app = Join-Path $PSScriptRoot 'Quasar_TV.exe'
$license = Join-Path $PSScriptRoot 'LICENSE'
$icon = Join-Path $PSScriptRoot 'assets/app.ico'
$setup = Join-Path $output 'Quasar_TV-Setup.exe'
$installer = Join-Path $PSScriptRoot 'setup/Installer.cs'
$manifest = Join-Path $PSScriptRoot 'setup/Setup.manifest'
& (Join-Path $framework 'csc.exe') /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 `
    /r:Microsoft.CSharp.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    "/win32icon:$icon" "/win32manifest:$manifest" "/out:$setup" `
    "/resource:$app,QuasarApp" "/resource:$license,License" $installer
if ($LASTEXITCODE -ne 0) { throw 'Quasar_TV Setup failed to build.' }

Copy-Item -LiteralPath $app -Destination (Join-Path $output 'Quasar_TV.exe') -Force
