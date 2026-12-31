#include "app.h"
#include "pages.h"

#include <atomic>
#include <windowsx.h>

namespace {

constexpr int kSidebarWidth = 248;
constexpr int kHeaderHeight = 118;
constexpr int kContentPadding = 28;

std::atomic<bool> gCapturePending{ false };

const wchar_t* kWindowClass = L"GameLagDoctorNativeWindow";

} // namespace

App& App::Instance() {
    static App app;
    return app;
}

float App::DpiScale() const {
    UINT dpi = GetDpiForWindow(window);
    if (dpi == 0) dpi = 96;
    return static_cast<float>(dpi) / 96.0f;
}

bool App::CreateWindowOnly() {
    WNDCLASSEXW windowClass{};
    windowClass.cbSize = sizeof(windowClass);
    windowClass.style = CS_HREDRAW | CS_VREDRAW;
    windowClass.lpfnWndProc = &App::WndProc;
    windowClass.hInstance = instance;
    windowClass.hCursor = LoadCursorW(nullptr, IDC_ARROW);
    windowClass.hbrBackground = nullptr;
    windowClass.lpszClassName = kWindowClass;
    windowClass.hIcon = LoadIconW(instance, MAKEINTRESOURCEW(1));
    windowClass.hIconSm = windowClass.hIcon;
    if (!RegisterClassExW(&windowClass)) return false;

    int width = 1280;
    int height = 820;
    int x = CW_USEDEFAULT;
    int y = CW_USEDEFAULT;
    if (settings.HasWindow()) {
        width = settings.WindowW();
        height = settings.WindowH();
        x = settings.WindowX();
        y = settings.WindowY();
    }

    window = CreateWindowExW(0, kWindowClass, GLD_APP_NAME, WS_OVERLAPPEDWINDOW, x, y, width, height, nullptr,
                             nullptr, instance, this);
    if (!window) return false;

    BOOL darkTitle = theme.dark ? TRUE : FALSE;
    DwmSetWindowAttribute(window, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, &darkTitle, sizeof(darkTitle));
    return true;
}

int App::Run(HINSTANCE hInstance, bool demoMode) {
    instance = hInstance;
    demo = demoMode;

    CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED | COINIT_DISABLE_OLE1DDE);

    wchar_t modulePath[MAX_PATH * 2];
    DWORD length = GetModuleFileNameW(nullptr, modulePath, static_cast<DWORD>(sizeof(modulePath) / sizeof(wchar_t)));
    if (length > 0) {
        std::wstring full(modulePath, length);
        size_t slash = full.find_last_of(L"\\/");
        executableDirectory = slash == std::wstring::npos ? std::wstring() : full.substr(0, slash);
    }
    frames.SetExecutableDirectory(executableDirectory);

    settings.Load();
    SetEnglish(settings.English());
    theme = MakeTheme(settings.ThemeMode());
    page = settings.LastPage();

    if (!CreateWindowOnly()) return 1;
    if (!ui.Create(window)) return 1;
    ShowWindow(window, SW_SHOW);
    UpdateWindow(window);

    presentMonFound = frames.PresentMonExists();
    worker.Start(window);

    // Everything that asks Windows for something runs on the worker, including the first look at
    // the display and the first system sample.
    worker.Post([this] {
        refreshHz = ReadDisplayRefreshHz();
        refreshKnown = refreshHz > 0;
    });
    RequestSystemSample();
    RequestDeviceSample();

    SetTimer(window, 1, 33, nullptr);

    if (demo) {
        // Self-test: the same capture path with generated frames, so the page can be checked on a
        // machine that has no game running.
        ToggleCapture();
    }

    MSG message{};
    while (GetMessageW(&message, nullptr, 0, 0) > 0) {
        TranslateMessage(&message);
        DispatchMessageW(&message);
    }

    worker.Stop();
    ui.Destroy();
    CoUninitialize();
    return 0;
}

SystemSample App::System() const {
    std::lock_guard<std::mutex> guard(systemLock);
    return system;
}

DeviceInfo App::Device() const {
    std::lock_guard<std::mutex> guard(deviceLock);
    return device;
}

void App::RequestDeviceSample() {
    worker.Post([this] {
        DeviceInfo read;
        SampleDevice(read);
        std::lock_guard<std::mutex> guard(deviceLock);
        device = read;
    });
}

void App::RequestSystemSample() {
    lastSampleAt = GetTickCount64();
    worker.Post([this] {
        SystemSample sample;
        SampleSystem(sample);
        std::lock_guard<std::mutex> guard(systemLock);
        system = sample;
    });
}

void App::SetPage(int index) {
    if (index < 0 || index > 8 || index == page) return;
    page = index;
    settings.SetLastPage(page);
    InvalidateRect(window, nullptr, FALSE);
}

void App::ToggleLanguage() {
    settings.SetEnglish(!IsEnglish());
    ApplyLanguage();
    InvalidateRect(window, nullptr, FALSE);
}

void App::ApplyLanguage() {
    SetEnglish(settings.English());
    ui.ResetTextFormats();
    UpdateWindowTitle();
}

