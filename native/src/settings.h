#pragma once

#include "common.h"

// Per-user preferences, kept in the same registry key the C# build uses
// (HKCU\Software\GameLagDoctor) so a person switching builds keeps their language, theme and
// saved number instead of being asked again.
class Settings {
public:
    void Load();
    void SaveWindow(int x, int y, int w, int h);
    bool HasWindow() const { return hasWindow; }
    int WindowX() const { return winX; }
    int WindowY() const { return winY; }
    int WindowW() const { return winW; }
    int WindowH() const { return winH; }

    bool English() const { return english; }
    void SetEnglish(bool value);

    int ThemeMode() const { return themeMode; }
    void SetThemeMode(int value);

    int LastPage() const { return lastPage; }
    void SetLastPage(int value);

private:
    static std::wstring ReadString(const wchar_t* name);
    static void WriteString(const wchar_t* name, const std::wstring& value);

    bool english = true;
    int themeMode = 0;
    int lastPage = 0;
    bool hasWindow = false;
    int winX = 0, winY = 0, winW = 0, winH = 0;
};
