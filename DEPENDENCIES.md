# Dependency and build provenance

OpenVR v2.5.1 source commit: `ae46a8dd0172580648c8922658a100439115d3eb`.

| Component | Version | SHA-256 | Distribution |
| --- | --- | --- | --- |
| [OpenVR SDK C header](https://github.com/ValveSoftware/openvr/blob/v2.5.1/headers/openvr_capi.h) | 2.5.1 | `c80f5733e2381afb4012eb1625c603930388c9cc6030b8fe161ad044c35637c7` | Bundled, original Valve license retained |
| [OpenVR win64 runtime](https://github.com/ValveSoftware/openvr/blob/v2.5.1/bin/win64/openvr_api.dll) | 2.5.1 | `54ad7fe4cdb4d88fa818dbf8eb3d1f8ca2ae3b34d2ff115f87191d7d88e0a009` | Bundled, renamed only |
| [MSCLoader compile reference](https://github.com/piotrulos/MSCModLoader/releases/tag/v1.4.2) | 1.4.2.410 | `e0908c9f937fe26ad76ed47eb3e68076cc3d5dd7f946fdc7658f5ea401396900` | Compile reference only, not bundled |
| [Legacy UnityEngine compile reference](https://www.nuget.org/packages/UnityEngine/1.0.0) | NuGet UnityEngine 1.0.0 | `0e032f371adfda48f91fd6b01a583e1ce12722ca06122e0e83d5fd09a3084725` | Compile reference only; exact MSC engine compatibility unverified |
| MSC Look VR managed DLL | 0.1.3 | `6bf18f6aaf68109ea72b321f8223c46e4445982a0284f6964d6bac40bc286dac` | Bundled original mod |
| MSC Look VR native DLL | 0.1.3 | `a22f91599acf85eecb0e4733cb3cf140b7bc2d075523bb25eae9725862b51e79` | Bundled original mod |

Build tools: Zig 0.13.0; Microsoft.Net.Compilers.Toolset 4.8.0; Microsoft.NETFramework.ReferenceAssemblies.net35 1.0.3. Test execution uses .NET 8. Tools and compile-only references are not part of the installation files. The mod does not need a .NET 8 installation.

Original code: GPL-3.0-only (`LICENSE.txt`). Valve files: BSD-style license in `third_party/openvr/LICENSE.txt`.

The included DLLs are experimental. These checksums describe the supplied build and do not establish game or headset compatibility.

Version 0.1.3 adds runtime projection retrieval, explicit tracked-eye views and pose-tagged submission (ABI 4). The GPU sharing bridge implementation and Valve runtime are unchanged. Native policy tests use the system g++ compiler. No graphics or headset execution was performed during validation.
