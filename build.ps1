$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$source = Join-Path $root 'src'
$dist = Join-Path $root 'dist'
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'The .NET Framework C# compiler was not found.'
}

New-Item -ItemType Directory -Path $dist -Force | Out-Null
$common = @('/nologo', '/optimize+', '/platform:anycpu', '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll', '/reference:System.Core.dll')
$exe = Join-Path $dist 'GenshinDownloadAccelerator.exe'
& $compiler @common /target:winexe ('/win32manifest:' + (Join-Path $source 'app.manifest')) ('/win32icon:' + (Join-Path $source 'app.ico')) ('/out:' + $exe) (Join-Path $source 'Program.cs')
if ($LASTEXITCODE) { throw 'Application build failed.' }
Copy-Item -LiteralPath (Join-Path $source 'probe-url.txt') -Destination $dist -Force

$test = Join-Path $dist 'GenshinAccelerator.Test.exe'
& $compiler @common /target:exe ('/out:' + $test) (Join-Path $source 'Program.cs')
if ($LASTEXITCODE) { throw 'Self-test build failed.' }
& $test --self-test
if ($LASTEXITCODE) { throw 'Hosts self-test failed.' }
Remove-Item -LiteralPath $test

$zip = Join-Path $dist 'GenshinDownloadAccelerator-Windows.zip'
Compress-Archive -LiteralPath $exe,(Join-Path $dist 'probe-url.txt') -DestinationPath $zip -Force
Write-Host "Built: $zip"
