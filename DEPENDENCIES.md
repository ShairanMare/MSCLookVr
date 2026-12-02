# Dependency and build provenance

OpenVR v2.5.1 source commit: `ae46a8dd0172580648c8922658a100439115d3eb`.

| Component | Version | SHA-256 | Distribution |
| --- | --- | --- | --- |
| [OpenVR SDK C header](https://github.com/ValveSoftware/openvr/blob/v2.5.1/headers/openvr_capi.h) | 2.5.1 | `c80f5733e2381afb4012eb1625c603930388c9cc6030b8fe161ad044c35637c7` | Bundled, original Valve license retained |
| [OpenVR win64 runtime](https://github.com/ValveSoftware/openvr/blob/v2.5.1/bin/win64/openvr_api.dll) | 2.5.1 | `54ad7fe4cdb4d88fa818dbf8eb3d1f8ca2ae3b34d2ff115f87191d7d88e0a009` | Bundled, renamed only |
| [MSCLoader compile reference](https://github.com/piotrulos/MSCModLoader/releases/tag/v1.4.2) | 1.4.2.410 | `e0908c9f937fe26ad76ed47eb3e68076cc3d5dd7f946fdc7658f5ea401396900` | Compile reference only, not bundled |
| [Legacy UnityEngine compile reference](https://www.nuget.org/packages/UnityEngine/1.0.0) | NuGet UnityEngine 1.0.0 | `0e032f371adfda48f91fd6b01a583e1ce12722ca06122e0e83d5fd09a3084725` | Compile reference only; exact MSC engine compatibility unverified |
| MSC Look VR managed DLL | 0.1.2 | `2fdf2bf3b26599bfbee681e2fbd7b9f81c5819b81a68a2374bf49123dae91730` | Bundled original mod |
| MSC Look VR native DLL | 0.1.2 | `65f5bece307782da8613db9249063dd1feadc543199ce1b097387dd59ee0b6aa` | Bundled original mod |

Build tools: Zig 0.13.0; Microsoft.Net.Compilers.Toolset 4.8.0; Microsoft.NETFramework.ReferenceAssemblies.net35 1.0.3. Test execution uses .NET 8. Tools and compile-only references are not part of the installation files. The mod does not need a .NET 8 installation.

Original code: GPL-3.0-only (`LICENSE.txt`). Valve files: BSD-style license in `third_party/openvr/LICENSE.txt`.

The included DLLs are experimental. These checksums describe the supplied build and do not establish game or headset compatibility.

Version 0.1.2 changes managed texture lifecycle handling and adds native submission/focus reporting (ABI 3). The GPU bridge implementation and Valve runtime are unchanged from 0.1.1. Native bridge policy tests use the system g++ compiler. No GPU execution was performed during validation.

The packaged managed DLL has updated descriptive metadata without recompilation. Executable logic and native DLLs are unchanged.
