// SPDX-License-Identifier: GPL-3.0-only
// Unity 5.0 uses UnityRenderEvent(int), not the newer callback-pointer API.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <d3d11.h>
#include <stdint.h>
#include <cstdio>
#include <cstring>
#include <new>
#include <cmath>
#include <cstddef>
#include "D3D11ShareBridge.h"
// Use the flat C function tables so the plugin is independent of MSVC C++ ABI.
// The generated C header's MinGW-only bool typedef is not valid C++.
#if defined(__WIN32)
#undef __WIN32
#define MSCVR_RESTORE_WIN32
#endif
namespace vr {
#include "openvr_capi.h"
}
#if defined(MSCVR_RESTORE_WIN32)
#define __WIN32 1
#endif

#define API extern "C" __declspec(dllexport)
#define CALL __cdecl

struct Matrix34 { float m[12]; };
struct Matrix44 { float m[16]; };
struct EyeInfo { Matrix34 eyeToHead; float left, right, top, bottom; };
struct PoseInfo { Matrix34 head; int valid; };
static_assert(sizeof(Matrix34) == 48, "matrix ABI");
static_assert(sizeof(Matrix44) == 64, "projection ABI");
static_assert(sizeof(vr::VRTextureWithPose_t) == 64, "pose texture ABI");
static_assert(offsetof(vr::VRTextureWithPose_t, mDeviceToAbsoluteTracking) == 16, "pose texture prefix ABI");
static_assert(sizeof(EyeInfo) == 64, "eye ABI");
static_assert(sizeof(PoseInfo) == 52, "pose ABI");
static_assert(sizeof(vr::HmdMatrix34_t) == 48, "OpenVR matrix ABI");
static_assert(sizeof(vr::TrackedDevicePose_t) == 80, "OpenVR tracking ABI");

