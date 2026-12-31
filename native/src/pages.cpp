#include "pages.h"

namespace {

const char* kPageIds[9] = { "nav.home", "nav.device", "nav.diagnostics", "nav.live", "nav.boost",
                            "nav.profiles", "nav.network", "nav.ai", "nav.security" };

Str kPageTitles[9] = { Str::NavOverview, Str::NavDevice, Str::NavDiagnostics, Str::NavLive, Str::NavBoost,
                       Str::NavProfiles, Str::NavNetwork, Str::NavAssistant, Str::NavSecurity };

Str kPageSubtitles[9] = { Str::SubOverview, Str::SubDevice, Str::SubDiagnostics, Str::SubLive, Str::SubBoost,
                          Str::SubProfiles, Str::SubNetwork, Str::SubAssistant, Str::SubSecurity };

struct StatCard {
    Str label;
    std::wstring value;
    std::wstring note;
};

void StatCardDraw(Ui& ui, Rect rect, const StatCard& card) {
    ui.Card(rect);
    float padding = 20.0f;
    Rect inner = rect.Inset(padding);
    ui.Text(Rect{ inner.x, inner.y, inner.w, 20.0f }, T(card.label), 13.0f, ui.CurrentTheme().muted, 500,
            TextAlign::Leading);
    ui.Text(Rect{ inner.x, inner.y + 22.0f, inner.w, 40.0f }, card.value, 30.0f, ui.CurrentTheme().text, 700,
            TextAlign::Leading);
    if (!card.note.empty()) {
        ui.Text(Rect{ inner.x, inner.y + inner.h - 22.0f, inner.w, 20.0f }, card.note, 12.0f,
                ui.CurrentTheme().muted, 400, TextAlign::Leading);
    }
}

std::wstring FpsValue(double fps) {
    if (fps <= 0) return L"—";
    return FormatNumber(fps, 0);
}

std::wstring MsValue(double ms) {
    if (ms <= 0) return L"—";
    return FormatNumber(ms, 1) + L" ms";
}

} // namespace

