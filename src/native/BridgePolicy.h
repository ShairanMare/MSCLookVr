// SPDX-License-Identifier: GPL-3.0-only
#pragma once
#include <stdint.h>

namespace bridge_policy {
enum class QueryState { Pending, Complete, Failure };

inline QueryState ClassifyQuery(int32_t status, int signaled) {
    // S_FALSE is a successful HRESULT, but the GPU has not completed the copy.
    if (status == 0 && signaled) return QueryState::Complete;
    if (status == 0 || status == 1) return QueryState::Pending;
    return QueryState::Failure;
}

template<class Format> constexpr Format SharedFormat(Format source) {
    // DXGI RGBA8 and BGRA8 families. CopyResource preserves the bits; never
    // reinterpret RGBA as BGRA. Typeless/sRGB sources need a typed shared view.
    switch (static_cast<uint32_t>(source)) {
    case 27: case 28: case 29: return static_cast<Format>(28);
    case 87: case 90: case 91: return static_cast<Format>(87);
    default: return static_cast<Format>(0);
    }
}

inline bool SameAdapter(uint32_t lowA, int32_t highA, uint32_t lowB, int32_t highB) {
    return lowA == lowB && highA == highB;
}
}