namespace {
constexpr int RenderEvent = 0x4d534301;
HMODULE moduleHandle = nullptr, openvrModule = nullptr;
using InitFn = uint32_t (CALL *)(vr::EVRInitError*, vr::EVRApplicationType, const char*);
using ShutdownFn = void (CALL *)();
using InterfaceFn = void* (CALL *)(const char*, vr::EVRInitError*);
using ErrorFn = const char* (CALL *)(vr::EVRInitError);
InitFn initFn = nullptr;
ShutdownFn shutdownFn = nullptr;
InterfaceFn interfaceFn = nullptr;
ErrorFn errorFn = nullptr;
vr::VR_IVRSystem_FnTable* vrSystem = nullptr;
vr::VR_IVRCompositor_FnTable* compositor = nullptr;
vr::VR_IVROverlay_FnTable* overlay = nullptr;
vr::VROverlayHandle_t overlayHandle = vr::k_ulOverlayHandleInvalid;
SRWLOCK sessionLock = SRWLOCK_INIT;
HANDLE frameDone = nullptr;
volatile LONG requested = 0, completed = 0, callbacks = 0;
bool initialized = false, queued = false, showHud = false;
bool flipEyes = false, flipHud = true;
vr::HmdMatrix34_t trackingRenderPose = {};
bool frameDiscontinuity = false;
int leftResult = 0, rightResult = 0, overlayResult = 0;
int frameError = 0;
// Keep the empty helper allocation for process lifetime. Release GPU objects
// explicitly in Stop, never from a C++ static destructor under the loader lock.
mscvr_bridge::D3D11ShareBridge* graphicsBridge = nullptr;
vr::EColorSpace colorSpace = vr::EColorSpace_ColorSpace_Gamma;
ID3D11Texture2D* leftTexture = nullptr;
ID3D11Texture2D* rightTexture = nullptr;
ID3D11Texture2D* hudTexture = nullptr;
char errorText[768] = "";

struct Lock {
    Lock() { AcquireSRWLockExclusive(&sessionLock); }
    ~Lock() { ReleaseSRWLockExclusive(&sessionLock); }
};

void error(const char* message) {
    std::snprintf(errorText, sizeof(errorText), "%s", message ? message : "Unknown error");
}
void release(ID3D11Texture2D*& texture) {
    if (texture) texture->Release();
    texture = nullptr;
}

const char* compositorErrorName(int code) {
    switch (code) {
    case 0: return "None";
    case 1: return "RequestFailed";
    case 100: return "IncompatibleVersion";
    case 101: return "DoNotHaveFocus";
    case 102: return "InvalidTexture";
    case 103: return "IsNotSceneApplication";
    case 104: return "TextureIsOnWrongDevice";
    case 105: return "TextureUsesUnsupportedFormat";
    case 106: return "SharedTexturesNotSupported";
    case 107: return "IndexOutOfRange";
    case 108: return "AlreadySubmitted";
    case 109: return "InvalidBounds";
    default: return "Unknown";
    }
}

// Unity 5.0 can return an ID3D11ShaderResourceView from GetNativeTexturePtr.
// Later Unity versions return an ID3D11Resource instead. OpenVR needs a texture.
ID3D11Texture2D* textureFromUnity(void* pointer) {
    if (!pointer) return nullptr;
    auto* unknown = static_cast<IUnknown*>(pointer);
    ID3D11Texture2D* texture = nullptr;
    if (SUCCEEDED(unknown->QueryInterface(__uuidof(ID3D11Texture2D),
                                         reinterpret_cast<void**>(&texture)))) return texture;
    ID3D11ShaderResourceView* view = nullptr;
    if (FAILED(unknown->QueryInterface(__uuidof(ID3D11ShaderResourceView),
                                      reinterpret_cast<void**>(&view)))) return nullptr;
    ID3D11Resource* resource = nullptr;
    view->GetResource(&resource);
    view->Release();
    if (resource) {
        resource->QueryInterface(__uuidof(ID3D11Texture2D), reinterpret_cast<void**>(&texture));
        resource->Release();
    }
    return texture;
}

bool loadOpenVR() {
    if (openvrModule) return true;
    wchar_t path[32768];
    DWORD length = GetModuleFileNameW(moduleHandle, path, 32768);
    if (!length || length >= 32768) { error("Cannot locate the native plugin directory."); return false; }
    wchar_t* slash = wcsrchr(path, L'\\');
    if (!slash) { error("Invalid native plugin path."); return false; }
    const wchar_t* file = L"MSCLookVR_openvr_api.dll";
    const size_t prefix = static_cast<size_t>(slash + 1 - path);
    if (prefix + wcslen(file) >= 32768) { error("Plugin path too long."); return false; }
    wcscpy(slash + 1, file);
    openvrModule = LoadLibraryExW(path, nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
    if (!openvrModule) {
        std::snprintf(errorText, sizeof(errorText),
            "Cannot load MSCLookVR_openvr_api.dll (Windows error %lu). Put both native DLLs in mysummercar_Data/Plugins.", GetLastError());
        return false;
    }
    initFn = reinterpret_cast<InitFn>(GetProcAddress(openvrModule, "VR_InitInternal2"));
    shutdownFn = reinterpret_cast<ShutdownFn>(GetProcAddress(openvrModule, "VR_ShutdownInternal"));
    interfaceFn = reinterpret_cast<InterfaceFn>(GetProcAddress(openvrModule, "VR_GetGenericInterface"));
    errorFn = reinterpret_cast<ErrorFn>(GetProcAddress(openvrModule, "VR_GetVRInitErrorAsEnglishDescription"));
    if (!initFn || !shutdownFn || !interfaceFn || !errorFn) {
        error("The bundled OpenVR DLL does not have the required exports.");
        FreeLibrary(openvrModule); openvrModule = nullptr; return false;
    }
    return true;
}

void closeSession() {
    queued = false;
    if (overlay && overlayHandle != vr::k_ulOverlayHandleInvalid) {
        overlay->HideOverlay(overlayHandle);
        overlay->ClearOverlayTexture(overlayHandle);
        overlay->DestroyOverlay(overlayHandle);
    }
    overlayHandle = vr::k_ulOverlayHandleInvalid;
    if (compositor) compositor->ClearLastSubmittedFrame();
    vrSystem = nullptr; compositor = nullptr; overlay = nullptr;
    if (initialized && shutdownFn) shutdownFn();
    initialized = false;
    if (graphicsBridge) graphicsBridge->Reset();
    release(leftTexture); release(rightTexture); release(hudTexture);
    InterlockedExchange(&completed, InterlockedCompareExchange(&requested, 0, 0));
    if (frameDone) SetEvent(frameDone);
}

bool fence(DWORD timeout) {
    if (InterlockedCompareExchange(&requested, 0, 0) ==
        InterlockedCompareExchange(&completed, 0, 0)) return true;
    return frameDone && WaitForSingleObject(frameDone, timeout) == WAIT_OBJECT_0;
}
}

BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        moduleHandle = instance;
        DisableThreadLibraryCalls(instance);
    }
    // Do not call SteamVR or wait for another thread while in DllMain.
    return TRUE;
}

