#pragma once

#include "common.h"

// One worker thread for everything that talks to Windows: registry reads are cheap, but process
// enumeration, window enumeration, PresentMon startup and drive or display queries are not, and
// none of them may run on the thread that draws the window. Jobs run in order on the worker and
// report completion by posting a message to the window, never by blocking it.
class Worker {
public:
    void Start(HWND notify);
    void Stop();
    void Post(std::function<void()> job);

private:
    void Loop();

    HWND notifyWindow = nullptr;
    std::thread thread;
    std::mutex lock;
    std::deque<std::function<void()>> queue;
    std::atomic<bool> stopping{ false };
    std::atomic<bool> running{ false };
};
