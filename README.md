# MSC Look VR 0.1.3 — experimental

A seated SteamVR view for **My Summer Car with MSCLoader 1.4.2**, intended for a **Meta Quest 3 connected through Steam Link** on 64-bit Windows 10/11. It adds headset rotation and stereoscopic world rendering while keeping the game's existing inputs. `MscModApi.dll` 1.4.3 is independent of this mod; no calls are made to that assembly and it is not bundled.

**The 0.1.3 optical/view patch has not been tested in a headset.** Both builds, 32 managed test groups and four native policy groups pass. The prior user report confirmed that the view opens and responds to the headset after enabling `FlipEyes=true`, but stretches when looking away from the original mouse aim. This release targets the projection and rendered-pose alignment; its visual result still needs a Quest 3 / Steam Link test.

## 0.1.3: runtime lens projection and explicit tracked views

The old projection builder reconstructed vertical lens offset from `GetProjectionRaw` using a top/bottom assumption that does not match OpenVR's projection convention. The new code calls **IVRSystem.GetProjectionMatrix** for each eye and copies the runtime's focal scales, skew, and lens offsets without reconstructing or transposing them. It normalizes only the depth row to Unity Camera's OpenGL clip range. Unity then performs its own graphics-API/render-texture conversion; the code does not apply GetGPUProjectionMatrix a second time.

Each eye receives an explicit rigid world-to-camera matrix, with Unity's world-forward / camera-negative-Z convention. A camera component reapplies that view and the runtime projection during `OnPreCull` and `OnPreRender`. The camera transform is also set to that eye pose. This avoids relying on a disabled manually rendered camera to refresh its transform-derived view at the expected point in Unity's old rendering pipeline. Nominal aspect/FOV fields are matched to the optics, separately from render-target pixel dimensions.

Both submitted textures now include the valid raw tracking pose used to derive that rendered pair, using `VRTextureWithPose_t` and `Submit_TextureWithPose`. A source-camera change, recenter, resumed tracking, or projection change flags a frame discontinuity for motion smoothing. Frames without a valid headset pose are skipped. The existing GPU bridge and texture-recovery transaction are retained.

The log records the runtime eye focal scales/lens offsets, observed pre-render projection/view differences, Submit/focus results, stereo queue cadence, and CPU pose-to-queue timing. Queue cadence is not the headset display frame rate; CPU timing excludes the later native GPU transfer and Steam Link transport. Low frame cadence can still cause visible reprojection artifacts even with correct matrices.

New regression tests preserve positive and negative vertical lens offsets, check that depth conversion cannot change image-space calibration, and verify optical-axis/off-axis ray positions across yaw, pitch, roll, and camera translation. These use calibration fixtures and production math. They do not exercise the actual OpenVR projection call, Unity camera callbacks, GPU rendering, or headset reprojection.

To update, close MSC completely and replace **both** `MSCLookVR.dll` in Mods and `MSCLookVRNative.dll` in `mysummercar_Data/Plugins`. The native ABI is now **4**, including the new projection getter and pose-tagged queue signature. Keep the existing INI with **FlipEyes=true**. This is also the default for a newly created INI. The Valve runtime DLL is unchanged.

This patch fixes the rendering path; ordinary mouse aim and game inputs continue as before. It does not synthesize mouse movement from the headset. Look away from the original aim dot while testing. If distortion remains, keep MSCLookVR.log and note whether it persists after holding your head still or only appears while moving.

## Eye-resource recovery retained from 0.1.2

Missing eye textures are created/restored, both eyes are rendered, and fresh native texture references are bound before queuing a pair. Incomplete frames are skipped, with up to eight consecutive recovery attempts separated by at least 0.25 seconds. Recreated but unrendered images are not deliberately submitted. The old immediate IsCreated failure and per-frame Camera.CopyFrom are gone. The previous render target is restored after offscreen rendering.

The mod logs actual Submit return values. `left=0, right=0` means both eye textures were accepted by the compositor; it is not proof of a correct visible image. Result 101 is reported as DoNotHaveFocus. The earlier callback-only success message did not establish acceptance. Eight resource-lifecycle test groups use fake targets to validate this transaction without claiming GPU execution.

## DXGI compatibility bridge retained from 0.1.1

OpenVR names Submit error 106 `SharedTexturesNotSupported` and documents a DXGI 1.1-or-newer factory requirement. The bridge creates a separate D3D11 export device using `CreateDXGIFactory1`, matches the Unity GPU by both parts of its adapter LUID, and verifies the new factory parent. It creates shared, typed, single-image, non-MSAA textures on that device, opens them on Unity's device, and copies the eye images on the render thread. GPU events protect cross-device reads and reuse. The desktop panel uses the same bridge.

