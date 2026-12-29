# Builds plugin, both dashboards and the setup. Needs an installed SimHub and the C# compiler that is part of Windows.
param([string]$SimHub = "${env:ProgramFiles(x86)}\SimHub", [string]$Data = "$PSScriptRoot\..\data", [string]$Out = "$PSScriptRoot\..\build")
$ErrorActionPreference = 'Stop'
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$src = $PSScriptRoot; $name = 'GT7 Pro Dashboard'
if (Test-Path $Out) { Remove-Item $Out -Recurse -Force }
$pay = "$Out\payload"
$own = New-Item -ItemType Directory -Force "$pay\common\PluginsData\GT7_ProDashboard"
$dash = New-Item -ItemType Directory -Force "$pay\common\DashTemplates\$name"
function Invoke-Csc { & $csc /nologo /optimize+ @args; if ($LASTEXITCODE) { throw "csc: $LASTEXITCODE" } }

# --- Plugin ---
Invoke-Csc /target:library "/out:$pay\common\GT7_ProDashboard.dll" "/lib:$SimHub" /r:SimHub.Plugins.dll /r:GameReaderCommon.dll /r:SimHub.Logging.dll /r:log4net.dll `
    /r:Newtonsoft.Json.dll /r:System.Core.dll /r:System.Drawing.dll `
    "$src\GT7_ProDashboard.cs" "$src\LapEngine.cs" "$src\DashData.cs" "$src\TrackFinder.cs" "$src\ShiftPoint.cs"

# --- Dashboard in both languages ---
Copy-Item "$SimHub\Newtonsoft.Json.dll" $Out
Invoke-Csc "/out:$Out\BuildDashboard.exe" "/r:$Out\Newtonsoft.Json.dll" /r:System.Core.dll "$src\BuildDashboard.cs"
foreach ($lang in 'de', 'en') {
    $env:DASH_LANG = $lang
    & "$Out\BuildDashboard.exe" "$pay\$lang\DashTemplates\$name"
    if ($LASTEXITCODE) { throw 'BuildDashboard' }
}
$env:DASH_LANG = $null

Copy-Item "$Data\Idle.jpg" $dash
Copy-Item "$Data\Tracks.json", "$Data\CarNames.csv", "$Data\CarClasses.csv", "$src\..\LICENSE.txt", "$src\..\CREDITS.txt" $own

# --- Setup with everything inside ---
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($pay, "$Out\payload.zip")
Invoke-Csc /target:winexe "/out:$Out\GT7-Pro-Dashboard-Setup.exe" "/win32manifest:$src\Setup.manifest" "/resource:$Out\payload.zip,payload.zip" `
    /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.IO.Compression.dll "$src\Setup.cs"
Get-Item "$Out\GT7-Pro-Dashboard-Setup.exe" | Select-Object Name, Length
