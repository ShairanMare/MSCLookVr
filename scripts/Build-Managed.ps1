# SPDX-License-Identifier: GPL-3.0-only
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string] $GamePath)

. (Join-Path $PSScriptRoot 'Build.Common.ps1')
$project = Split-Path -Parent $PSScriptRoot
$references = @(Get-GameReferences $GamePath)
$compiler = Get-FrameworkCompiler
$outputDirectory = Join-Path $project 'GameFiles\Mods'
[void][IO.Directory]::CreateDirectory($outputDirectory)
$output = Join-Path $outputDirectory 'MSCLookVR.dll'
$compilerArguments = @('/nologo', '/noconfig', '/nostdlib+', '/target:library', '/platform:x64', '/langversion:3', '/optimize+', '/warnaserror+', "/out:$output")
$compilerArguments += @($references | ForEach-Object { "/reference:$_" })
$compilerArguments += @(Get-ChildItem -LiteralPath (Join-Path $project 'src\managed') -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
& $compiler @compilerArguments
if ($LASTEXITCODE -ne 0) { throw "Managed compilation failed (exit $LASTEXITCODE)." }
Write-Host "Built $output against your installed game's assemblies."
Write-Host 'With MSC closed, copy this DLL to your configured Mods folder.'