The two devices deliberately use separate factories for compatibility. Microsoft cautions against mixing DXGI factory versions in an application; the prior report confirms initialization, not complete interoperability or headset output. GPU transfers, synchronization, and per-frame native-pointer refresh have performance costs that need testing. No game save, graphics-device creation code, or swap chain is patched.

See [START_HERE.txt](START_HERE.txt) for installation. The ZIP includes ready-to-try Windows DLLs, all original source, and rebuild scripts. You do not need to compile the source to try the bundled build.

## Files to install

| Supplied file | Destination |
| --- | --- |
| `GameFiles/Mods/MSCLookVR.dll` | Your configured MSCLoader Mods folder |
| `GameFiles/mysummercar_Data/Plugins/MSCLookVRNative.dll` | Game folder → `mysummercar_Data/Plugins` |
| `GameFiles/mysummercar_Data/Plugins/MSCLookVR_openvr_api.dll` | Same Plugins folder, beside the native mod DLL |

The last DLL is Valve's unmodified **OpenVR SDK 2.5.1 win64** binary, renamed to avoid overwriting an existing `openvr_api.dll`. Its license is in `third_party/openvr/LICENSE.txt`. No game, Unity, MSCLoader, or MscModApi assemblies are included in the installation files.

Use `-force-d3d11` in the game's Steam launch options. Connect Quest 3 through Steam Link so SteamVR sees the headset, load a save, focus the MSC game window, then press **F8**. Start looking forward while seated. Use **F10** to recenter and **F9** for the desktop interface panel. Native DLL installation requires a complete game restart.

## What the controls do

| Input | Action |
| --- | --- |
| F8 | Start/stop the VR session; starting reloads the configuration |
| F9 | Show/hide a head-relative panel containing the original desktop game image, including HUD and menus |
| F10 | Recenter headset yaw and the optional seated lean origin |
| Normal game inputs | Movement, driving, mouse aim, and interactions continue as before |

The headset's view is added relative to the original game camera. The mouse still sets the player's original facing and interaction direction; looking at an object with the headset alone does not aim the interaction ray at it. A small gold dot marks the original aim when the required built-in shader is available. The dot can be disabled. The original camera's motion, bob, and vehicle roll are inherited; no VR comfort stabilization is added. Quest Touch input and tracked hands are not implemented.

The original game camera continues rendering the desktop. Two separate cameras render the eye images using the headset's per-eye transforms, IPD, and asymmetric frusta. Eye cameras use selected source view settings rather than a per-frame CopyFrom. They force non-HDR output for the 8-bit sharing path. Camera scripts and image-effect components are not duplicated. This keeps their game logic from running several times but means post-processing, camera-attached effects, and extra camera layers may look different or be missing in VR. These are areas to check during the first test.

## HUD and menus

The game's screen-space UI does not automatically render in the new cameras. F9 displays a small floating copy of the full desktop game image. It includes the ordinary game crosshair, status bars, prompts, and pause/menu screens. Continue using the normal mouse and keys. The panel is not a new interactive VR menu.

Capturing that panel requires GPU readback, limited to 10 captures per second by default. It can reduce frame rate and shows a delayed desktop view. It starts hidden. A windowed desktop resolution of 1280×720 keeps capture cost lower. The original menu is used on the PC before a save loads; VR starts manually after loading.

## Configuration

After the first save loads, edit `Assets/MSCLookVR/MSCLookVR.ini` inside your configured Mods folder. Turn VR off before editing. Starting it again reloads the file. Boolean values are `true` or `false`; use a decimal point in numbers.

| Setting | Default | Meaning |
| --- | --- | --- |
| ResolutionScale | 0.70 | Fraction of SteamVR's recommended width and height, each; accepted range 0.25–1.5 |
| MaxEyeDimension | 2048 | Cap on the larger eye-image dimension; aspect ratio is preserved |
| TrackPosition | false | Optional physical lean; rotation-only is the default |
| MaxLeanMeters | 0.35 | Clamp on optional physical lean; no camera collision is added |
| FlipEyes | true | Flip both submitted eye textures vertically if needed |
| FlipPanel | true | Flip the desktop panel texture vertically if needed |
| PanelOnStart | false | Show the desktop panel when VR starts |
| PanelFramesPerSecond | 10 | Desktop panel capture frequency, from 1 to 30 |
| AimDot | true | Show the original mouse aim in the headset |
| CameraName | FPSCamera | Prefer this active perspective camera; otherwise choose the main/player camera |
| ToggleKey | F8 | VR toggle |
| PanelKey | F9 | Desktop panel toggle |
| RecenterKey | F10 | Recenter |

