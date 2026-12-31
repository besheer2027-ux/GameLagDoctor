#pragma once

#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX

#include <windows.h>
#include <d2d1.h>
#include <dwrite.h>
#include <dwmapi.h>

#include <string>
#include <vector>
#include <deque>
#include <chrono>
#include <mutex>
#include <thread>
#include <atomic>
#include <functional>
#include <algorithm>
#include <cmath>
#include <cstdio>

#define GLD_APP_NAME L"GameLagDoctor"
#define GLD_VERSION L"2.0.0-native.1"
#define GLD_WM_JOB (WM_APP + 1)

struct Rect {
    float x = 0, y = 0, w = 0, h = 0;
    bool Contains(float px, float py) const {
        return px >= x && py >= y && px < x + w && py < y + h;
    }
    Rect Inset(float d) const { return Rect{ x + d, y + d, w - 2 * d, h - 2 * d }; }
};

inline D2D1_RECT_F ToD2D(const Rect& r) {
    return D2D1::RectF(r.x, r.y, r.x + r.w, r.y + r.h);
}

inline D2D1_COLOR_F Rgb(unsigned r, unsigned g, unsigned b, float a = 1.0f) {
    return D2D1::ColorF(r / 255.0f, g / 255.0f, b / 255.0f, a);
}

std::wstring FormatNumber(double value, int decimals);

// Wraps a left-to-right value (a number with a unit, a version) in an isolate so it does not
// reorder when it sits inside an Arabic sentence.
std::wstring LtrText(const std::wstring& value);
std::wstring FormatInt(long long value);