API int CALL MSCVR_GetAbiVersion() { return 4; }
API const char* CALL MSCVR_LastError() { return errorText; }
API const char* CALL MSCVR_GetGraphicsInfo() { return graphicsBridge ? graphicsBridge->Info() : ""; }
API int CALL MSCVR_GetRenderCallbacks() { return InterlockedCompareExchange(&callbacks, 0, 0); }
API int CALL MSCVR_GetSubmissionStatus(int* left, int* right, uint32_t* focusPid, uint32_t* gamePid) {
    Lock lock;
    if (!initialized || !compositor || !left || !right || !focusPid || !gamePid) return -1;
    *left = leftResult;
    *right = rightResult;
    *focusPid = compositor->GetCurrentSceneFocusProcess();
    *gamePid = GetCurrentProcessId();
    return 0;
}

API int CALL MSCVR_Start() {
    Lock lock;
    if (initialized) return 0;
    if (!loadOpenVR()) return -1;
    if (!frameDone) frameDone = CreateEventW(nullptr, TRUE, TRUE, nullptr);
    if (!frameDone) { error("Cannot create the render synchronization event."); return -2; }
    if (!graphicsBridge) graphicsBridge = new (std::nothrow) mscvr_bridge::D3D11ShareBridge();
    if (!graphicsBridge) { error("Cannot allocate the graphics bridge helper."); return -5; }
    vr::EVRInitError code = vr::EVRInitError_VRInitError_None;
    initFn(&code, vr::EVRApplicationType_VRApplication_Scene, nullptr);
    if (code != vr::EVRInitError_VRInitError_None) { error(errorFn(code)); return static_cast<int>(code); }
    initialized = true;
    InterlockedExchange(&callbacks, 0);
    vrSystem = static_cast<vr::VR_IVRSystem_FnTable*>(interfaceFn("FnTable:IVRSystem_022", &code));
    if (!vrSystem || code != vr::EVRInitError_VRInitError_None) {
        error(errorFn(code)); closeSession(); return -3;
    }
    compositor = static_cast<vr::VR_IVRCompositor_FnTable*>(interfaceFn("FnTable:IVRCompositor_028", &code));
    if (!compositor || code != vr::EVRInitError_VRInitError_None) {
        error(errorFn(code)); closeSession(); return -4;
    }
    // Calibration is local to this mod; never reset the user's SteamVR origin.
    compositor->SetTrackingSpace(vr::ETrackingUniverseOrigin_TrackingUniverseStanding);
    overlay = static_cast<vr::VR_IVROverlay_FnTable*>(interfaceFn("FnTable:IVROverlay_027", &code));
    overlayResult = 0;
    if (overlay && code == vr::EVRInitError_VRInitError_None) {
        char key[96];
        char title[] = "MSC Look VR desktop panel";
        std::snprintf(key, sizeof(key), "msclookvr.desktop.%lu", GetCurrentProcessId());
        overlayResult = overlay->CreateOverlay(key, title, &overlayHandle);
        if (!overlayResult) {
            vr::HmdMatrix34_t transform = { { {1,0,0,0}, {0,1,0,-0.18f}, {0,0,1,-1.3f} } };
            overlay->SetOverlayTransformTrackedDeviceRelative(overlayHandle, vr::k_unTrackedDeviceIndex_Hmd, &transform);
            overlay->SetOverlayWidthInMeters(overlayHandle, 0.95f);
            overlay->SetOverlayInputMethod(overlayHandle, vr::VROverlayInputMethod_None);
            overlay->HideOverlay(overlayHandle);
        }
    } else {
        overlayResult = -1000 - static_cast<int>(code);
        overlay = nullptr;
    }
    leftResult = rightResult = frameError = 0;
    errorText[0] = 0;
    return 0;
}

API int CALL MSCVR_GetEyeInfo(int eye, EyeInfo* info) {
    Lock lock;
    if (!initialized || !vrSystem || !info || eye < 0 || eye > 1) return -1;
    auto which = static_cast<vr::EVREye>(eye);
    auto matrix = vrSystem->GetEyeToHeadTransform(which);
    std::memcpy(info->eyeToHead.m, matrix.m, sizeof(info->eyeToHead.m));
    vrSystem->GetProjectionRaw(which, &info->left, &info->right, &info->top, &info->bottom);
    return 0;
}

