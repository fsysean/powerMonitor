param([string]$Python = "python", [switch]$TestOnly)
$ErrorActionPreference = "Stop"
Set-Location -LiteralPath $PSScriptRoot
$compiler = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$flags = @("/nologo", "/codepage:65001", "/optimize+", "/r:System.Drawing.dll", "/r:System.Web.Extensions.dll")
$wpf = Join-Path (Split-Path $compiler) "WPF"
$flags += @("/r:$wpf\UIAutomationClient.dll", "/r:$wpf\UIAutomationTypes.dll", "/r:$wpf\WindowsBase.dll")
New-Item -ItemType Directory -Force build | Out-Null

& $Python -m unittest discover -s tests
if ($LASTEXITCODE -ne 0) { throw "Reader tests failed" }
& $compiler @flags /out:build\PanelTests.exe app\Model.cs app\Peer.cs app\TaskbarDock.cs tests\PanelTests.cs
if ($LASTEXITCODE -ne 0) { throw "Could not compile panel tests" }
& .\build\PanelTests.exe
if ($LASTEXITCODE -ne 0) { throw "Panel tests failed" }
if ($TestOnly) { return }

$folder = "dist\PowerMonitor"
New-Item -ItemType Directory -Force $folder | Out-Null
& $Python -m PyInstaller --noconfirm --onedir --console --name DeviceReader --distpath $folder --workpath build --specpath build reader\scan.py
if ($LASTEXITCODE -ne 0) { throw "Could not package reader" }
& $compiler @flags /target:winexe /r:System.Windows.Forms.dll "/out:$folder\PowerMonitor.exe" app\Model.cs app\Peer.cs app\Gauges.cs app\TaskbarDock.cs app\LayeredSurface.cs app\Panel.cs
if ($LASTEXITCODE -ne 0) { throw "Could not compile panel (close the running copy before rebuilding)" }
Copy-Item LICENSE,README.md -Destination $folder
$notices = Join-Path $folder "licenses"
New-Item -ItemType Directory -Force $notices | Out-Null
$site = & $Python -c "import sysconfig; print(sysconfig.get_path('purelib'))"
$base = & $Python -c "import sys; print(sys.base_prefix)"
Copy-Item (Join-Path $base "LICENSE.txt") (Join-Path $notices "Python.txt")
Get-ChildItem "$site\hidapi-*.dist-info\licenses\*" -File | ForEach-Object {
    Copy-Item $_.FullName (Join-Path $notices ("hidapi-" + $_.Name))
}
Copy-Item "$site\pyinstaller-*.dist-info\licenses\COPYING.txt" (Join-Path $notices "PyInstaller.txt")
# Archive only the release payload, even if the developer put other files beside it.
$payload = @("PowerMonitor.exe","DeviceReader","licenses","LICENSE","README.md") | ForEach-Object { Join-Path $folder $_ }
Compress-Archive -LiteralPath $payload -DestinationPath "dist\PowerMonitor-windows-x64.zip" -Force