Camera selection checks for an active camera periodically and when the previous camera becomes inactive. Entering/exiting cars should use the game's resulting camera, but every vehicle/camera transition needs testing. Recenter after moving to a different seated posture. The mod never changes SteamVR's global room calibration.

During VR, the mod disables Unity VSync, removes the application's frame-rate cap, and permits background rendering so SteamVR can pace frames. Stopping VR restores the values saved at startup. The regular game view plus two eye views can be expensive in this old engine; a high headset frame rate is not guaranteed.

## Troubleshooting and first test

1. Confirm that the mod appears in MSCLoader after loading a save. The display name is **MSC Look VR (experimental)**.
2. Connect Quest 3 in Steam Link and confirm that SteamVR sees it before pressing F8. Keep the game window focused for keyboard/mouse input.
3. Enable VR while looking forward. Close the SteamVR dashboard. Check the left and right eye separately, then check left/right turns, looking up/down, and recentering.
4. Try the F9 panel, regular mouse interaction, entering/exiting a vehicle, and turning VR off/on again. Disable other camera/VR mods for this initial test.
5. If a failure occurs, keep `Assets/MSCLookVR/MSCLookVR.log` and `mysummercar_Data/output_log.txt`. The log records the selected camera path, renderer, eye size, and render-thread submission status. A native crash may leave only the Unity log/crash report.

Common messages:

| Symptom | Check |
| --- | --- |
| Native plugin missing | Both native DLLs belong in the game's `mysummercar_Data/Plugins`, not Mods; restart the game |
| Wrong renderer | Add `-force-d3d11`, remove `-force-d3d9`, and restart |
| Render callback timeout | Check the Plugins path and restart; the legacy Unity callback needs an actual in-game test |
| SteamVR Submit error 104 | SteamVR and MSC must use the same GPU; especially relevant on laptops |
| Submit error 102 or 105 | Invalid texture / unsupported texture format; keep the log for a code fix |
| Submit error 106 | SharedTexturesNotSupported; confirm both changed DLLs are from the current package, then keep the new graphics diagnostics in MSCLookVR.log |
| D3D11 share bridge error | Keep the logged operation, HRESULT, GPU identity and factory-support information; this identifies the failed transfer stage |
| Upside-down view | Use `FlipEyes=true` on the tested Windows path; for the panel use `FlipPanel` |
| Poor frame rate | Hide the F9 panel, reduce ResolutionScale, and lower desktop resolution/graphics settings |
| Eye textures could not be restored after 8 attempts | Keep MSCLookVR.log; it includes each recovery attempt, created flags, dimensions, focus, fullscreen state and frame number |
| SteamVR reports DoNotHaveFocus / 101 | Hide the flat-screen theater/dashboard, activate MSC, and inspect the logged scene/game process IDs; the mod keeps retrying submissions |
| Wrong view or missing scene layers | Check the logged camera path; set CameraName to the correct enabled camera; some effects need further integration |
| Failure during mod load | Rebuild against your installed game DLLs with the supplied managed build script, or keep the logs for debugging |

To remove it, close MSC and delete only the three installed mod DLLs. The optional configuration/log folder can also be removed. The code does not read or edit save files.

## Build and validation details

The bundled managed DLL targets the legacy **CLR 2 / .NET Framework 3.5 API**, uses C# 3 syntax, and was compiled against the official **MSCLoader 1.4.2.410** release assembly and a legacy UnityEngine reference assembly. That Unity reference was obtained from NuGet `UnityEngine` 1.0.0; it is not proof of compatibility with the exact DLL installed in your copy of MSC. The reference DLL is not redistributed. Rebuilding against your installed `mysummercar_Data/Managed` assemblies is supported and gives the most direct API check.

The native DLL was cross-compiled for **x86_64 Windows** using Zig 0.13.0. OpenVR uses its flat C function tables (`IVRSystem_022`, `IVRCompositor_028`, `IVROverlay_027`) to avoid a compiler-specific C++ ABI boundary. The plugin converts both legacy D3D11 shader-resource-view pointers and newer resource pointers to an `ID3D11Texture2D` before submission.

