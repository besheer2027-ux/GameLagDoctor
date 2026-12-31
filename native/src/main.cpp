#include "app.h"

#include <shellapi.h>
#include <cwchar>

namespace {

bool AlreadyRunning() {
    HANDLE mutex = CreateMutexW(nullptr, TRUE, L"Local\\GameLagDoctorNativeSingleInstance");
    if (!mutex) return false;
    if (GetLastError() == ERROR_ALREADY_EXISTS) {
        CloseHandle(mutex);
        return true;
    }
    // The handle is intentionally kept for the life of the process; closing it would release the
    // single-instance claim.
    return false;
}

bool HasDemoFlag() {
    int count = 0;
    LPWSTR* arguments = CommandLineToArgvW(GetCommandLineW(), &count);
    if (!arguments) return false;
    bool demo = false;
    for (int i = 1; i < count; ++i) {
        if (_wcsicmp(arguments[i], L"--demo") == 0) demo = true;
    }
    LocalFree(arguments);
    return demo;
}

} // namespace

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE, LPWSTR, int) {
    if (AlreadyRunning()) return 0;
    return App::Instance().Run(instance, HasDemoFlag());
}
