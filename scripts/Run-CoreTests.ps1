# SPDX-License-Identifier: GPL-3.0-only
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string] $GamePath)

. (Join-Path $PSScriptRoot 'Build.Common.ps1')
$project = Split-Path -Parent $PSScriptRoot
$references = @(Get-GameReferences $GamePath | Where-Object { [IO.Path]::GetFileName($_) -ne 'MSCLoader.dll' })
$compiler = Get-FrameworkCompiler
$work = Join-Path $project 'build\tests'
[void][IO.Directory]::CreateDirectory($work)
$output = Join-Path $work 'CoreTests.exe'
$compilerArguments = @('/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/langversion:3', '/warnaserror+', "/out:$output")
$compilerArguments += @($references | ForEach-Object { "/reference:$_" })
$compilerArguments += @((Join-Path $project 'src\managed\VrMath.cs'), (Join-Path $project 'src\managed\Config.cs'), (Join-Path $project 'src\managed\StereoTextureLifecycle.cs'), (Join-Path $project 'tests\CoreTests.cs'), (Join-Path $project 'tests\StereoTextureTests.cs'), (Join-Path $project 'tests\ProjectionViewTests.cs'))
& $compiler @compilerArguments
if ($LASTEXITCODE -ne 0) { throw "Test compilation failed (exit $LASTEXITCODE)." }
$unity = $references | Where-Object { [IO.Path]::GetFileName($_) -eq 'UnityEngine.dll' }
Copy-Item -LiteralPath $unity -Destination (Join-Path $work 'UnityEngine.dll') -Force
$runtimeConfig = '<?xml version="1.0"?><configuration><startup useLegacyV2RuntimeActivationPolicy="true"><supportedRuntime version="v4.0" sku=".NETFramework,Version=v4.0"/></startup></configuration>'
[IO.File]::WriteAllText("$output.config", $runtimeConfig)
$configDirectory = Join-Path $work 'test-config'
& $output $configDirectory
if ($LASTEXITCODE -ne 0) { throw "Core tests failed (exit $LASTEXITCODE)." }
