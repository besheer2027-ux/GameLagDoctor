#pragma once

#include "common.h"

// Every user-visible string in the native build lives here, with an English and an Egyptian
// Arabic form. The enum keeps the two tables in step: a missing translation is a compile error
// rather than a blank label at runtime.
enum class Str {
    AppName,
    AppTagline,
    NativeBuild,
    Version,

    NavOverview,
    NavDevice,
    NavDiagnostics,
    NavLive,
    NavBoost,
    NavProfiles,
    NavNetwork,
    NavAssistant,
    NavSecurity,

    SubOverview,
    SubDevice,
    SubDiagnostics,
    SubLive,
    SubBoost,
    SubProfiles,
    SubNetwork,
    SubAssistant,
    SubSecurity,

    LanguagePill,
    ThemeDark,
    ThemeLight,
    ThemeComfort,

    HomeCpu,
    HomeMemory,
    HomeProcesses,
    HomeQuickTitle,
    HomeQuickBody,
    HomeBuildTitle,
    HomeBuildDone,
    HomeBuildLive,
    HomeBuildPending,
    HomePresentMon,
    PresentMonFound,
    PresentMonMissing,
    HomeRefresh,
    RefreshUnknown,

    FrameCaptureTitle,
    FrameCaptureIntro,
    StartCapture,
    StopCapture,
    StateIdle,
    StateStarting,
    StateWaiting,
    StateCapturing,
    StateFailed,
    FpsMetric,
    OnePercentLowMetric,
    PointOnePercentLowMetric,
    AverageFrameTimeMetric,
    WorstFrameMetric,
    ChartCaption,
    NoFramesYet,
    FramesCaptured,
    BusiestPresenter,
    CaptureFailedHint,
    PresentMonMissingHint,
    DemoNotice,
    TargetLabel,

    DeviceProcessor,
    DeviceGraphics,
    DeviceMemory,
    DeviceSystem,
    DeviceMachine,
    DeviceArchitecture,
    DeviceCores,
    DeviceWaiting,

    NotBuiltTitle,
    NotBuiltBody,
    PlannedFeatures,

    StatusReady,
    StatusStarting,
    StatusStopping,
    StatusStopped,

    Count
};

const wchar_t* T(Str key);
void SetEnglish(bool english);
bool IsEnglish();
