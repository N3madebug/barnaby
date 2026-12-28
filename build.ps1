# Builds Barnaby into the app folder with the C# compiler that is part of Windows. Nothing to install.
#   .\build.ps1          build the app
#   .\build.ps1 -Test    build it, then run the tests
param([switch]$Test)
$ErrorActionPreference = 'Stop'
$app = Join-Path $PSScriptRoot 'app'
$net = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $net 'csc.exe'
if (-not (Test-Path $csc)) { throw "The Windows C# compiler was not found at $csc. Barnaby needs 64-bit Windows 10 or 11." }

New-Item -ItemType Directory -Force "$app\packs" | Out-Null
Copy-Item "$PSScriptRoot\packs\*.txt" "$app\packs" -Force
Copy-Item "$PSScriptRoot\docs\COMMANDS.md" "$app\What can I say.txt" -Force

$common = @('/nologo', '/codepage:65001', '/platform:x64', '/optimize+', "/lib:$net,$net\WPF")
$common += 'PresentationCore', 'PresentationFramework', 'WindowsBase', 'System.Xaml', 'System.Speech', 'System.Windows.Forms',
  'System.Drawing', 'UIAutomationTypes', 'Microsoft.CSharp', 'System.Core' | ForEach-Object { "/r:$_.dll" }
$source = @(Get-ChildItem "$PSScriptRoot\src" -Filter *.cs | ForEach-Object FullName)

& $csc $common /target:winexe "/win32icon:$PSScriptRoot\icon\barnaby.ico" "/out:$app\Barnaby.exe" $source
if ($LASTEXITCODE -ne 0) { throw 'The build failed. If Barnaby is open, close it and try again.' }
Write-Host "Built $app\Barnaby.exe"

if ($Test) {
  $tests = @(Get-ChildItem "$PSScriptRoot\tests" -Filter *.cs | ForEach-Object FullName)
  & $csc $common /target:exe /main:Tests "/out:$app\tests.exe" $source $tests
  if ($LASTEXITCODE -ne 0) { throw 'The tests did not build.' }
  & "$app\tests.exe"
  if ($LASTEXITCODE -ne 0) { throw 'Some tests failed.' }
}