API int CALL MSCVR_GetEyeProjection(int eye, float nearPlane, float farPlane, Matrix44* output) {
    Lock lock;
    if (!initialized || !vrSystem || !output || eye<0 || eye>1 || !std::isfinite(nearPlane) ||
        !std::isfinite(farPlane) || nearPlane<=0 || farPlane<=nearPlane) {
        error("Invalid runtime projection request."); return -1;
    }
    auto projection = vrSystem->GetProjectionMatrix(static_cast<vr::EVREye>(eye), nearPlane, farPlane);
    std::memcpy(output->m, projection.m, sizeof(output->m));
    return 0;
}

API int CALL MSCVR_GetRecommendedSize(int* width, int* height) {
    Lock lock;
    if (!vrSystem || !width || !height) return -1;
    uint32_t w = 0, h = 0;
    vrSystem->GetRecommendedRenderTargetSize(&w, &h);
    *width = static_cast<int>(w); *height = static_cast<int>(h);
    return 0;
}

API int CALL MSCVR_SetEyeTextures(void* left, void* right, int linear, int flip) {
    Lock lock;
    if (!initialized || queued) { error("Cannot change eye textures while a frame is pending."); return -1; }
    auto* l = textureFromUnity(left);
    auto* r = textureFromUnity(right);
    if (!l || !r) { release(l); release(r); error("Unity texture pointer is neither a D3D11 texture nor a shader resource view. Use -force-d3d11."); return -2; }
    D3D11_TEXTURE2D_DESC ld, rd;
    l->GetDesc(&ld); r->GetDesc(&rd);
    if (ld.SampleDesc.Count != 1 || rd.SampleDesc.Count != 1) {
        release(l); release(r); error("VR textures must have multisampling disabled."); return -3;
    }
    release(leftTexture); release(rightTexture);
    leftTexture = l; rightTexture = r;
    colorSpace = linear ? vr::EColorSpace_ColorSpace_Linear : vr::EColorSpace_ColorSpace_Gamma;
    flipEyes = flip != 0;
    return 0;
}

API int CALL MSCVR_SetHudTexture(void* pointer, int flip) {
    Lock lock;
    if (!initialized) return -1;
    auto* texture = pointer ? textureFromUnity(pointer) : nullptr;
    if (pointer && !texture) { error("Cannot obtain the D3D11 desktop-panel texture."); return -2; }
    release(hudTexture); hudTexture = texture; flipHud = flip != 0;
    return 0;
}

API int CALL MSCVR_BeginFrame(PoseInfo* pose) {
    // Wait before WaitGetPoses so the main thread cannot overtake Submit on
    // Unity's render thread. Never hold sessionLock while waiting on the fence.
    if (!fence(2000)) {
        error("Unity did not execute the native render callback within 2 seconds. Check both native DLLs are in mysummercar_Data/Plugins, then restart the game.");
        return -10;
    }
    Lock lock;
    if (!initialized || !vrSystem || !compositor || !pose) return -1;
    if (frameError) return frameError;
    if ((leftResult && leftResult != vr::EVRCompositorError_VRCompositorError_DoNotHaveFocus) ||
        (rightResult && rightResult != vr::EVRCompositorError_VRCompositorError_DoNotHaveFocus)) {
        std::snprintf(errorText, sizeof(errorText), "SteamVR Submit failed: left %d (%s), right %d (%s). DXGI 1.1 export bridge is active; keep MSCLookVR.log for the next fix.",
                      leftResult, compositorErrorName(leftResult), rightResult, compositorErrorName(rightResult));
        return -11;
    }
    vr::VREvent_t event;
    while (vrSystem->PollNextEvent(&event, static_cast<uint32_t>(sizeof(event)))) {
        if (event.eventType == vr::EVREventType_VREvent_Quit) {
            vrSystem->AcknowledgeQuit_Exiting();
            error("SteamVR requested that the VR session stop."); return -12;
        }
    }
    vr::TrackedDevicePose_t poses[vr::k_unMaxTrackedDeviceCount] = {};
    auto code = compositor->WaitGetPoses(poses, vr::k_unMaxTrackedDeviceCount, nullptr, 0);
    if (code != vr::EVRCompositorError_VRCompositorError_None && code != vr::EVRCompositorError_VRCompositorError_DoNotHaveFocus) {
        std::snprintf(errorText, sizeof(errorText), "SteamVR WaitGetPoses failed (%d).", static_cast<int>(code)); return -13;
    }
    auto& head = poses[vr::k_unTrackedDeviceIndex_Hmd];
    pose->valid = head.bDeviceIsConnected && head.bPoseIsValid;
    std::memcpy(pose->head.m, head.mDeviceToAbsoluteTracking.m, sizeof(pose->head.m));
    return 0;
}

