#include "frames.h"

#include <chrono>
#include <cstring>
#include <cstdlib>

namespace {

constexpr double kWindowMs = 1000.0;
constexpr double kKeepMs = 3000.0;
constexpr size_t kChartPoints = 900;
constexpr double kBucketMs = 0.5;
constexpr int kBucketCount = 6000;   // 0..3000 ms

std::vector<std::string> SplitCsv(const std::string& line) {
    std::vector<std::string> fields;
    std::string current;
    bool quoted = false;
    for (size_t i = 0; i < line.size(); ++i) {
        char c = line[i];
        if (quoted) {
            if (c == '"') {
                if (i + 1 < line.size() && line[i + 1] == '"') {
                    current.push_back('"');
                    ++i;
                } else {
                    quoted = false;
                }
            } else {
                current.push_back(c);
            }
        } else if (c == '"') {
            quoted = true;
        } else if (c == ',') {
            fields.push_back(current);
            current.clear();
        } else if (c != '\r') {
            current.push_back(c);
        }
    }
    fields.push_back(current);
    return fields;
}

std::wstring Widen(const std::string& value) {
    if (value.empty()) return std::wstring();
    int needed = MultiByteToWideChar(CP_UTF8, 0, value.c_str(), static_cast<int>(value.size()), nullptr, 0);
    if (needed <= 0) return std::wstring();
    std::wstring result(static_cast<size_t>(needed), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, value.c_str(), static_cast<int>(value.size()), &result[0], needed);
    return result;
}

std::string Trim(const std::string& value) {
    size_t start = value.find_first_not_of(" \t\r\n\"");
    if (start == std::string::npos) return std::string();
    size_t end = value.find_last_not_of(" \t\r\n\"");
    return value.substr(start, end - start + 1);
}

double FpsAtPercentile(const std::vector<int>& histogram, long long total, double percentile) {
    if (total <= 0) return 0;
    long long target = static_cast<long long>(total * percentile);
    if (target < 1) target = 1;
    long long seen = 0;
    for (int bucket = kBucketCount - 1; bucket >= 0; --bucket) {
        seen += histogram[static_cast<size_t>(bucket)];
        if (seen >= target) {
            double frameTime = (bucket + 0.5) * kBucketMs;
            if (frameTime <= 0) return 0;
            return 1000.0 / frameTime;
        }
    }
    return 0;
}

} // namespace

void FrameCapture::SetExecutableDirectory(const std::wstring& path) { directory = path; }

bool FrameCapture::PresentMonExists() const {
    if (directory.empty()) return false;
    std::wstring full = directory + L"\\PresentMon.exe";
    DWORD attributes = GetFileAttributesW(full.c_str());
    return attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_DIRECTORY) == 0;
}

void FrameCapture::Reset() {
    state = CaptureState::Starting;
    application.clear();
    pid = 0;
    frameCount = 0;
    sessionMs = 0;
    windowFps = 0;
    smoothedFps = 0;
    onePercentLow = 0;
    pointOnePercentLow = 0;
    averageFrameTime = 0;
    worstFrameTime = 0;
    histogram.assign(kBucketCount, 0);
    window.clear();
    chart.clear();
    headerSeen = false;
    applicationColumn = -1;
    processColumn = -1;
    frameTimeColumn = -1;
}

void FrameCapture::Start(bool demo) {
    Stop();
    {
        std::lock_guard<std::mutex> guard(lock);
        Reset();
        demoMode = demo;
        lastFrameAt = std::chrono::steady_clock::now();
    }
    stopRequested = false;
    running = true;
    if (demo) {
        thread = std::thread([this] { RunDemo(); });
    } else {
        thread = std::thread([this] { RunReal(); });
    }
}

void FrameCapture::Stop() {
    stopRequested = true;
    if (process) {
        TerminateProcess(process, 0);
    }
    if (thread.joinable()) thread.join();
    if (process) {
        CloseHandle(process);
        process = nullptr;
    }
    if (pipeRead) {
        CloseHandle(pipeRead);
        pipeRead = nullptr;
    }
    running = false;
    Finish(CaptureState::Idle);
}

void FrameCapture::Finish(CaptureState finalState) {
    std::lock_guard<std::mutex> guard(lock);
    state = finalState;
}

