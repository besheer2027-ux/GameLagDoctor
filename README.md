<div align="center">

# GameLagDoctor

### A clearer, safer way to understand and tune your Windows gaming setup.

[![Windows build](https://github.com/besheer2027-ux/GameLagDoctor/actions/workflows/windows-build.yml/badge.svg)](https://github.com/besheer2027-ux/GameLagDoctor/actions/workflows/windows-build.yml)
[![Windows 10+](https://img.shields.io/badge/Windows-10%2B-147DCE?logo=windows&logoColor=white)](https://www.microsoft.com/windows)
[![Architectures](https://img.shields.io/badge/Builds-x64%20%7C%20x86-5865F2)](#get-the-app)
[![Language](https://img.shields.io/badge/UI-English%20%7C%20Egyptian%20Arabic-159B78)](#languages)

**Know what your PC is doing. Make practical changes. Keep control.**

[Get the app](#get-the-app) · [Features](#what-it-does) · [Build from source](#build-from-source) · [العربية](#العربية)

</div>

---

GameLagDoctor is a Windows desktop utility for checking hardware and system health, monitoring live CPU and memory use, and applying reversible Windows gaming settings. It is built with .NET 10 and Windows Forms, with English and Egyptian Arabic interfaces.

> **Straight talk:** GameLagDoctor does not overclock a CPU or GPU, change voltage, bypass thermal limits, or promise extra FPS. Those controls vary by exact hardware, firmware, cooling, and vendor software. The app sticks to Windows settings it can apply and restore.

## What it does

| Area | Included tools |
| --- | --- |
| **Live overview** | CPU and memory usage, Windows architecture, and quick links to the main tools. |
| **Device details** | Hardware and Windows information exposed by the system, including processor, motherboard, BIOS, memory, graphics, storage, and network adapters. |
| **Diagnostics** | Disk space, high-resource processes, device status, startup entries, and Windows SFC/DISM health checks. The scan reports findings; it does not automatically delete or repair files. |
| **Gaming performance** | A temporary Windows power-plan and process-priority session, with saved settings restored when stopped, when the selected app exits, or when GameLagDoctor closes. GPU preference is a Windows preference for the app's next launch. |
| **Security** | Quick and full scans through Microsoft Defender already installed in Windows. |
| **Comfort** | English/Egyptian Arabic UI, dark, light and a warm eye-comfort appearance, readable layout, and a live scan timer. |

## Get the app

**[Download the latest release](https://github.com/besheer2027-ux/GameLagDoctor/releases/latest)** - one ZIP, no GitHub account needed.

1. Open the Releases page and download `GameLagDoctor-win64.zip`.
2. Extract the ZIP to any folder you can write to, for example `C:\Users\<you>\GameLagDoctor`.
3. Run `GameLagDoctor.exe`. Windows asks for administrator permission, because the diagnostics need it. The app is not code-signed, so SmartScreen may warn you the first time; choose **More info** then **Run anyway**.

### Want the newest build before it becomes a release?

Every push is built automatically by GitHub Actions for both x64 and x86:

1. Open [the Windows build workflow](https://github.com/besheer2027-ux/GameLagDoctor/actions/workflows/windows-build.yml).
2. Select the latest successful run and download the **GameLagDoctor-Windows** artifact (a GitHub account is required to download artifacts).
3. Extract the ZIP, then run `Install-GameLagDoctor.cmd`. It selects the matching x64 or x86 build and creates a Start Menu shortcut.

Artifacts are kept for 14 days. Releases are the permanent download.

## Build from source

**Requirements:** Windows 10 or later and the .NET 10 SDK with Windows Desktop support.

```powershell
git clone https://github.com/besheer2027-ux/GameLagDoctor.git
cd GameLagDoctor
dotnet restore GameLagDoctor.csproj
dotnet build GameLagDoctor.csproj -c Release
```

Publish one architecture directly:

```powershell
dotnet publish GameLagDoctor.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts/win-x64
```

Use `win-x86` instead of `win-x64` for a 32-bit build. To create both architectures and the install bundle, run:

```powershell
./build-release.ps1
```

## Privacy and safety

- The app does not include analytics or upload scan reports.
- Diagnostics use Windows information and tools on the local PC. Microsoft Defender scans are started through Windows Security.
- The app asks Windows for administrator permission at launch, because the diagnostics and repair checks need it.
- Performance settings are temporary and are designed to restore their previous values. Keep the app open while a performance session is active.
- A public source repository has **no reuse license** until its owner adds one. See [Choose a License](https://choosealicense.com/) before redistributing or accepting outside contributions.

## Contact button

The WhatsApp number is intentionally kept out of the public source.

The first time you click the sidebar contact button, the app asks for the number once, with its country code and digits only, and saves it for the current Windows user (in `HKCU\Software\GameLagDoctor`). After that it opens the chat directly. To change it, remove the saved value under that key and click the button again.

Advanced: setting a user environment variable named `GAME_LAG_DOCTOR_WHATSAPP` to an international number (digits only) still works as a fallback, and a number saved in the app takes priority.

## Languages

- English
- Egyptian Arabic (العربية المصرية)

Choose the language and light/dark appearance from the top right of the app. Preferences are stored for the current Windows user.

## Contributing

Issues and pull requests are welcome. Please include Windows version, app version, steps to reproduce, and relevant error text. Remove personal information from screenshots and diagnostic reports before posting.

## License

No license has been selected yet. Until a license is added, the public availability of this repository does not grant permission to reuse, modify, or redistribute the code.

---

<div dir="rtl">

## العربية

GameLagDoctor برنامج لويندوز بيساعدك تتابع استهلاك المعالج والرام، تعرف مواصفات جهازك، وتعمل فحوصات على ويندوز. كمان بيوفر إعدادات عملية للألعاب تقدر ترجعها بسهولة.

> **بوضوح:** البرنامج مش بيكسر سرعة المعالج أو كرت الشاشة، ومش بيغيّر الفولت أو يتخطى حدود الحرارة، ومش بيضمن زيادة FPS. ده بيعتمد على موديل القطعة والبيوس والتبريد وأدوات الشركة المصنّعة؛ البرنامج بيستخدم إعدادات ويندوز اللي يقدر يطبقها ويرجعها.

### المميزات

- **متابعة مباشرة:** استخدام المعالج والرام ومعمارية ويندوز.
- **معلومات الجهاز:** المعالج واللوحة الأم والبيوس والرام وكروت الشاشة والأقراص والشبكة، حسب البيانات المتاحة من ويندوز.
- **فحص المشاكل:** مساحة الأقراص والبرامج الأكثر استهلاكًا وحالة الأجهزة وبرامج بدء التشغيل وفحص ملفات ويندوز بأدوات SFC وDISM. الفحص بيعرض النتائج ومش بيمسح أو يصلّح ملفات تلقائيًا.
- **أداء الألعاب:** جلسة مؤقتة لخطة الطاقة وأولوية البرنامج، مع استرجاع الإعدادات عند الإيقاف أو إغلاق اللعبة أو البرنامج. اختيار كرت الشاشة من ويندوز بيتطبق عند التشغيل التالي للتطبيق.
- **الحماية:** تشغيل فحص سريع أو كامل باستخدام Microsoft Defender الموجود في ويندوز.
- **تجربة استخدام مريحة:** إنجليزي وعربي مصري، مظهر داكن وفاتح ومظهر مريح للعين، وتصميم واضح ومؤقت مباشر للفحص.

### تنزيل البرنامج

**[نزّل أحدث إصدار من هنا](https://github.com/besheer2027-ux/GameLagDoctor/releases/latest)** - ملف ZIP واحد، ومش محتاج حساب GitHub.

1. افتح صفحة Releases ونزّل `GameLagDoctor-win64.zip`.
2. فك الضغط في أي فولدر تقدر تكتب فيه، مثلًا `C:\Users\<اسمك>\GameLagDoctor`.
3. شغّل `GameLagDoctor.exe`. ويندوز هيطلب صلاحية مسؤول لأن الفحوصات محتاجاها. البرنامج مش موقّع بشهادة، فممكن SmartScreen يحذّرك أول مرة؛ اختار **More info** وبعدها **Run anyway**.

### عايز أحدث نسخة قبل ما تنزل كإصدار؟

كل تعديل بيتبني أوتوماتيك عن طريق GitHub Actions، لنسختي 64 و32 بت:

1. افتح [سجل بناء نسخ ويندوز](https://github.com/besheer2027-ux/GameLagDoctor/actions/workflows/windows-build.yml).
2. اختار أحدث تشغيل ناجح ونزّل **GameLagDoctor-Windows** من Artifacts (محتاج حساب GitHub عشان تنزّلها).
3. فك الضغط وشغّل `Install-GameLagDoctor.cmd`. المثبّت بيختار نسخة 64 أو 32 بت المناسبة ويضيف اختصارًا لقائمة Start.

حزم البناء بتفضل متاحة 14 يوم. الإصدارات (Releases) هي التنزيل الدائم.

### البناء من المصدر

المطلوب Windows 10 أو أحدث و.NET 10 SDK:

```powershell
git clone https://github.com/besheer2027-ux/GameLagDoctor.git
cd GameLagDoctor
./build-release.ps1
```

السكربت بيبني نسختي 64 و32 بت وبيجهز حزمة التثبيت.

### الخصوصية والأمان

- البرنامج مش بيجمع تحليلات ومش بيرفع تقارير الفحص.
- الفحوصات بتستخدم بيانات وأدوات ويندوز على نفس الجهاز. فحص الفيروسات بيتم عن طريق Microsoft Defender.
- البرنامج بيطلب صلاحية مسؤول من ويندوز وقت التشغيل، لأن الفحوصات وإصلاح الملفات محتاجينها.
- إعدادات الأداء مؤقتة، وسيب البرنامج مفتوح طول الجلسة عشان يقدر يرجع الإعدادات القديمة.
- المستودع متاح للعامة، لكن لسه مفيش ترخيص لإعادة استخدام الكود أو تعديله أو إعادة توزيعه.

### زر واتساب

رقم واتساب مش موجود في ملفات المشروع العامة.

أول مرة تضغط زر التواصل في القايمة الجانبية، البرنامج هيطلب منك الرقم مرة واحدة (بكود الدولة وأرقام بس) ويحفظه للمستخدم الحالي في ويندوز (في `HKCU\Software\GameLagDoctor`). وبعدها بيفتح الشات على طول. لو عايز تغيّره، امسح القيمة المحفوظة من نفس المفتاح واضغط الزر تاني.

للمتقدّمين: لسه ينفع تحدد متغير بيئة للمستخدم اسمه `GAME_LAG_DOCTOR_WHATSAPP` بالرقم الدولي (أرقام بس) كبديل، والرقم المحفوظ جوه البرنامج بيكون له الأولوية.

</div>

<div align="center">

Made with care by **bisho_cs** · [GitHub repository](https://github.com/besheer2027-ux/GameLagDoctor)

</div>
