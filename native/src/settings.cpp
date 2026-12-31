#include "settings.h"

#include <cstdlib>
#include <cwchar>

namespace {
const wchar_t* kRootKey = L"Software\\GameLagDoctor";
}

std::wstring Settings::ReadString(const wchar_t* name) {
    HKEY key = nullptr;
    if (RegOpenKeyExW(HKEY_CURRENT_USER, kRootKey, 0, KEY_READ, &key) != ERROR_SUCCESS) return std::wstring();
    wchar_t buffer[512];
    DWORD size = sizeof(buffer);
    DWORD type = 0;
    std::wstring result;
    if (RegQueryValueExW(key, name, nullptr, &type, reinterpret_cast<LPBYTE>(buffer), &size) == ERROR_SUCCESS &&
        (type == REG_SZ || type == REG_EXPAND_SZ) && size >= sizeof(wchar_t)) {
        result.assign(buffer, size / sizeof(wchar_t));
        while (!result.empty() && result.back() == L'\0') result.pop_back();
    }
    RegCloseKey(key);
    return result;
}

void Settings::WriteString(const wchar_t* name, const std::wstring& value) {
    HKEY key = nullptr;
    if (RegCreateKeyExW(HKEY_CURRENT_USER, kRootKey, 0, nullptr, 0, KEY_WRITE, nullptr, &key, nullptr) != ERROR_SUCCESS) return;
    RegSetValueExW(key, name, 0, REG_SZ, reinterpret_cast<const BYTE*>(value.c_str()),
                   static_cast<DWORD>((value.size() + 1) * sizeof(wchar_t)));
    RegCloseKey(key);
}

void Settings::Load() {
    std::wstring language = ReadString(L"Language");
    english = language != L"ar-EG";

    std::wstring theme = ReadString(L"Theme");
    if (theme == L"light") themeMode = 1;
    else if (theme == L"comfort") themeMode = 2;
    else themeMode = 0;

    std::wstring page = ReadString(L"NativeLastPage");
    if (!page.empty()) {
        int value = _wtoi(page.c_str());
        if (value >= 0 && value < 9) lastPage = value;
    }

    std::wstring geometry = ReadString(L"NativeWindow");
    int x = 0, y = 0, w = 0, h = 0;
    if (swscanf(geometry.c_str(), L"%d,%d,%d,%d", &x, &y, &w, &h) == 4 && w >= 900 && h >= 600) {
        hasWindow = true;
        winX = x; winY = y; winW = w; winH = h;
    }
}

void Settings::SaveWindow(int x, int y, int w, int h) {
    wchar_t buffer[64];
    swprintf(buffer, 64, L"%d,%d,%d,%d", x, y, w, h);
    WriteString(L"NativeWindow", buffer);
}

void Settings::SetEnglish(bool value) {
    english = value;
    WriteString(L"Language", value ? L"en-US" : L"ar-EG");
}

void Settings::SetThemeMode(int value) {
    themeMode = value;
    const wchar_t* name = value == 1 ? L"light" : (value == 2 ? L"comfort" : L"dark");
    WriteString(L"Theme", name);
}

void Settings::SetLastPage(int value) {
    lastPage = value;
    wchar_t buffer[16];
    swprintf(buffer, 16, L"%d", value);
    WriteString(L"NativeLastPage", buffer);
}
