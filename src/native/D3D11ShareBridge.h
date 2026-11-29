// SPDX-License-Identifier: GPL-3.0-only
#pragma once
#include <d3d11.h>
#include <dxgi1_2.h>
#include <cstdio>
#include "BridgePolicy.h"

namespace mscvr_bridge {
static_assert(bridge_policy::SharedFormat(DXGI_FORMAT_R8G8B8A8_TYPELESS) == DXGI_FORMAT_R8G8B8A8_UNORM, "RGBA shared format policy matches the SDK");
static_assert(bridge_policy::SharedFormat(DXGI_FORMAT_B8G8R8A8_TYPELESS) == DXGI_FORMAT_B8G8R8A8_UNORM, "BGRA shared format policy matches the SDK");
template<class T> struct ComRef {
    T* p = nullptr;
    ComRef() = default;
    ComRef(const ComRef&) = delete;
    ComRef& operator=(const ComRef&) = delete;
    ~ComRef() { reset(); }
    void reset() { if (p) p->Release(); p = nullptr; }
    T** out() { reset(); return &p; }
    T* operator->() const { return p; }
};

class D3D11ShareBridge {
    struct Surface {
        ComRef<ID3D11Texture2D> output, unityView;
        UINT width = 0, height = 0;
        DXGI_FORMAT format = DXGI_FORMAT_UNKNOWN;
        void Reset() { unityView.reset(); output.reset(); width = height = 0; format = DXGI_FORMAT_UNKNOWN; }
    };
    ComRef<ID3D11Device> unityDevice, exportDevice;
    ComRef<ID3D11DeviceContext> unityContext, exportContext;
    ComRef<ID3D11Query> producerEvent, consumerEvent;
    Surface surfaces[3];
    bool consumerPending = false;
    char failure[768] = "", info[1024] = "";

    bool Fail(const char* operation, HRESULT hr) {
        std::snprintf(failure, sizeof(failure), "D3D11 share bridge: %s failed (HRESULT 0x%08lX).", operation, static_cast<unsigned long>(hr));
        return false;
    }

    bool WaitForGpu(ID3D11DeviceContext* context, ID3D11Query* query, const char* operation) {
        const ULONGLONG start = GetTickCount64();
        for (;;) {
            BOOL signaled = FALSE;
            HRESULT hr = context->GetData(query, &signaled, static_cast<UINT>(sizeof(signaled)), D3D11_ASYNC_GETDATA_DONOTFLUSH);
            const auto state = bridge_policy::ClassifyQuery(static_cast<int32_t>(hr), signaled);
            if (state == bridge_policy::QueryState::Complete) return true;
            if (state == bridge_policy::QueryState::Failure) return Fail(operation, hr);
            if (GetTickCount64() - start > 2000) return Fail(operation, HRESULT_FROM_WIN32(WAIT_TIMEOUT));
            SwitchToThread();
        }
    }

