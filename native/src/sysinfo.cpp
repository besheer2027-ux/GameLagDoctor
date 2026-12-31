#include "sysinfo.h"

#include <psapi.h>
#include <vector>

namespace {

struct WindowSearch {
    std::vector<RunningApp> apps;
};

std::wstring ProcessNameForPid(unsigned pid) {
    HANDLE process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    if (!process) return std::wstring();
    wchar_t buffer[MAX_PATH * 2];
    DWORD size = static_cast<DWORD>(sizeof(buffer) / sizeof(buffer[0]));
    std::wstring name;
    if (QueryFullProcessImageNameW(process, 0, buffer, &size)) {
        std::wstring full(buffer, size);
        size_t slash = full.find_last_of(L"\\/");
        name = slash == std::wstring::npos ? full : full.substr(slash + 1);
    }
    CloseHandle(process);
    return name;
}

BOOL CALLBACK EnumWindowsProc(HWND window, LPARAM parameter) {
    auto* search = reinterpret_cast<WindowSearch*>(parameter);
    if (!IsWindowVisible(window)) return TRUE;
    if (GetWindow(window, GW_OWNER) != nullptr) return TRUE;

    wchar_t title[512];
    int length = GetWindowTextW(window, title, static_cast<int>(sizeof(title) / sizeof(title[0])));
    if (length <= 0) return TRUE;

    DWORD pid = 0;
    GetWindowThreadProcessId(window, &pid);
    if (pid == 0) return TRUE;

    RunningApp app;
    app.pid = pid;
    app.title.assign(title, static_cast<size_t>(length));
    app.name = ProcessNameForPid(pid);
    if (app.name.empty()) return TRUE;

    for (const auto& existing : search->apps) {
        if (existing.pid == app.pid) return TRUE;
    }
    search->apps.push_back(std::move(app));
    return TRUE;
}

std::wstring ReadRegistryString(HKEY root, const wchar_t* path, const wchar_t* name) {
    HKEY key = nullptr;
    if (RegOpenKeyExW(root, path, 0, KEY_READ | KEY_WOW64_64KEY, &key) != ERROR_SUCCESS) return std::wstring();
    wchar_t buffer[512];
    DWORD size = sizeof(buffer);
    DWORD type = 0;
    std::wstring result;
    if (RegQueryValueExW(key, name, nullptr, &type, reinterpret_cast<LPBYTE>(buffer), &size) == ERROR_SUCCESS &&
        (type == REG_SZ || type == REG_EXPAND_SZ)) {
        result.assign(buffer, size / sizeof(wchar_t));
        while (!result.empty() && result.back() == L'\0') result.pop_back();
    }
    RegCloseKey(key);
    return result;
}

ULONGLONG FileTimeToU64(const FILETIME& time) {
    ULARGE_INTEGER value;
    value.LowPart = time.dwLowDateTime;
    value.HighPart = time.dwHighDateTime;
    return value.QuadPart;
}

} // namespace

void SampleSystem(SystemSample& sample) {
    static ULONGLONG previousIdle = 0;
    static ULONGLONG previousKernel = 0;
    static ULONGLONG previousUser = 0;

    FILETIME idleTime{}, kernelTime{}, userTime{};
    if (GetSystemTimes(&idleTime, &kernelTime, &userTime)) {
        ULONGLONG idle = FileTimeToU64(idleTime);
        ULONGLONG kernel = FileTimeToU64(kernelTime);
        ULONGLONG user = FileTimeToU64(userTime);
        if (previousKernel != 0) {
            ULONGLONG idleDelta = idle - previousIdle;
            ULONGLONG kernelDelta = kernel - previousKernel;
            ULONGLONG userDelta = user - previousUser;
            ULONGLONG total = kernelDelta + userDelta;
            if (total > 0) {
                double busy = static_cast<double>(total - idleDelta);
                sample.cpuPercent = 100.0 * busy / static_cast<double>(total);
                if (sample.cpuPercent < 0) sample.cpuPercent = 0;
                if (sample.cpuPercent > 100) sample.cpuPercent = 100;
            }
        }
        previousIdle = idle;
        previousKernel = kernel;
        previousUser = user;
    }

    MEMORYSTATUSEX memory{};
    memory.dwLength = sizeof(memory);
    if (GlobalMemoryStatusEx(&memory)) {
        sample.memoryTotalMb = static_cast<double>(memory.ullTotalPhys) / (1024.0 * 1024.0);
        double availableMb = static_cast<double>(memory.ullAvailPhys) / (1024.0 * 1024.0);
        sample.memoryUsedMb = sample.memoryTotalMb - availableMb;
    }

    DWORD processes[4096];
    DWORD needed = 0;
    if (EnumProcesses(processes, sizeof(processes), &needed)) {
        sample.processCount = static_cast<int>(needed / sizeof(DWORD));
    }
    sample.valid = true;
}

