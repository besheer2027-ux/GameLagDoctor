#pragma once

#include "common.h"

enum class CaptureState { Idle, Starting, Waiting, Capturing, Failed };

struct FramePoint {
    double sessionMs = 0;
    double frameTimeMs = 0;
};

// Everything the live page shows at one moment, copied out under a lock so drawing never waits
// on the capture thread.
struct LiveSnapshot {
    CaptureState state = CaptureState::Idle;
    std::wstring application;
    unsigned pid = 0;
    long long frameCount = 0;
    double fps = 0;
    double smoothedFps = 0;
    double onePercentLow = 0;
    double pointOnePercentLow = 0;
    double averageFrameTime = 0;
    double worstFrameTime = 0;
    double secondsSinceLastFrame = 1.0e9;
    std::vector<FramePoint> recent;
    bool demo = false;
};

// Runs the bundled PresentMon console application and turns its frame stream into numbers.
// PresentMon reports MsBetweenPresents (the time since the previous present), so the session
// clock is a running sum of that column, and the frame rate over a window is the frame count in
// that window over the window's own duration. The lows come from the frametime distribution: the
// 1% low is the frame rate of the slowest 1% of frames, never an average of averages.
class FrameCapture {
public:
    void SetExecutableDirectory(const std::wstring& directory);
    bool PresentMonExists() const;
    void Start(bool demo);
    void Stop();
    LiveSnapshot Snapshot() const;
    bool Running() const { return running.load(); }

private:
    void RunReal();
    void RunDemo();
    void Feed(double frameTimeMs, const std::wstring& application, unsigned pid);
    void ParseLine(const std::string& line);
    void ReadHeader(const std::vector<std::string>& fields);
    void Reset();
    void Finish(CaptureState finalState);

    mutable std::mutex lock;
    std::wstring directory;
    std::thread thread;
    std::atomic<bool> running{ false };
    std::atomic<bool> stopRequested{ false };
    HANDLE process = nullptr;
    HANDLE pipeRead = nullptr;

    // Capture-thread state, guarded by lock when published.
    CaptureState state = CaptureState::Idle;
    std::wstring application;
    unsigned pid = 0;
    long long frameCount = 0;
    double sessionMs = 0;
    double windowFps = 0;
    double smoothedFps = 0;
    double onePercentLow = 0;
    double pointOnePercentLow = 0;
    double averageFrameTime = 0;
    double worstFrameTime = 0;
    bool demoMode = false;
    std::chrono::steady_clock::time_point lastFrameAt{};
    std::vector<int> histogram;              // 0.5 ms buckets, 0..3000 ms
    std::deque<FramePoint> window;           // last three seconds, by PresentMon's own clock
    std::deque<FramePoint> chart;            // what the chart draws

    // CSV column positions, discovered from PresentMon's header line.
    int applicationColumn = -1;
    int processColumn = -1;
    int frameTimeColumn = -1;
    bool headerSeen = false;
};