    bool Initialize(ID3D11Texture2D* source) {
        source->GetDevice(unityDevice.out());
        if (!unityDevice.p) return Fail("get Unity D3D11 device", E_POINTER);
        ComRef<IDXGIDevice> unityDxgi;
        HRESULT hr = unityDevice->QueryInterface(__uuidof(IDXGIDevice), reinterpret_cast<void**>(unityDxgi.out()));
        if (FAILED(hr)) return Fail("query Unity DXGI device", hr);
        ComRef<IDXGIAdapter> originalAdapter;
        hr = unityDxgi->GetAdapter(originalAdapter.out());
        if (FAILED(hr)) return Fail("get Unity GPU adapter", hr);
        DXGI_ADAPTER_DESC original = {};
        hr = originalAdapter->GetDesc(&original);
        if (FAILED(hr)) return Fail("read Unity GPU identity", hr);
        ComRef<IDXGIFactory1> originalFactory;
        const bool originalModern = SUCCEEDED(originalAdapter->GetParent(__uuidof(IDXGIFactory1), reinterpret_cast<void**>(originalFactory.out())));
        char name[256] = "";
        WideCharToMultiByte(CP_UTF8, 0, original.Description, -1, name, static_cast<int>(sizeof(name)), nullptr, nullptr);
        std::snprintf(info, sizeof(info), "Unity GPU %s; LUID %08lX:%08lX; Unity Factory1=%s; creating the export device.",
            name, static_cast<unsigned long>(original.AdapterLuid.HighPart), static_cast<unsigned long>(original.AdapterLuid.LowPart), originalModern ? "yes" : "no");

        // An adapter obtained from the old Unity factory retains that factory.
        // Re-enumerate through Factory1, matching the same physical GPU by LUID.
        ComRef<IDXGIFactory1> factory;
        hr = CreateDXGIFactory1(__uuidof(IDXGIFactory1), reinterpret_cast<void**>(factory.out()));
        if (FAILED(hr)) return Fail("CreateDXGIFactory1", hr);
        ComRef<IDXGIAdapter1> adapter;
        bool found = false;
        for (UINT index = 0; ; ++index) {
            hr = factory->EnumAdapters1(index, adapter.out());
            if (hr == DXGI_ERROR_NOT_FOUND) break;
            if (FAILED(hr)) return Fail("enumerate DXGI 1.1 adapters", hr);
            DXGI_ADAPTER_DESC1 candidate = {};
            hr = adapter->GetDesc1(&candidate);
            if (FAILED(hr)) return Fail("read export GPU identity", hr);
            if (bridge_policy::SameAdapter(original.AdapterLuid.LowPart, original.AdapterLuid.HighPart,
                                           candidate.AdapterLuid.LowPart, candidate.AdapterLuid.HighPart)) {
                found = true; break;
            }
        }
        if (!found) return Fail("find the same GPU through DXGI 1.1 (no adapter-zero fallback)", DXGI_ERROR_NOT_FOUND);
        const D3D_FEATURE_LEVEL levels[] = {D3D_FEATURE_LEVEL_11_0, D3D_FEATURE_LEVEL_10_1, D3D_FEATURE_LEVEL_10_0};
        D3D_FEATURE_LEVEL chosen = D3D_FEATURE_LEVEL_10_0;
        hr = D3D11CreateDevice(adapter.p, D3D_DRIVER_TYPE_UNKNOWN, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                               levels, 3, D3D11_SDK_VERSION, exportDevice.out(), &chosen, exportContext.out());
        if (FAILED(hr)) return Fail("create the DXGI 1.1 SteamVR export device", hr);
        ComRef<IDXGIDevice> exportDxgi;
        ComRef<IDXGIAdapter> exportAdapter;
        ComRef<IDXGIFactory1> exportFactory;
        hr = exportDevice->QueryInterface(__uuidof(IDXGIDevice), reinterpret_cast<void**>(exportDxgi.out()));
        if (SUCCEEDED(hr)) hr = exportDxgi->GetAdapter(exportAdapter.out());
        if (SUCCEEDED(hr)) hr = exportAdapter->GetParent(__uuidof(IDXGIFactory1), reinterpret_cast<void**>(exportFactory.out()));
        if (FAILED(hr)) return Fail("verify the export device really has a DXGI 1.1 parent", hr);
        unityDevice->GetImmediateContext(unityContext.out());
        if (!unityContext.p) return Fail("get Unity render-thread context", E_POINTER);
        D3D11_QUERY_DESC query = {D3D11_QUERY_EVENT, 0};
        hr = unityDevice->CreateQuery(&query, producerEvent.out());
        if (FAILED(hr)) return Fail("create GPU producer completion event", hr);
        hr = exportDevice->CreateQuery(&query, consumerEvent.out());
        if (FAILED(hr)) return Fail("create GPU consumer completion event", hr);
        std::snprintf(info, sizeof(info),
            "DXGI 1.1 shared-texture bridge; GPU %s; LUID %08lX:%08lX; Unity Factory1=%s, export Factory1=yes; export feature level 0x%X; GPU-copy completion fences enabled.",
            name, static_cast<unsigned long>(original.AdapterLuid.HighPart), static_cast<unsigned long>(original.AdapterLuid.LowPart),
            originalModern ? "yes" : "no", static_cast<unsigned int>(chosen));
        return true;
    }