void App::UpdateWindowTitle() {
    std::wstring title = GLD_APP_NAME;
    title += L" — ";
    title += T(PageTitle(page));
    SetWindowTextW(window, title.c_str());
}

void App::CycleTheme() {
    int next = (settings.ThemeMode() + 1) % 3;
    settings.SetThemeMode(next);
    theme = MakeTheme(next);
    BOOL darkTitle = theme.dark ? TRUE : FALSE;
    DwmSetWindowAttribute(window, 20, &darkTitle, sizeof(darkTitle));
    InvalidateRect(window, nullptr, FALSE);
}

void App::ToggleCapture() {
    if (gCapturePending.exchange(true)) return;
    bool running = frames.Running();
    if (running) {
        worker.Post([this] {
            frames.Stop();
            gCapturePending = false;
        });
    } else {
        worker.Post([this] {
            frames.Start(demo);
            gCapturePending = false;
        });
    }
    InvalidateRect(window, nullptr, FALSE);
}

void App::OnClick(const std::string& id) {
    if (id.empty()) return;
    if (id == "nav.home") SetPage(0);
    else if (id == "nav.device") {
        SetPage(1);
        RequestDeviceSample();
    }
    else if (id == "nav.diagnostics") SetPage(2);
    else if (id == "nav.live") SetPage(3);
    else if (id == "nav.boost") SetPage(4);
    else if (id == "nav.profiles") SetPage(5);
    else if (id == "nav.network") SetPage(6);
    else if (id == "nav.ai") SetPage(7);
    else if (id == "nav.security") SetPage(8);
    else if (id == "live.toggle") ToggleCapture();
    else if (id == "header.language") ToggleLanguage();
    else if (id == "header.theme") CycleTheme();
}

void App::SaveGeometry() {
    if (!window || IsIconic(window) || IsZoomed(window)) return;
    RECT rect{};
    if (!GetWindowRect(window, &rect)) return;
    settings.SaveWindow(rect.left, rect.top, rect.right - rect.left, rect.bottom - rect.top);
}

void App::Paint() {
    PAINTSTRUCT paint{};
    HDC dc = BeginPaint(window, &paint);
    RECT client{};
    GetClientRect(window, &client);
    float width = static_cast<float>(client.right);
    float height = static_cast<float>(client.bottom);
    if (ui.BeginFrame(theme, !IsEnglish(), DpiScale(), width, height)) {
        Draw();
        ui.EndFrame();
    }
    EndPaint(window, &paint);
    (void)dc;
}

void App::Draw() {
    RECT client{};
    GetClientRect(window, &client);
    float scale = DpiScale();
    float width = static_cast<float>(client.right) / scale;
    float height = static_cast<float>(client.bottom) / scale;
    bool rtl = !IsEnglish();

    Rect sidebar = rtl ? Rect{ width - kSidebarWidth, 0, kSidebarWidth, height }
                       : Rect{ 0, 0, kSidebarWidth, height };
    ui.FillRect(sidebar, theme.sideBg);

    // Brand block
    Rect badge{ sidebar.x + (rtl ? sidebar.w - 18 - 42 : 18), 20, 42, 42 };
    ui.GradientBadge(badge, 12.0f, Rgb(63, 151, 255), Rgb(77, 100, 238));
    ui.Text(badge, L"G", 22.0f, Rgb(255, 255, 255), 700, TextAlign::Center);

    // The badge sits on the leading edge, so in Arabic it moves to the right and the text keeps
    // clear of it instead of running underneath.
    Rect brandText = rtl ? Rect{ sidebar.x + 14, 18, sidebar.w - 88, 26 } : Rect{ sidebar.x + 70, 18, sidebar.w - 84, 26 };
    ui.Text(brandText, GLD_APP_NAME, 16.0f, theme.text, 700, rtl ? TextAlign::Trailing : TextAlign::Leading);
    Rect brandSub = rtl ? Rect{ sidebar.x + 14, 44, sidebar.w - 88, 20 } : Rect{ sidebar.x + 70, 44, sidebar.w - 84, 20 };
    ui.Text(brandSub, T(Str::AppTagline), 11.5f, theme.muted, 400, rtl ? TextAlign::Trailing : TextAlign::Leading);

    // Navigation
    float navTop = 92.0f;
    float navHeight = 40.0f;
    for (int i = 0; i < 9; ++i) {
        Rect item{ sidebar.x + 12, navTop + i * (navHeight + 4), sidebar.w - 24, navHeight };
        ui.NavItem(PageId(i), item, T(PageTitle(i)), i, page == i);
    }

    // Sidebar footer
    Rect footer{ sidebar.x + 18, height - 46, sidebar.w - 36, 20 };
    ui.Text(footer, std::wstring(T(Str::NativeBuild)) + L"  ·  " + LtrText(GLD_VERSION), 11.0f, theme.muted, 400,
            TextAlign::Leading, false, true);

    // Header
    float contentX = rtl ? kContentPadding : static_cast<float>(kSidebarWidth) + kContentPadding;
    float contentWidth = width - kSidebarWidth - kContentPadding * 2;
    Rect title{ contentX, 26, contentWidth, 44 };
    ui.Text(title, T(PageTitle(page)), 28.0f, theme.text, 700, TextAlign::Leading);
    Rect subtitle{ contentX, 68, contentWidth, 24 };
    ui.Text(subtitle, T(PageSubtitle(page)), 12.5f, theme.muted, 400, TextAlign::Leading);

    // Header controls, on the trailing side
    float pillY = 34.0f;
    Rect themePill;
    Rect languagePill;
    if (rtl) {
        themePill = Rect{ contentX, pillY, 104, 32 };
        languagePill = Rect{ contentX + 112, pillY, 104, 32 };
    } else {
        themePill = Rect{ contentX + contentWidth - 104, pillY, 104, 32 };
        languagePill = Rect{ contentX + contentWidth - 220, pillY, 104, 32 };
    }
    Str themeLabel = settings.ThemeMode() == 1 ? Str::ThemeLight
                    : settings.ThemeMode() == 2 ? Str::ThemeComfort
                                                : Str::ThemeDark;
    ui.Pill("header.theme", themePill, T(themeLabel));
    ui.Pill("header.language", languagePill, T(Str::LanguagePill));

    Rect content{ contentX, kHeaderHeight, contentWidth, height - kHeaderHeight - 24 };
    if (content.h > 80) DrawPage(ui, *this, content);
}

