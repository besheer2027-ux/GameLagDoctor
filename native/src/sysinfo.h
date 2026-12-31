#pragma once

#include "common.h"

struct SystemSample {
    double cpuPercent = 0;
    double memoryUsedMb = 0;
    double memoryTotalMb = 0;
    int processCount = 0;
    bool valid = false;
};

struct RunningApp {
    std::wstring name;
    std::wstring title;
    unsigned pid = 0;
};

// Everything here blocks. It is called from the worker thread only, never from the window.
void SampleSystem(SystemSample& sample);
double ReadDisplayRefreshHz();

// One pass over the window list, then one process-name query per window that survives the
// filter. The C# build asked Windows for MainWindowHandle once per process, which walks the
// window list once per process and is what made selection stall the whole machine; this is the
// single-pass replacement.
std::vector<RunningApp> ListRunningApps();