LiveSnapshot FrameCapture::Snapshot() const {
    std::lock_guard<std::mutex> guard(lock);
    LiveSnapshot copy;
    copy.state = state;
    copy.application = application;
    copy.pid = pid;
    copy.frameCount = frameCount;
    copy.fps = windowFps;
    copy.smoothedFps = smoothedFps;
    copy.onePercentLow = onePercentLow;
    copy.pointOnePercentLow = pointOnePercentLow;
    copy.averageFrameTime = averageFrameTime;
    copy.worstFrameTime = worstFrameTime;
    copy.demo = demoMode;
    copy.recent.assign(chart.begin(), chart.end());
    auto now = std::chrono::steady_clock::now();
    copy.secondsSinceLastFrame =
        std::chrono::duration<double>(now - lastFrameAt).count();
    return copy;
}

void FrameCapture::Feed(double frameTimeMs, const std::wstring& app, unsigned processId) {
    if (frameTimeMs <= 0 || frameTimeMs > 3000) return;
    std::lock_guard<std::mutex> guard(lock);
    if (!app.empty()) {
        application = app;
        pid = processId;
    }
    sessionMs += frameTimeMs;
    ++frameCount;
    lastFrameAt = std::chrono::steady_clock::now();

    int bucket = static_cast<int>(frameTimeMs / kBucketMs);
    if (bucket < 0) bucket = 0;
    if (bucket >= kBucketCount) bucket = kBucketCount - 1;
    if (histogram.size() == static_cast<size_t>(kBucketCount)) histogram[static_cast<size_t>(bucket)] += 1;

    window.push_back(FramePoint{ sessionMs, frameTimeMs });
    while (!window.empty() && window.front().sessionMs < sessionMs - kKeepMs) window.pop_front();

    chart.push_back(FramePoint{ sessionMs, frameTimeMs });
    while (chart.size() > kChartPoints) chart.pop_front();

    // Frame rate over the last second, from the frame times themselves rather than from how fast
    // rows arrived: PresentMon writes in buffered bursts, so arrival time is not frame time.
    double windowStart = sessionMs - kWindowMs;
    double sum = 0;
    int count = 0;
    for (auto it = window.rbegin(); it != window.rend(); ++it) {
        if (it->sessionMs < windowStart) break;
        sum += it->frameTimeMs;
        ++count;
    }
    if (count > 0 && sum > 0) {
        windowFps = count * 1000.0 / sum;
        if (smoothedFps <= 0) smoothedFps = windowFps;
        else smoothedFps = smoothedFps * 0.75 + windowFps * 0.25;
        if (smoothedFps < 0) smoothedFps = 0;
    }

    onePercentLow = FpsAtPercentile(histogram, frameCount, 0.01);
    pointOnePercentLow = FpsAtPercentile(histogram, frameCount, 0.001);
    averageFrameTime = sessionMs / static_cast<double>(frameCount);
    if (frameTimeMs > worstFrameTime) worstFrameTime = frameTimeMs;

    if (state != CaptureState::Capturing) state = CaptureState::Capturing;
}

void FrameCapture::ReadHeader(const std::vector<std::string>& fields) {
    for (size_t i = 0; i < fields.size(); ++i) {
        std::string name = Trim(fields[i]);
        if (_stricmp(name.c_str(), "Application") == 0) applicationColumn = static_cast<int>(i);
        else if (_stricmp(name.c_str(), "ProcessID") == 0) processColumn = static_cast<int>(i);
        else if (_stricmp(name.c_str(), "MsBetweenPresents") == 0) frameTimeColumn = static_cast<int>(i);
    }
    headerSeen = applicationColumn >= 0 && frameTimeColumn >= 0;
}

