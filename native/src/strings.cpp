#include "strings.h"

namespace {

struct Entry {
    const wchar_t* en;
    const wchar_t* ar;
};

// English and Egyptian Arabic, matching the wording the C# build uses where the string exists
// there already, so the two builds read the same to the same person.
const Entry kStrings[] = {
    /* AppName */ { L"GameLagDoctor", L"GameLagDoctor" },
    /* AppTagline */ { L"Know what your PC is doing", L"اعرف جهازك بيشتغل إزاي" },
    /* NativeBuild */ { L"Native C++ build", L"نسخة C++ أصلية" },
    /* Version */ { L"Version", L"الإصدار" },

    /* NavOverview */ { L"Overview", L"نظرة عامة" },
    /* NavDevice */ { L"Device details", L"معلومات الجهاز" },
    /* NavDiagnostics */ { L"Diagnostics", L"الفحص" },
    /* NavLive */ { L"Live monitor", L"المتابعة المباشرة" },
    /* NavBoost */ { L"Game performance", L"أداء اللعبة" },
    /* NavProfiles */ { L"Game profiles", L"بروفايلات الألعاب" },
    /* NavNetwork */ { L"Network", L"الشبكة" },
    /* NavAssistant */ { L"AI assistant", L"المساعد الذكي" },
    /* NavSecurity */ { L"Security", L"الحماية" },

    /* SubOverview */ { L"Live system status and useful actions", L"حالة الجهاز دلوقتي وخطوات مفيدة" },
    /* SubDevice */ { L"Processor, memory, graphics and Windows details", L"المعالج والرام وكرت الشاشة وبيانات ويندوز" },
    /* SubDiagnostics */ { L"Checks that report what is going on, without changing anything", L"فحوصات تقول إيه اللي بيحصل، من غير ما تغيّر حاجة" },
    /* SubLive */ { L"Frame rate and frametime while you play", L"معدل الإطارات والفرام تايم وانت بتلعب" },
    /* SubBoost */ { L"A temporary power and priority session that puts itself back", L"جلسة مؤقتة للطاقة والأولوية وبترجع كل حاجة زي ما كانت" },
    /* SubProfiles */ { L"Saved games and the settings that follow them", L"ألعاب محفوظة وإعداداتها" },
    /* SubNetwork */ { L"Latency and the adapter you are playing over", L"البنق والكارت اللي بتلعب عليه" },
    /* SubAssistant */ { L"Ask about a report in plain words", L"اسأل عن التقرير بكلامك" },
    /* SubSecurity */ { L"Microsoft Defender scans already installed in Windows", L"فحص Defender الموجود في ويندوز" },

    /* LanguagePill */ { L"English", L"العربية" },
    /* ThemeDark */ { L"Dark", L"داكن" },
    /* ThemeLight */ { L"Light", L"فاتح" },
    /* ThemeComfort */ { L"Comfort", L"مريح للعين" },

    /* HomeCpu */ { L"Processor", L"المعالج" },
    /* HomeMemory */ { L"Memory", L"الرام" },
    /* HomeProcesses */ { L"Processes", L"البرامج الشغالة" },
    /* HomeQuickTitle */ { L"Quick actions", L"خطوات سريعة" },
    /* HomeQuickBody */ { L"Open the live monitor to read frame rate, or game performance to start a session.",
                          L"افتح المتابعة المباشرة تقرا معدل الإطارات، أو أداء اللعبة تبدأ جلسة." },
    /* HomeBuildTitle */ { L"What this build has", L"النسخة دي فيها إيه" },
    /* HomeBuildDone */ { L"Window, sidebar, pages and saved preferences run natively here, with every system call off the drawing thread.",
                          L"الشباك والقايمة والصفحات والإعدادات المحفوظة كلها شغالة هنا بـC++، وكل نداء للنظام بره خيط الرسم." },
    /* HomeBuildLive */ { L"The live monitor reads real frame times through PresentMon, the same way the C# build does.",
                          L"المتابعة المباشرة بتقرا فرام تايم حقيقي من PresentMon، بنفس طريقة نسخة C#." },
    /* HomeBuildPending */ { L"Device details, diagnostics, profiles, network, assistant and security are not ported yet; they say so on their page instead of pretending.",
                             L"معلومات الجهاز والفحص والبروفايلات والشبكة والمساعد والحماية لسه ما اتنقلوش؛ كل صفحة بتقول ده بصراحة." },
    /* HomePresentMon */ { L"PresentMon", L"PresentMon" },
    /* PresentMonFound */ { L"Present beside the app", L"موجود جنب البرنامج" },
    /* PresentMonMissing */ { L"Not found beside the app", L"مش موجود جنب البرنامج" },
    /* HomeRefresh */ { L"Display refresh", L"تردد الشاشة" },
    /* RefreshUnknown */ { L"not read yet", L"لسه ما اتقراش" },

    /* FrameCaptureTitle */ { L"Frame capture", L"تسجيل الإطارات" },
    /* FrameCaptureIntro */ { L"Reads frame times through PresentMon, a separate Intel tool that ships with the app. Start the game first, then start capture.",
                              L"بيقرا الفريم تايم من PresentMon، أداة منفصلة من إنتل بتيجي مع البرنامج. شغّل اللعبة الأول، وبعدها ابدأ التسجيل." },
    /* StartCapture */ { L"Start capture", L"ابدأ التسجيل" },
    /* StopCapture */ { L"Stop capture", L"وقّف التسجيل" },
    /* StateIdle */ { L"Not capturing", L"مش بيسجل" },
    /* StateStarting */ { L"Starting PresentMon", L"بيبدأ PresentMon" },
    /* StateWaiting */ { L"Waiting for the first frame", L"مستني أول إطار" },
    /* StateCapturing */ { L"Capturing", L"بيسجل" },
    /* StateFailed */ { L"Capture stopped", L"التسجيل وقف" },
    /* FpsMetric */ { L"FPS (smoothed)", L"الإطارات (ناعم)" },
    /* OnePercentLowMetric */ { L"1% low (session)", L"أقل 1% (الجلسة)" },
    /* PointOnePercentLowMetric */ { L"0.1% low (session)", L"أقل 0.1% (الجلسة)" },
    /* AverageFrameTimeMetric */ { L"Average frame time", L"متوسط الفريم تايم" },
    /* WorstFrameMetric */ { L"Worst frame", L"أسوأ إطار" },
    /* ChartCaption */ { L"Frametimes in milliseconds over the last few seconds. The dashed line is the display refresh rate.",
                          L"الفريم تايم بالمللي ثانية في آخر كام ثانية. الخط المتقطع هو تردد الشاشة." },
    /* NoFramesYet */ { L"No frames yet. Start the game first, then press start capture.", L"مفيش إطارات لسه. شغّل اللعبة الأول وبعدها ابدأ التسجيل." },
    /* FramesCaptured */ { L"Frames captured", L"عدد الإطارات" },
    /* BusiestPresenter */ { L"busiest presenter", L"أكتر برنامج بيعرض" },
    /* CaptureFailedHint */ { L"PresentMon stopped. Press start capture to try again.", L"PresentMon وقف. دوس ابدأ التسجيل تاني." },
    /* PresentMonMissingHint */ { L"PresentMon.exe is missing beside the app, so frame capture cannot start.", L"ملف PresentMon.exe مش موجود جنب البرنامج، فالتسجيل مش هيبدأ." },
    /* DemoNotice */ { L"Self-test mode: the frames on this page are generated by the app, not read from a game.",
                       L"وضع الاختبار الذاتي: الإطارات اللي في الصفحة دي من البرنامج نفسه، مش من لعبة." },
    /* TargetLabel */ { L"Target", L"الهدف" },

    /* DeviceProcessor */ { L"Processor", L"المعالج" },
    /* DeviceGraphics */ { L"Graphics", L"كرت الشاشة" },
    /* DeviceMemory */ { L"Memory", L"الرام" },
    /* DeviceSystem */ { L"Windows", L"ويندوز" },
    /* DeviceMachine */ { L"Device name", L"اسم الجهاز" },
    /* DeviceArchitecture */ { L"Architecture", L"المعمارية" },
    /* DeviceCores */ { L"Cores and threads", L"الأنوية والمسارات" },
    /* DeviceWaiting */ { L"Reading the device details…", L"بيقرا بيانات الجهاز…" },

    /* NotBuiltTitle */ { L"Not ported yet", L"لسه ما اتنقلش" },
    /* NotBuiltBody */ { L"This page exists in the native build so the app is walkable, but its tools are still the C# build's job. Nothing here pretends to work.",
                         L"الصفحة دي موجودة في نسخة C++ عشان البرنامج يبقى كامل، بس أدواتها لسه في نسخة C#. مفيش حاجة هنا بتدّعي إنها شغالة." },
    /* PlannedFeatures */ { L"Planned for this page", L"المخطط للصفحة دي" },

    /* StatusReady */ { L"Ready", L"جاهز" },
    /* StatusStarting */ { L"Starting", L"بيبدأ" },
    /* StatusStopping */ { L"Stopping", L"بيوقف" },
    /* StatusStopped */ { L"Stopped", L"واقف" },
};

constexpr size_t kCount = static_cast<size_t>(Str::Count);
static_assert(sizeof(kStrings) / sizeof(kStrings[0]) == kCount, "string table out of step with Str");

bool gEnglish = true;

} // namespace

const wchar_t* T(Str key) {
    size_t index = static_cast<size_t>(key);
    if (index >= kCount) return L"";
    return gEnglish ? kStrings[index].en : kStrings[index].ar;
}

void SetEnglish(bool english) { gEnglish = english; }

bool IsEnglish() { return gEnglish; }

std::wstring LtrText(const std::wstring& value) {
    return std::wstring(L"\u2066") + value + L"\u2069";
}

std::wstring FormatNumber(double value, int decimals) {
    wchar_t buffer[64];
    if (decimals <= 0) {
        swprintf(buffer, 64, L"%.0f", value);
    } else if (decimals == 1) {
        swprintf(buffer, 64, L"%.1f", value);
    } else {
        swprintf(buffer, 64, L"%.2f", value);
    }
    return std::wstring(buffer);
}

std::wstring FormatInt(long long value) {
    wchar_t buffer[64];
    swprintf(buffer, 64, L"%lld", value);
    return std::wstring(buffer);
}