    bool EnsureSurface(int index, ID3D11Texture2D* source) {
        ComRef<ID3D11Device> owner;
        source->GetDevice(owner.out());
        if (owner.p != unityDevice.p) return Fail("all input textures must belong to the Unity device", E_INVALIDARG);
        D3D11_TEXTURE2D_DESC desc = {};
        source->GetDesc(&desc);
        if (!desc.Width || !desc.Height || desc.MipLevels != 1 || desc.ArraySize != 1 || desc.SampleDesc.Count != 1)
            return Fail("source must be a single 2D image without MSAA or mipmaps", E_INVALIDARG);
        DXGI_FORMAT format = bridge_policy::SharedFormat(desc.Format);
        if (format == DXGI_FORMAT_UNKNOWN) {
            std::snprintf(failure, sizeof(failure), "D3D11 share bridge: unsupported input DXGI format %u (expected RGBA8/BGRA8).", static_cast<unsigned int>(desc.Format));
            return false;
        }
        Surface& surface = surfaces[index];
        if (surface.output.p && surface.width == desc.Width && surface.height == desc.Height && surface.format == format) return true;
        surface.Reset();
        desc.Format = format;
        desc.Usage = D3D11_USAGE_DEFAULT;
        desc.BindFlags = D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_RENDER_TARGET;
        desc.CPUAccessFlags = 0;
        desc.MiscFlags = D3D11_RESOURCE_MISC_SHARED;
        desc.SampleDesc.Quality = 0;
        HRESULT hr = exportDevice->CreateTexture2D(&desc, nullptr, surface.output.out());
        if (FAILED(hr)) return Fail("create a shareable texture on the export device", hr);
        ComRef<IDXGIResource> resource;
        hr = surface.output->QueryInterface(__uuidof(IDXGIResource), reinterpret_cast<void**>(resource.out()));
        HANDLE handle = nullptr;
        if (SUCCEEDED(hr)) hr = resource->GetSharedHandle(&handle);
        if (FAILED(hr) || !handle) return Fail("obtain the DXGI shared texture handle", FAILED(hr) ? hr : E_HANDLE);
        hr = unityDevice->OpenSharedResource(handle, __uuidof(ID3D11Texture2D), reinterpret_cast<void**>(surface.unityView.out()));
        // GetSharedHandle returns a resource-owned legacy handle, not an NT
        // handle: never pass it to CloseHandle.
        if (FAILED(hr)) return Fail("open the export texture on the Unity device", hr);
        surface.width = desc.Width; surface.height = desc.Height; surface.format = format;
        return true;
    }

public:
    D3D11ShareBridge() = default;
    D3D11ShareBridge(const D3D11ShareBridge&) = delete;
    D3D11ShareBridge& operator=(const D3D11ShareBridge&) = delete;
    const char* LastError() const { return failure; }
    const char* Info() const { return info; }
    ID3D11Texture2D* Texture(int index) const { return surfaces[index].output.p; }
    void Reset() {
        for (auto& surface : surfaces) surface.Reset();
        producerEvent.reset(); consumerEvent.reset();
        unityContext.reset(); exportContext.reset();
        unityDevice.reset(); exportDevice.reset(); consumerPending = false;
        info[0] = failure[0] = 0;
    }
    // Called only by UnityRenderEvent, never by a managed main-thread import.
    bool CopyFrame(ID3D11Texture2D* left, ID3D11Texture2D* right, ID3D11Texture2D* hud) {
        if (!left || !right) return Fail("missing eye image", E_POINTER);
        if (!exportDevice.p && !Initialize(left)) return false;
        if (consumerPending && !WaitForGpu(exportContext.p, consumerEvent.p, "wait for the previous VR texture read")) return false;
        consumerPending = false;
        if (!EnsureSurface(0, left) || !EnsureSurface(1, right) || (hud && !EnsureSurface(2, hud))) return false;
        unityContext->CopyResource(surfaces[0].unityView.p, left);
        unityContext->CopyResource(surfaces[1].unityView.p, right);
        if (hud) unityContext->CopyResource(surfaces[2].unityView.p, hud);
        unityContext->End(producerEvent.p);
        unityContext->Flush();
        return WaitForGpu(unityContext.p, producerEvent.p, "wait for the Unity-to-VR GPU copy");
    }
    void Submitted() {
        exportContext->End(consumerEvent.p);
        exportContext->Flush();
        consumerPending = true;
    }
};
}