double ReadDisplayRefreshHz() {
    DEVMODEW mode{};
    mode.dmSize = sizeof(mode);
    if (!EnumDisplaySettingsW(nullptr, ENUM_CURRENT_SETTINGS, &mode)) return 0;
    return static_cast<double>(mode.dmDisplayFrequency);
}

void SampleDevice(DeviceInfo& device) {
    device.cpu = ReadRegistryString(HKEY_LOCAL_MACHINE, L"HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0",
                                    L"ProcessorNameString");
    std::wstring product = ReadRegistryString(HKEY_LOCAL_MACHINE, L"SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion",
                                              L"ProductName");
    std::wstring build = ReadRegistryString(HKEY_LOCAL_MACHINE, L"SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion",
                                            L"CurrentBuild");
    device.os = product;
    if (!build.empty()) {
        if (!device.os.empty()) device.os += L"  ·  ";
        device.os += L"build " + build;
    }

    DISPLAY_DEVICEW display{};
    display.cb = sizeof(display);
    if (EnumDisplayDevicesW(nullptr, 0, &display, 0)) device.gpu = display.DeviceString;

    wchar_t machine[256];
    DWORD machineSize = static_cast<DWORD>(sizeof(machine) / sizeof(machine[0]));
    if (GetComputerNameW(machine, &machineSize)) device.machine.assign(machine, machineSize);

    SYSTEM_INFO info{};
    GetNativeSystemInfo(&info);
    device.threads = static_cast<int>(info.dwNumberOfProcessors);
    switch (info.wProcessorArchitecture) {
    case PROCESSOR_ARCHITECTURE_AMD64: device.architecture = L"x64"; break;
    case PROCESSOR_ARCHITECTURE_ARM64: device.architecture = L"ARM64"; break;
    case PROCESSOR_ARCHITECTURE_INTEL: device.architecture = L"x86"; break;
    default: device.architecture = L"—"; break;
    }

    DWORD length = 0;
    if (GetLogicalProcessorInformationEx(RelationProcessorCore, nullptr, &length) ||
        GetLastError() == ERROR_INSUFFICIENT_BUFFER) {
        std::vector<unsigned char> buffer(length);
        if (GetLogicalProcessorInformationEx(RelationProcessorCore,
                                             reinterpret_cast<PSYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX>(buffer.data()),
                                             &length)) {
            DWORD offset = 0;
            while (offset < length) {
                auto* entry = reinterpret_cast<PSYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX>(buffer.data() + offset);
                if (entry->Relationship == RelationProcessorCore) device.cores += 1;
                if (entry->Size == 0) break;
                offset += entry->Size;
            }
        }
    }

    MEMORYSTATUSEX memory{};
    memory.dwLength = sizeof(memory);
    if (GlobalMemoryStatusEx(&memory)) device.memoryGb = static_cast<double>(memory.ullTotalPhys) / (1024.0 * 1024.0 * 1024.0);

    device.valid = !device.cpu.empty();
}

std::vector<RunningApp> ListRunningApps() {
    WindowSearch search;
    EnumWindows(EnumWindowsProc, reinterpret_cast<LPARAM>(&search));
    return search.apps;
}
