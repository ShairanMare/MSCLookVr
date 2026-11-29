# SPDX-License-Identifier: GPL-3.0-only
[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$compiler = Get-Command 'cl.exe' -ErrorAction SilentlyContinue
if ($null -eq $compiler) { throw 'Run from a Visual Studio C++ tools environment.' }
$work = Join-Path $project 'build\native-policy-tests'
[void][IO.Directory]::CreateDirectory($work)
$output = Join-Path $work 'BridgePolicyTests.exe'
$source = Join-Path $project 'tests\BridgePolicyTests.cpp'
$object = Join-Path $work 'BridgePolicyTests.obj'
& $compiler.Source '/nologo' '/std:c++17' '/EHsc' '/W4' '/WX' "/Fo$object" "/Fe$output" $source
if ($LASTEXITCODE -ne 0) { throw "Native policy test compilation failed (exit $LASTEXITCODE)." }
& $output
if ($LASTEXITCODE -ne 0) { throw "Native policy tests failed (exit $LASTEXITCODE)." }