void FrameCapture::ParseLine(const std::string& line) {
    if (line.empty()) return;
    std::vector<std::string> fields = SplitCsv(line);
    if (!headerSeen) {
        if (!fields.empty() && _stricmp(Trim(fields[0]).c_str(), "Application") == 0) ReadHeader(fields);
        return;
    }
    if (static_cast<int>(fields.size()) <= frameTimeColumn) return;
    double frameTime = atof(Trim(fields[frameTimeColumn]).c_str());
    std::wstring app;
    unsigned processId = 0;
    if (applicationColumn >= 0 && static_cast<int>(fields.size()) > applicationColumn) {
        app = Widen(Trim(fields[applicationColumn]));
    }
    if (processColumn >= 0 && static_cast<int>(fields.size()) > processColumn) {
        processId = static_cast<unsigned>(atoi(Trim(fields[processColumn]).c_str()));
    }
    Feed(frameTime, app, processId);
}

void FrameCapture::RunReal() {
    std::wstring exe = directory + L"\\PresentMon.exe";
    if (!PresentMonExists()) {
        Finish(CaptureState::Failed);
        running = false;
        return;
    }

    SECURITY_ATTRIBUTES security{};
    security.nLength = sizeof(security);
    security.bInheritHandle = TRUE;

    HANDLE readEnd = nullptr, writeEnd = nullptr;
    if (!CreatePipe(&readEnd, &writeEnd, &security, 1 << 20)) {
        Finish(CaptureState::Failed);
        running = false;
        return;
    }
    SetHandleInformation(readEnd, HANDLE_FLAG_INHERIT, 0);
    pipeRead = readEnd;

    // Same arguments the C# build uses: stdout only, no console stats, dropped presents removed,
    // and an existing session cleared so a stale capture cannot steal the frames.
    std::wstring commandLine = L"\"" + exe + L"\" --output_stdout --no_console_stats --exclude_dropped --stop_existing_session --session_name GameLagDoctorNative";

    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    startup.dwFlags = STARTF_USESTDHANDLES | STARTF_USESHOWWINDOW;
    startup.wShowWindow = SW_HIDE;
    startup.hStdOutput = writeEnd;
    startup.hStdError = writeEnd;
    startup.hStdInput = nullptr;

    PROCESS_INFORMATION info{};
    std::vector<wchar_t> mutableCommand(commandLine.begin(), commandLine.end());
    mutableCommand.push_back(L'\0');

    BOOL started = CreateProcessW(exe.c_str(), mutableCommand.data(), nullptr, nullptr, TRUE,
                                  CREATE_NO_WINDOW, nullptr, directory.c_str(), &startup, &info);
    CloseHandle(writeEnd);
    if (!started) {
        CloseHandle(readEnd);
        pipeRead = nullptr;
        Finish(CaptureState::Failed);
        running = false;
        return;
    }
    process = info.hProcess;
    CloseHandle(info.hThread);
    {
        std::lock_guard<std::mutex> guard(lock);
        if (state == CaptureState::Starting) state = CaptureState::Waiting;
    }

    std::string buffer;
    char chunk[8192];
    DWORD read = 0;
    while (!stopRequested) {
        BOOL ok = ReadFile(readEnd, chunk, sizeof(chunk), &read, nullptr);
        if (!ok || read == 0) break;
        for (DWORD i = 0; i < read; ++i) {
            char c = chunk[i];
            if (c == '\n') {
                ParseLine(buffer);
                buffer.clear();
            } else if (buffer.size() < 65536) {
                buffer.push_back(c);
            }
        }
    }
    if (!buffer.empty()) ParseLine(buffer);
    if (!stopRequested) Finish(CaptureState::Failed);
    running = false;
}

void FrameCapture::RunDemo() {
    // A generated frame stream, used only when the app is started with --demo so the same stats
    // path can be exercised on a machine without a game (and under a build machine's test run).
    {
        std::lock_guard<std::mutex> guard(lock);
        application = L"demo-presenter";
        pid = 0;
    }
    const double targetMs = 1000.0 / 165.0;
    double phase = 0;
    auto next = std::chrono::steady_clock::now();
    while (!stopRequested) {
        phase += 0.37;
        double jitter = std::sin(phase) * 0.55 + std::sin(phase * 3.1) * 0.25;
        double spike = (static_cast<int>(phase * 10) % 97 == 0) ? 14.0 : 0.0;
        double frameTime = targetMs + jitter + spike;
        Feed(frameTime, L"demo-presenter", 0);
        next += std::chrono::microseconds(static_cast<long long>(frameTime * 1000));
        std::this_thread::sleep_until(next);
    }
    running = false;
}