LRESULT CALLBACK App::WndProc(HWND window, UINT message, WPARAM wParam, LPARAM lParam) {
    App* self = nullptr;
    if (message == WM_NCCREATE) {
        auto* create = reinterpret_cast<CREATESTRUCTW*>(lParam);
        self = reinterpret_cast<App*>(create->lpCreateParams);
        SetWindowLongPtrW(window, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(self));
        self->window = window;
    } else {
        self = reinterpret_cast<App*>(GetWindowLongPtrW(window, GWLP_USERDATA));
    }
    if (self) return self->Handle(message, wParam, lParam);
    return DefWindowProcW(window, message, wParam, lParam);
}

LRESULT App::Handle(UINT message, WPARAM wParam, LPARAM lParam) {
    switch (message) {
    case WM_PAINT:
        Paint();
        return 0;

    case WM_ERASEBKGND:
        return 1;

    case WM_SIZE:
        // The render target follows the client size on the next frame; nothing here blocks.
        InvalidateRect(window, nullptr, FALSE);
        return 0;

    case WM_DPICHANGED: {
        RECT* suggested = reinterpret_cast<RECT*>(lParam);
        if (suggested) {
            SetWindowPos(window, nullptr, suggested->left, suggested->top, suggested->right - suggested->left,
                         suggested->bottom - suggested->top, SWP_NOZORDER | SWP_NOACTIVATE);
        }
        return 0;
    }

    case WM_MOUSEMOVE: {
        float scale = DpiScale();
        std::string id = ui.HitTest(static_cast<float>(GET_X_LPARAM(lParam)) / scale,
                                    static_cast<float>(GET_Y_LPARAM(lParam)) / scale);
        if (id != hover) {
            hover = id;
            ui.SetHover(id);
            InvalidateRect(window, nullptr, FALSE);
        }
        TRACKMOUSEEVENT track{};
        track.cbSize = sizeof(track);
        track.dwFlags = TME_LEAVE;
        track.hwndTrack = window;
        TrackMouseEvent(&track);
        return 0;
    }

    case WM_MOUSELEAVE:
        if (!hover.empty()) {
            hover.clear();
            ui.SetHover(std::string());
            InvalidateRect(window, nullptr, FALSE);
        }
        return 0;

    case WM_SETCURSOR: {
        if (LOWORD(lParam) == HTCLIENT && !hover.empty()) {
            SetCursor(LoadCursorW(nullptr, IDC_HAND));
            return TRUE;
        }
        break;
    }

    case WM_LBUTTONUP: {
        float scale = DpiScale();
        std::string id = ui.HitTest(static_cast<float>(GET_X_LPARAM(lParam)) / scale,
                                    static_cast<float>(GET_Y_LPARAM(lParam)) / scale);
        OnClick(id);
        return 0;
    }

    case WM_TIMER:
        if (wParam == 1) {
            bool capturing = frames.Running();
            if (capturing) InvalidateRect(window, nullptr, FALSE);
            if (GetTickCount64() - lastSampleAt > 2000) RequestSystemSample();
            static ULONGLONG lastSlowRepaint = 0;
            if (!capturing && GetTickCount64() - lastSlowRepaint > 1000) {
                lastSlowRepaint = GetTickCount64();
                InvalidateRect(window, nullptr, FALSE);
            }
        }
        return 0;

    case GLD_WM_JOB:
        InvalidateRect(window, nullptr, FALSE);
        return 0;

    case WM_CLOSE:
        SaveGeometry();
        DestroyWindow(window);
        return 0;

    case WM_DESTROY:
        KillTimer(window, 1);
        frames.Stop();
        PostQuitMessage(0);
        return 0;

    default:
        break;
    }
    return DefWindowProcW(window, message, wParam, lParam);
}
