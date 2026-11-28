# SPDX-License-Identifier: GPL-3.0-only
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$compiler = Get-Command 'cl.exe' -ErrorAction SilentlyContinue
if ($null -eq $compiler) {
    throw 'Run from an x64 Native Tools prompt with Visual Studio C++ Build Tools and the Windows SDK installed.'
}
if ($env:VSCMD_ARG_TGT_ARCH -ne 'x64') {
    throw 'Select the x64 Native Tools environment so the DLL matches 64-bit MSC.'
}
$outputDirectory = Join-Path $project 'GameFiles\mysummercar_Data\Plugins'
[void][IO.Directory]::CreateDirectory($outputDirectory)
$work = Join-Path $project 'build\native'
[void][IO.Directory]::CreateDirectory($work)
$output = Join-Path $outputDirectory 'MSCLookVRNative.dll'
$include = Join-Path $project 'third_party\openvr'
$source = Join-Path $project 'src\native\MSCLookVRNative.cpp'
$object = Join-Path $work 'MSCLookVRNative.obj'
$importLibrary = Join-Path $work 'MSCLookVRNative.lib'
$compilerArguments = @('/nologo', '/std:c++17', '/O2', '/W4', '/WX', '/MT', '/LD', '/D_CRT_SECURE_NO_WARNINGS', "/I$include", "/Fo$object", $source, '/link', "/OUT:$output", "/IMPLIB:$importLibrary", 'kernel32.lib', 'd3d11.lib', 'dxgi.lib', 'uuid.lib')
& $compiler.Source @compilerArguments
if ($LASTEXITCODE -ne 0) { throw "Native compilation failed (exit $LASTEXITCODE)." }
Write-Host "Built $output"
Write-Host 'Install beside MSCLookVR_openvr_api.dll in the game Data/Plugins folder, then restart MSC.'
