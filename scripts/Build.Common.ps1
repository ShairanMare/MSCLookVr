# SPDX-License-Identifier: GPL-3.0-only
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-GameReferences([string] $GamePath) {
    $game = (Resolve-Path -LiteralPath $GamePath).Path
    if (-not (Test-Path -LiteralPath (Join-Path $game 'mysummercar.exe'))) {
        throw 'GamePath must be the folder containing mysummercar.exe.'
    }
    $managed = Join-Path $game 'mysummercar_Data\Managed'
    foreach ($name in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'UnityEngine.dll', 'MSCLoader.dll')) {
        $path = Join-Path $managed $name
        if (-not (Test-Path -LiteralPath $path)) {
            throw "Required game reference not found: $path. Install MSCLoader 1.4.2 first."
        }
        $path
    }
}

function Get-FrameworkCompiler {
    $windows = [Environment]::GetFolderPath([Environment+SpecialFolder]::Windows)
    foreach ($relative in @('Microsoft.NET\Framework64\v4.0.30319\csc.exe', 'Microsoft.NET\Framework\v4.0.30319\csc.exe')) {
        $path = Join-Path $windows $relative
        if (Test-Path -LiteralPath $path) { return $path }
    }
    throw 'The Windows .NET Framework C# compiler was not found. Install the .NET Framework 4.x developer tools.'
}