void DrawPage(Ui& ui, App& app, Rect content) {
    switch (app.Page()) {
    case 0: { // overview
        const SystemSample& sample = app.System();
        float gap = 16.0f;
        float cardWidth = (content.w - gap * 2) / 3.0f;
        float cardHeight = 132.0f;

        StatCard cpu;
        cpu.label = Str::HomeCpu;
        cpu.value = sample.valid ? FormatNumber(sample.cpuPercent, 0) + L"%" : L"—";
        cpu.note = sample.valid ? L"" : T(Str::StatusStarting);
        StatCardDraw(ui, Rect{ content.x, content.y, cardWidth, cardHeight }, cpu);

        StatCard memory;
        memory.label = Str::HomeMemory;
        memory.value = sample.valid ? FormatNumber(sample.memoryUsedMb / 1024.0, 1) + L" GB" : L"—";
        memory.note = sample.valid ? FormatNumber(sample.memoryTotalMb / 1024.0, 1) + L" GB" : L"";
        StatCardDraw(ui, Rect{ content.x + cardWidth + gap, content.y, cardWidth, cardHeight }, memory);

        StatCard processes;
        processes.label = Str::HomeProcesses;
        processes.value = sample.valid ? FormatInt(sample.processCount) : L"—";
        processes.note = L"";
        StatCardDraw(ui, Rect{ content.x + (cardWidth + gap) * 2, content.y, cardWidth, cardHeight }, processes);

        float y = content.y + cardHeight + gap;
        float leftWidth = content.w * 0.58f;
        float rightWidth = content.w - leftWidth - gap;
        float leftHeight = content.h - cardHeight - gap;

        ui.Card(Rect{ content.x, y, leftWidth, leftHeight });
        {
            Rect inner = Rect{ content.x, y, leftWidth, leftHeight }.Inset(20.0f);
            ui.Text(Rect{ inner.x, inner.y, inner.w, 24.0f }, T(Str::HomeBuildTitle), 15.0f, app.CurrentTheme().text,
                    600, TextAlign::Leading);
            float lineY = inner.y + 34.0f;
            auto bullet = [&](Str text) {
                ui.FillRound(Rect{ inner.x + 2.0f, lineY + 7.0f, 5.0f, 5.0f }, 2.5f, app.CurrentTheme().accent);
                ui.Text(Rect{ inner.x + 16.0f, lineY, inner.w - 16.0f, 44.0f }, T(text), 13.0f, app.CurrentTheme().muted,
                        400, TextAlign::Leading, true);
                lineY += 52.0f;
            };
            bullet(Str::HomeBuildDone);
            bullet(Str::HomeBuildLive);
            bullet(Str::HomeBuildPending);
        }

        float rightX = content.x + leftWidth + gap;
        ui.Card(Rect{ rightX, y, rightWidth, leftHeight });
        {
            Rect inner = Rect{ rightX, y, rightWidth, leftHeight }.Inset(20.0f);
            ui.Text(Rect{ inner.x, inner.y, inner.w, 22.0f }, T(Str::HomePresentMon), 14.0f, app.CurrentTheme().text, 600,
                    TextAlign::Leading);
            ui.Text(Rect{ inner.x, inner.y + 26.0f, inner.w, 22.0f },
                    app.PresentMonFound() ? T(Str::PresentMonFound) : T(Str::PresentMonMissing), 13.0f,
                    app.PresentMonFound() ? app.CurrentTheme().success : app.CurrentTheme().muted, 500,
                    TextAlign::Leading);

            float lineY = inner.y + 64.0f;
            ui.Line(inner.x, lineY, inner.x + inner.w, lineY, app.CurrentTheme().border, 1.0f);

            ui.Text(Rect{ inner.x, lineY + 14.0f, inner.w, 20.0f }, T(Str::HomeRefresh), 13.0f, app.CurrentTheme().muted,
                    500, TextAlign::Leading);
            std::wstring refresh = app.RefreshKnown() && app.RefreshHz() > 0
                                       ? FormatNumber(app.RefreshHz(), 0) + L" Hz"
                                       : T(Str::RefreshUnknown);
            ui.Text(Rect{ inner.x, lineY + 36.0f, inner.w, 28.0f }, refresh, 20.0f, app.CurrentTheme().text, 600,
                    TextAlign::Leading);

            ui.Text(Rect{ inner.x, inner.y + inner.h - 24.0f, inner.w, 20.0f },
                    std::wstring(T(Str::Version)) + L" " + GLD_VERSION, 12.0f, app.CurrentTheme().muted, 400,
                    TextAlign::Leading);
        }
        break;
    }
    case 1: { // device details, read on the worker thread
        const Theme& theme = app.CurrentTheme();
        DeviceInfo device = app.Device();
        Rect card{ content.x, content.y, content.w, content.h };
        ui.Card(card);
        Rect inner = card.Inset(24.0f);
        ui.Text(Rect{ inner.x, inner.y, inner.w, 24.0f }, T(Str::NavDevice), 16.0f, theme.text, 600,
                TextAlign::Leading);

        struct Row {
            Str label;
            std::wstring value;
        };
        std::vector<Row> rows;
        rows.push_back(Row{ Str::DeviceProcessor, device.cpu });
        rows.push_back(Row{ Str::DeviceCores, device.cores > 0
                                                ? FormatInt(device.cores) + L" / " + FormatInt(device.threads)
                                                : std::wstring() });
        rows.push_back(Row{ Str::DeviceGraphics, device.gpu });
        rows.push_back(Row{ Str::DeviceMemory, device.memoryGb > 0
                                                  ? FormatNumber(device.memoryGb, 1) + L" GB"
                                                  : std::wstring() });
        rows.push_back(Row{ Str::DeviceSystem, device.os });
        rows.push_back(Row{ Str::DeviceMachine, device.machine });
        rows.push_back(Row{ Str::DeviceArchitecture, device.architecture });

        float rowY = inner.y + 44.0f;
        float rowHeight = 44.0f;
        for (const auto& row : rows) {
            ui.Text(Rect{ inner.x, rowY, inner.w * 0.28f, rowHeight }, T(row.label), 13.0f, theme.muted, 500,
                    TextAlign::Leading);
            std::wstring value = row.value.empty() ? T(Str::DeviceWaiting) : row.value;
            ui.Text(Rect{ inner.x + inner.w * 0.30f, rowY, inner.w * 0.70f, rowHeight }, value, 14.0f,
                    row.value.empty() ? theme.muted : theme.text, 500, TextAlign::Leading, false, true);
            rowY += rowHeight;
            if (rowY < inner.y + inner.h - rowHeight) {
                ui.Line(inner.x, rowY - 8.0f, inner.x + inner.w, rowY - 8.0f, theme.border, 1.0f);
            }
        }
        break;
    }
    case 3: { // live monitor
        const Theme& theme = app.CurrentTheme();
        LiveSnapshot snapshot = app.Snapshot();
        float gap = 16.0f;

        Rect captureCard{ content.x, content.y, content.w, 158.0f };
        ui.Card(captureCard);
        {
            Rect inner = captureCard.Inset(20.0f);
            ui.Text(Rect{ inner.x, inner.y, inner.w - 200.0f, 24.0f }, T(Str::FrameCaptureTitle), 16.0f, theme.text, 600,
                    TextAlign::Leading);
            ui.Text(Rect{ inner.x, inner.y + 30.0f, inner.w - 200.0f, 58.0f }, T(Str::FrameCaptureIntro), 12.5f,
                    theme.muted, 400, TextAlign::Leading, true);

            std::wstring buttonLabel = app.Snapshot().state == CaptureState::Idle ||
                                               app.Snapshot().state == CaptureState::Failed
                                           ? T(Str::StartCapture)
                                           : T(Str::StopCapture);
            bool running = app.Snapshot().state != CaptureState::Idle && app.Snapshot().state != CaptureState::Failed;
            Rect buttonRect{ inner.x + inner.w - 168.0f, inner.y, 168.0f, 42.0f };
            ui.Button("live.toggle", buttonRect, buttonLabel, !running, true);

            Str stateText = Str::StateIdle;
            switch (app.Snapshot().state) {
            case CaptureState::Starting: stateText = Str::StateStarting; break;
            case CaptureState::Waiting: stateText = Str::StateWaiting; break;
            case CaptureState::Capturing: stateText = Str::StateCapturing; break;
            case CaptureState::Failed: stateText = Str::StateFailed; break;
            default: stateText = Str::StateIdle; break;
            }
            D2D1_COLOR_F stateColor = app.Snapshot().state == CaptureState::Capturing ? theme.success : theme.muted;
            if (app.Snapshot().state == CaptureState::Failed) stateColor = theme.accent;
            ui.Text(Rect{ inner.x, inner.y + 96.0f, inner.w, 22.0f }, T(stateText), 13.0f, stateColor, 600,
                    TextAlign::Leading);

            std::wstring status;
            if (snapshot.frameCount > 0) {
                status = std::wstring(T(Str::FramesCaptured)) + L": " + LtrText(FormatInt(snapshot.frameCount));
                if (!snapshot.application.empty()) {
                    status += L"  ·  " + std::wstring(T(Str::TargetLabel)) + L": " + snapshot.application;
                }
            } else if (!app.PresentMonFound()) {
                status = T(Str::PresentMonMissingHint);
            } else if (app.DemoMode()) {
                status = T(Str::DemoNotice);
            } else {
                status = T(Str::NoFramesYet);
            }
            ui.Text(Rect{ inner.x + 120.0f, inner.y + 96.0f, inner.w - 130.0f, 22.0f }, status, 12.5f, theme.muted, 400,
                    TextAlign::Leading);
        }

        float metricY = captureCard.y + captureCard.h + gap;
        float metricWidth = (content.w - gap * 4) / 5.0f;
        float metricHeight = 116.0f;
        struct Metric {
            Str label;
            std::wstring value;
        } metrics[5] = {
            { Str::FpsMetric, FpsValue(snapshot.smoothedFps) },
            { Str::OnePercentLowMetric, FpsValue(snapshot.onePercentLow) },
            { Str::PointOnePercentLowMetric, FpsValue(snapshot.pointOnePercentLow) },
            { Str::AverageFrameTimeMetric, MsValue(snapshot.averageFrameTime) },
            { Str::WorstFrameMetric, MsValue(snapshot.worstFrameTime) },
        };
        for (int i = 0; i < 5; ++i) {
            Rect rect{ content.x + (metricWidth + gap) * i, metricY, metricWidth, metricHeight };
            ui.Card(rect);
            Rect inner = rect.Inset(18.0f);
            ui.Text(Rect{ inner.x, inner.y, inner.w, 18.0f }, T(metrics[i].label), 12.0f, theme.muted, 500,
                    TextAlign::Leading);
            D2D1_COLOR_F valueColor = i == 0 ? theme.accent : theme.text;
            ui.Text(Rect{ inner.x, inner.y + 24.0f, inner.w, 40.0f }, metrics[i].value, 26.0f, valueColor, 700,
                    TextAlign::Leading, false, true);
        }

        Rect chart{ content.x, metricY + metricHeight + gap, content.w,
                    content.h - (metricY - content.y) - metricHeight - gap };
        ui.Card(chart);
        {
            Rect inner = chart.Inset(20.0f);
            ui.Text(Rect{ inner.x, inner.y, inner.w, 18.0f }, T(Str::ChartCaption), 12.0f, theme.muted, 400,
                    TextAlign::Leading);
            Rect plot{ inner.x, inner.y + 26.0f, inner.w, inner.h - 30.0f };
            if (plot.h < 20) break;
            ui.StrokeRound(plot, 8.0f, theme.border, 1.0f);

            if (snapshot.recent.size() < 2) {
                ui.Text(plot, T(Str::NoFramesYet), 13.0f, theme.muted, 400, TextAlign::Center);
                break;
            }

            double last = snapshot.recent.back().sessionMs;
            double first = last - 4000.0;
            if (first < 0) first = 0;
            double span = last - first;
            if (span < 500) span = 500;

            double maxFrameTime = 16.7;
            for (const auto& point : snapshot.recent) {
                if (point.sessionMs < first) continue;
                if (point.frameTimeMs > maxFrameTime) maxFrameTime = point.frameTimeMs;
            }
            maxFrameTime *= 1.15;
            if (maxFrameTime < 20) maxFrameTime = 20;

            if (app.RefreshKnown() && app.RefreshHz() > 1) {
                double refreshMs = 1000.0 / app.RefreshHz();
                if (refreshMs < maxFrameTime) {
                    float y = plot.y + plot.h - static_cast<float>(refreshMs / maxFrameTime) * plot.h;
                    ui.DashedLine(plot.x + 2, y, plot.x + plot.w - 2, y, theme.muted, 1.0f);
                }
            }

            std::vector<D2D1_POINT_2F> points;
            points.reserve(snapshot.recent.size());
            for (const auto& point : snapshot.recent) {
                if (point.sessionMs < first) continue;
                float px = plot.x + static_cast<float>((point.sessionMs - first) / span) * plot.w;
                float py = plot.y + plot.h - static_cast<float>(point.frameTimeMs / maxFrameTime) * plot.h;
                if (py < plot.y) py = plot.y;
                if (py > plot.y + plot.h) py = plot.y + plot.h;
                points.push_back(D2D1::Point2F(px, py));
            }
            if (points.size() >= 2) ui.Polyline(points, theme.accent, 1.4f);
        }
        break;
    }
    default: { // pages that are still the C# build's job
        const Theme& theme = app.CurrentTheme();
        Rect card{ content.x, content.y, content.w, 210.0f };
        ui.Card(card);
        Rect inner = card.Inset(24.0f);
        ui.Text(Rect{ inner.x, inner.y, inner.w, 26.0f }, T(Str::NotBuiltTitle), 17.0f, theme.text, 600,
                TextAlign::Leading);
        ui.Text(Rect{ inner.x, inner.y + 34.0f, inner.w, 60.0f }, T(Str::NotBuiltBody), 13.0f, theme.muted, 400,
                TextAlign::Leading, true);
        ui.Text(Rect{ inner.x, inner.y + 100.0f, inner.w, 22.0f }, T(Str::PlannedFeatures), 13.0f, theme.accent, 600,
                TextAlign::Leading);
        ui.Text(Rect{ inner.x, inner.y + 126.0f, inner.w, 40.0f }, T(kPageSubtitles[app.Page()]), 13.0f, theme.muted, 400,
                TextAlign::Leading, true);
        break;
    }
    }
}

const char* PageId(int index) { return kPageIds[index]; }
Str PageTitle(int index) { return kPageTitles[index]; }
Str PageSubtitle(int index) { return kPageSubtitles[index]; }