API int CALL MSCVR_QueueFrame(int hudVisible, const Matrix34* renderPose, int discontinuity) {
    Lock lock;
    if (!initialized || queued || !leftTexture || !rightTexture) { error("VR frame is not ready to submit."); return -1; }
    if (!renderPose) { error("Missing pose for the rendered eye pair."); return -2; }
    for (float value : renderPose->m) if (!std::isfinite(value)) { error("Non-finite render pose."); return -3; }
    std::memcpy(trackingRenderPose.m, renderPose->m, sizeof(renderPose->m));
    frameDiscontinuity = discontinuity != 0;
    showHud = hudVisible != 0;
    queued = true;
    ResetEvent(frameDone);
    InterlockedIncrement(&requested);
    return 0;
}

API void __stdcall UnitySetGraphicsDevice(void*, int, int) {
    // Registration of this legacy export makes Unity 5.0 discover the plugin.
    // Texture COM interfaces supply the device independently of this callback.
}

API void __stdcall UnityRenderEvent(int eventId) {
    if (eventId != RenderEvent) return;
    InterlockedIncrement(&callbacks);
    Lock lock;
    if (!initialized || !queued) return;
    struct CompleteFrame {
        ~CompleteFrame() {
            queued = false;
            InterlockedExchange(&completed, InterlockedCompareExchange(&requested, 0, 0));
            SetEvent(frameDone);
        }
    } completeFrame;
    // Only the render thread may touch either D3D11 immediate context.
    // Unity's old device writes a resource opened from a modern DXGI 1.1
    // export device. Wait for that GPU write before giving the image to VR.
    if (!graphicsBridge->CopyFrame(leftTexture, rightTexture, showHud ? hudTexture : nullptr)) {
        error(graphicsBridge->LastError());
        frameError = -30;
        return;
    }
    vr::VRTextureBounds_t bounds = {0, flipEyes ? 1.0f : 0.0f, 1, flipEyes ? 0.0f : 1.0f};
    vr::VRTextureWithPose_t left = {graphicsBridge->Texture(0), vr::ETextureType_TextureType_DirectX, colorSpace, trackingRenderPose};
    vr::VRTextureWithPose_t right = {graphicsBridge->Texture(1), vr::ETextureType_TextureType_DirectX, colorSpace, trackingRenderPose};
    int flags = vr::EVRSubmitFlags_Submit_TextureWithPose;
    if (frameDiscontinuity) flags |= vr::EVRSubmitFlags_Submit_FrameDiscontinuty;
    leftResult = compositor->Submit(vr::EVREye_Eye_Left, reinterpret_cast<vr::Texture_t*>(&left), &bounds, static_cast<vr::EVRSubmitFlags>(flags));
    rightResult = compositor->Submit(vr::EVREye_Eye_Right, reinterpret_cast<vr::Texture_t*>(&right), &bounds, static_cast<vr::EVRSubmitFlags>(flags));
    if (overlay && overlayHandle != vr::k_ulOverlayHandleInvalid) {
        if (showHud && hudTexture) {
            vr::Texture_t hud = {graphicsBridge->Texture(2), vr::ETextureType_TextureType_DirectX, vr::EColorSpace_ColorSpace_Gamma};
            vr::VRTextureBounds_t hb = {0, flipHud ? 1.0f : 0.0f, 1, flipHud ? 0.0f : 1.0f};
            overlayResult = overlay->SetOverlayTexture(overlayHandle, &hud);
            overlay->SetOverlayTextureBounds(overlayHandle, &hb);
            if (!overlayResult) overlay->ShowOverlay(overlayHandle);
        } else overlay->HideOverlay(overlayHandle);
    }
    graphicsBridge->Submitted();
    compositor->PostPresentHandoff();
}

API int CALL MSCVR_GetOverlayError() { Lock lock; return overlayResult; }
API void CALL MSCVR_Stop() {
    fence(2000);
    Lock lock;
    closeSession();
}
