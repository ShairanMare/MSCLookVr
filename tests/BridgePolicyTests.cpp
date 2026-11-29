// SPDX-License-Identifier: GPL-3.0-only
#include "../src/native/BridgePolicy.h"
#include <cstdio>
#include <cstdlib>
#include <initializer_list>

static void require(bool value, const char* message) {
    if (!value) { std::fprintf(stderr, "FAIL %s\n", message); std::exit(1); }
}
int main() {
    using namespace bridge_policy;
    require(ClassifyQuery(1, 0) == QueryState::Pending, "S_FALSE must never authorize a cross-device read");
    require(ClassifyQuery(1, 1) == QueryState::Pending, "S_FALSE remains pending even if stale output is nonzero");
    require(ClassifyQuery(0, 0) == QueryState::Pending, "unsignaled event remains pending");
    require(ClassifyQuery(0, 1) == QueryState::Complete, "S_OK and a signaled event authorize the read");
    std::puts("PASS GPU-event completion distinguishes S_FALSE from S_OK");
    require(ClassifyQuery(static_cast<int32_t>(0x887A0005u), 1) == QueryState::Failure, "device removal stops the copy");
    require(ClassifyQuery(static_cast<int32_t>(0x80004005u), 1) == QueryState::Failure, "failed HRESULT cannot use stale event data");
    require(ClassifyQuery(258, 1) == QueryState::Failure, "unexpected positive status does not complete the copy");
    std::puts("PASS failed/device-removed/unexpected GPU-event results fail closed");
    for (uint32_t format : {27u, 28u, 29u}) require(SharedFormat(format) == 28u, "RGBA family stays RGBA");
    for (uint32_t format : {87u, 90u, 91u}) require(SharedFormat(format) == 87u, "BGRA family stays BGRA");
    for (uint32_t format : {0u, 2u, 10u, 45u, 88u}) require(SharedFormat(format) == 0u, "unsupported formats are rejected");
    std::puts("PASS share formats remove typeless/sRGB views while preserving byte order");
    require(SameAdapter(7, -2, 7, -2), "same full GPU LUID matches");
    require(!SameAdapter(7, -2, 7, -1), "high LUID part cannot be ignored");
    require(!SameAdapter(7, -2, 8, -2), "low LUID part cannot be ignored");
    std::puts("PASS adapter matching compares both LUID fields");
    std::puts("4 native policy test groups; 0 failed. No GPU calls executed by these tests.");
}
