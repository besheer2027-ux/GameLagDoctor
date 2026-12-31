#include "jobs.h"

#include <chrono>

void Worker::Start(HWND notify) {
    if (running.exchange(true)) return;
    notifyWindow = notify;
    stopping = false;
    thread = std::thread([this] { Loop(); });
}

void Worker::Post(std::function<void()> job) {
    if (!job) return;
    {
        std::lock_guard<std::mutex> guard(lock);
        queue.push_back(std::move(job));
    }
    // The worker may be idle waiting; a message on the window would wake the UI thread instead,
    // so the queue is drained on a short poll. The poll costs nothing and keeps a job that never
    // arrives from leaving the UI thread waiting on anything.
}

void Worker::Loop() {
    while (!stopping) {
        std::function<void()> job;
        {
            std::lock_guard<std::mutex> guard(lock);
            if (!queue.empty()) {
                job = std::move(queue.front());
                queue.pop_front();
            }
        }
        if (job) {
            job();
            if (notifyWindow) PostMessageW(notifyWindow, GLD_WM_JOB, 0, 0);
        } else {
            std::this_thread::sleep_for(std::chrono::milliseconds(15));
        }
    }
}

void Worker::Stop() {
    if (!running.exchange(false)) return;
    stopping = true;
    if (thread.joinable()) thread.join();
}