Per-frame work follows OpenVR's wait → apply explicit eye view/runtime projection → render both eyes → GPU-copy to the DXGI 1.1 export device → submit-with-render-pose sequence. `Submit` and both device contexts run through Unity 5.0's `UnityRenderEvent(int)` callback on the render thread. A CPU completion event prevents the next pose wait from overtaking the previous queued submit. GPU completion events protect cross-device reads and subsequent reuse. Resources are retained until the callback completes or shutdown cancels the queued frame. This design has been compiled and reviewed; its real graphics-thread behavior remains untested.

Automated tests cover the native/managed structure sizes and offsets, coordinate handedness, identity/180° rotations, yaw/pitch/roll, recentering, eye separation, repeated absolute poses, asymmetric projection and depth, and configuration validation. Eight resource-lifecycle test groups additionally exercise the frame preparation/render/binding transaction with fake targets. Eight projection/view-math groups additionally validate the runtime projection conversion and rigid tracked-eye views. Four native policy test groups cover pending/completed/failed GPU-query results, RGBA/BGRA sharing formats, and adapter LUID comparisons. Test output is included in `tests/RESULTS.txt`. These tests do not exercise a graphics device, the actual game, OpenVR execution, image orientation, or a headset.

### Rebuild managed code on Windows

From PowerShell in this extracted folder:

```powershell
.\scripts\Build-Managed.ps1 -GamePath 'D:\SteamLibrary\steamapps\common\My Summer Car'
```

This uses the Windows .NET Framework compiler and your game's `Managed` assemblies. It writes `GameFiles/Mods/MSCLookVR.dll`; copy that file to your actual Mods folder with MSC closed. It does not change the installed game automatically. No .NET 8 runtime is needed by the mod.

### Rebuild native code on Windows

Install Visual Studio C++ Build Tools plus the Windows SDK. Open an **x64 Native Tools** prompt, start PowerShell, then run:

```powershell
.\scripts\Build-Native.ps1
```

This uses the vendored OpenVR C header and writes the native DLL under GameFiles. Keep the bundled renamed Valve runtime DLL next to it when installing. See `DEPENDENCIES.md` for upstream versions and hashes.

### Run core tests on Windows

```powershell
.\scripts\Run-CoreTests.ps1 -GamePath 'D:\SteamLibrary\steamapps\common\My Summer Car'
```

These are console tests of math, configuration, and managed/native layout. Their Unity dependency is limited to enum metadata; no Unity rendering calls are made.

The native policy tests can be run from an x64 Visual Studio C++ tools environment with `scripts/Run-NativePolicyTests.ps1`. They are portable CPU tests and do not validate a GPU transfer.

## Upstream references

- [MSCLoader 1.4.2 release](https://github.com/piotrulos/MSCModLoader/releases/tag/v1.4.2)
- [MSCLoader template](https://github.com/piotrulos/MSCModLoader/blob/v1.4.2/Visual%20Studio%20templates/MSCLoader%20Mod/Class1.cs)
- [MscModApi source](https://github.com/MarvinBeym/MscModApi)
- [Unity 5.0 native plugin interface](https://docs.unity3d.com/500/Documentation/Manual/NativePluginInterface.html)
- [Valve OpenVR compositor sequence](https://github.com/ValveSoftware/openvr/wiki/IVRCompositor_Overview)
- [OpenVR GetProjectionMatrix](https://github.com/ValveSoftware/openvr/wiki/IVRSystem::GetProjectionMatrix)
- [Valve Unity plugin projection bounds](https://github.com/ValveSoftware/steamvr_unity_plugin/blob/1.2.3/Assets/SteamVR/Scripts/SteamVR.cs)
- [OpenVR SDK 2.5.1](https://github.com/ValveSoftware/openvr/tree/v2.5.1)
- [Unity: RenderTexture lifecycle and lost contents](https://docs.unity3d.com/es/530/ScriptReference/RenderTexture.html)
- [Microsoft: opening resources shared between D3D11 devices](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11device-opensharedresource)
- [Microsoft: CopyResource format and asynchronous-copy rules](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11devicecontext-copyresource)
- [Microsoft: CreateDXGIFactory1 requirements and limitations](https://learn.microsoft.com/en-us/windows/win32/api/dxgi/nf-dxgi-createdxgifactory1)

Original code is AI-generated and provided with complete source under GPL-3.0-only. Valve's header and runtime retain their own BSD-style license. This project is not affiliated with the game, MSCLoader, MscModApi, Meta, or Valve.
