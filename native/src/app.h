#pragma once

#include "common.h"
#include "frames.h"
#include "jobs.h"
#include "settings.h"
#include "sysinfo.h"
#include "ui.h"

class App {
public:
    static App& Instance();

    int Run(HINSTANCE instance, bool demo);

    // State the pages read. None of these call Windows.
    int Page() const { return page; }
    const Theme& CurrentTheme() const { return theme; }
    Ui& Surface() { return ui; }
    LiveSnapshot Snapshot() const { return frames.Snapshot(); }
    SystemSample System() const;
    DeviceInfo Device() const;
    const std::mutex& SystemLock() const { return systemLock; }
    double RefreshHz() const { return refreshHz.load(); }
    bool RefreshKnown() const { return refreshKnown.load(); }
    bool PresentMonFound() const { return presentMonFound.load(); }
    bool DemoMode() const { return demo; }

    void SetPage(int index);
    void ToggleCapture();
    void ToggleLanguage();
    void CycleTheme();

private:
    static LRESULT CALLBACK WndProc(HWND window, UINT message, WPARAM wParam, LPARAM lParam);
    LRESULT Handle(UINT message, WPARAM wParam, LPARAM lParam);
    bool CreateWindowOnly();
    void Paint();
    void Draw();
    void OnClick(const std::string& id);
    void RequestSystemSample();
    void RequestDeviceSample();
    void ApplyLanguage();
    void SaveGeometry();
    float DpiScale() const;
    void UpdateWindowTitle();

    HINSTANCE instance = nullptr;
    HWND window = nullptr;
    Ui ui;
    Settings settings;
    Theme theme;
    FrameCapture frames;
    Worker worker;
    SystemSample system;
    mutable std::mutex systemLock;
    DeviceInfo device;
    mutable std::mutex deviceLock;
    int page = 0;
    bool demo = false;
    std::atomic<bool> presentMonFound{ false };
    std::atomic<bool> refreshKnown{ false };
    std::atomic<double> refreshHz{ 0.0 };
    std::wstring executableDirectory;
    std::string hover;
    ULONGLONG lastSampleAt = 0;
};
