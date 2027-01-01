<div align="center">

# GameLagDoctor

### A clearer, safer way to understand and tune your Windows gaming setup.

[![Windows build](https://github.com/besheer2027-ux/GameLagDoctor/actions/workflows/windows-build.yml/badge.svg)](https://github.com/besheer2027-ux/GameLagDoctor/actions/workflows/windows-build.yml)
[![Windows 10+](https://img.shields.io/badge/Windows-10%2B-147DCE?logo=windows&logoColor=white)](https://www.microsoft.com/windows)
[![Architectures](https://img.shields.io/badge/Builds-x64%20%7C%20x86-5865F2)](#get-the-app)
[![Language](https://img.shields.io/badge/UI-English%20%7C%20Egyptian%20Arabic-159B78)](#languages)
[![License](https://img.shields.io/badge/License-MIT-3DA639)](LICENSE)

**Know what your PC is doing. Measure what changed. Keep control.**

[Get the app](#get-the-app) · [Features](#what-it-does) · [Build from source](#build-from-source) · [العربية](#العربية)

</div>

---

GameLagDoctor is a Windows desktop utility for checking hardware and system health, measuring real frame rate while you play, and applying reversible Windows gaming settings. It is built with .NET 10 and Windows Forms, with English and Egyptian Arabic interfaces.

> **Straight talk:** GameLagDoctor does not overclock a CPU or GPU, change voltage, bypass thermal limits, or promise extra FPS. Those controls vary by exact hardware, firmware, cooling, and vendor software. The app sticks to Windows settings it can apply and restore, and it only reports a gain it measured on your machine.

## What it does

| Area | Included tools |
| --- | --- |
| **Live overview** | CPU and memory usage, Windows architecture, and quick links to the main tools. |
| **Device details** | Hardware and Windows information exposed by the system: processor, motherboard, BIOS, memory, graphics, storage and network adapters, and the Windows version named the way Windows names it. The name is derived from the build number, not from the registry string that still reads "Windows 10" on Windows 11, and the table covers Windows 7, 8, 8.1, 10 (with its release), 11 and every Windows Server release, each keeping its own name. A build newer than anything known is printed by its number rather than given a name. |
| **Diagnostics** | Disk space, high-resource processes, device status, startup entries, Windows SFC/DISM health checks, a timer-latency probe, and DPC counters. The scan reports findings; it does not delete or repair files on its own. |
| **Live monitor** | Real frame rate from Intel's PresentMon: FPS, 1% and 0.1% lows, average and worst frametime, and a frametime chart scaled to your display's real refresh rate. It also names the limit it reads (GPU, CPU, or neither) and shows the numbers behind that reading. |
| **Gaming performance** | A temporary Windows power-plan and process-priority session with an optional timer. Everything it changes is journalled and put back when you stop it, when the game closes, or when the app exits. A before-and-after measurement runs two one-minute windows on the same game and reports the honest difference, including none. |
| **What is competing** | The top CPU and disk consumers right now, by real per-process counters. A Windows service can be paused here; it starts again when the app exits, or when you start it yourself. Your own applications are listed and never touched. |
| **Game profiles** | Save a game once. When it starts, the app prepares it automatically and puts everything back when it closes. The overlay can follow the profile. |
| **Overlay** | A small always-on-top panel over the game with the numbers you pick: FPS, 1% low, frametime, worst frame. Draggable, position remembered per monitor, and click-through while locked. |
| **Background watcher** | The same watcher with no window: a tray icon and an optional start-with-Windows entry, so saved games are prepared without opening the app. |
| **Security** | Quick and full scans through Microsoft Defender already installed in Windows. |
| **Comfort** | English/Egyptian Arabic UI, dark, light and a warm eye-comfort appearance. |
| **Updates** | A check of this project's release page. It compares the newest uploaded file with the moment your build was compiled, so a corrected file uploaded over the same version number still counts as a newer build. It links to the release page and never downloads or installs anything by itself. |

## How the app protects your machine

- **One journal for every change.** Power plan, CPU priority, GPU preference, network values, processor settings and paused services are all recorded with their previous values before they are written.
- **Restored on the way out.** Stopping a session, the game closing, closing the app, or the next launch after a crash all put the machine back. The order matters and the app follows it.
- **Uninstall restores too.** The uninstaller runs `GameLagDoctor.exe --restore-all` before it removes any file.
- **No driver, no injection.** The overlay draws its own window and reads the frame numbers the app already measured. Nothing is hooked into, or written into, another process.
- **No silent self-update.** The app never downloads a release by itself.

## Get the app

**[Download the latest release](https://github.com/besheer2027-ux/GameLagDoctor/releases/latest)** - one ZIP, no GitHub account needed.

1. Open the Releases page and download the ZIP for the newest version, for example `GameLagDoctor-1.9.4.zip`.
2. Extract the ZIP to any folder you can write to, for example `C:\Users\<you>\GameLagDoctor`. It holds two folders: `App` with the program itself, ready to run on a PC with no .NET installed, and `Installer` with the script that builds the setup program.
3. Run `App\GameLagDoctor.exe`. Windows asks for administrator permission, because the diagnostics need it. The app is not code-signed yet, so SmartScreen may warn you the first time; choose **More info** then **Run anyway**.

### Installer

`installer/GameLagDoctor.iss` builds a setup program with Inno Setup 6:

- a machine-wide install in Program Files by default, which needs administrator, because an executable that runs elevated does not belong in a folder the user can write to; a per-user install is available from the same dialog, and it is the option to choose only if you cannot elevate;
- no runtime download: the payload is the self-contained build, so setup works offline on a machine with no .NET installed;
- an uninstall that asks the app to restore everything it could have left applied, and tells you if anything could not be put back.

The app itself requires administrator, because the diagnostics and the performance session need it, so it asks for elevation every time it starts even in a per-user install. Start with Windows is switched on in the app's Background card, not in setup: it is a per-user scheduled task with highest privileges, which needs the elevation only the app has, and it starts silently at sign-in rather than raising a permission prompt.

The setup program is built on your own machine:

1. Install [Inno Setup 6](https://jrsoftware.org/isdl.php); it is free.
2. Put the app build where the script can find it: the delivery package already lays it out as `App` next to `Installer`. From a source build, `./build-release.ps1` leaves the same payload in `artifacts\publish-win-x64`, which the script also accepts.
3. Double-click `Installer\Build-Installer.cmd`.

It stops and says what is missing rather than producing a broken setup, and the finished file lands in `installer\Output`. `./build-release.ps1` produces the same payload from source, together with the x86 bundle.

### Want the newest build before it becomes a release?

Every push is built automatically by GitHub Actions for both x64 and x86:

1. Open [the Windows build workflow](https://github.com/besheer2027-ux/GameLagDoctor/actions/workflows/windows-build.yml).
2. Select the latest successful run and download the **GameLagDoctor-Windows** artifact (a GitHub account is required to download artifacts).
3. Extract the ZIP, then run `Install-GameLagDoctor.cmd`. It selects the matching x64 or x86 build and creates a Start Menu shortcut.

Artifacts are kept for 14 days. Releases are the permanent download.

## Build from source

**Requirements:** Windows 10 or later, 64-bit or 32-bit, and the .NET 10 SDK with Windows Desktop support. Windows 11 is fully supported: the app names it correctly and the device report carries its release (23H2, 24H2 and so on) and build number. The report can name older Windows and the server releases too, but the app itself needs Windows 10 version 1607 or later, because that is the oldest client Windows .NET 10 is supported on.

```powershell
git clone https://github.com/besheer2027-ux/GameLagDoctor.git
cd GameLagDoctor
dotnet restore GameLagDoctor.csproj
dotnet build GameLagDoctor.csproj -c Release
```

Publish one architecture directly, from the repository root so the bundled capture tool is found:

```powershell
dotnet publish GameLagDoctor.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts/publish-win-x64
```

That folder is complete: the single-file app, `PresentMon.exe` beside it, and the licence, notices and README. The project keeps `PresentMon.exe` out of the single-file bundle on purpose, because a bundled copy is extracted to a temporary folder at run time and the app then reports the capture tool as missing. `artifacts/publish-win-x64` is also the folder the installer script expects, so the same build feeds `Installer\Build-Installer.cmd`.

Use `win-x86` instead of `win-x64` for a 32-bit build. To create both architectures and the install bundle, run:

```powershell
./build-release.ps1
```

Every user-visible string lives in `Resources/Strings_en.json` and `Resources/Strings_ar.json`. After changing either file, regenerate the typed accessors:

```powershell
python3 tools/generate-strings.py
```

The script refuses to run when the two files disagree on their keys, so a string cannot ship in one language only.

## Where the app keeps its files

Everything is under `%LOCALAPPDATA%\GameLagDoctor`:

| File | What it holds |
| --- | --- |
| `journal.json` | Every change that is currently applied, with the value to put back. |
| `profiles.json` | Saved games and the master auto-apply switch. |
| `overlay.json` | Overlay position per monitor, size, background and the numbers shown. |
| `logs\gamelagdoctor-<date>.log` | One file per day, a week kept. |
| `logs\crash-<date>.txt` | A crash report with version, Windows build, framework, stack and the end of the log. |
| `ai-key.bin`, `ai-usage.json` | The AI assistant key and today's usage count, if you use the assistant. |

Preferences that 1.9.1 already stored stay in `HKCU\Software\GameLagDoctor`, so upgrading keeps your language, theme and saved contact number. The optional start-with-Windows entry is one per-user scheduled task named `GameLagDoctor background`, run at sign-in with highest privileges; only its own checkbox creates and removes it.

## Privacy and safety

- The app has no analytics and uploads no scan reports.
- Diagnostics use Windows information and tools on the local PC. Defender scans are started through Windows Security.
- The only network calls the app makes are these: the AI assistant when you ask it something, one update check shortly after the app starts and again whenever you press it, and opening the release or WhatsApp page in your browser.
- The app asks Windows for administrator permission at launch, because the diagnostics and the performance session need it.
- Performance settings are temporary and are designed to restore their previous values. Keep the app open while a session is active, or use the background watcher.

## Contact button

The WhatsApp number is intentionally kept out of the public source.

The first time you click the sidebar contact button, the app asks for the number once, with its country code and digits only, and saves it for the current Windows user (in `HKCU\Software\GameLagDoctor`). After that it opens the chat directly. To change it, remove the saved value under that key and click the button again.

Advanced: setting a user environment variable named `GAME_LAG_DOCTOR_WHATSAPP` to an international number (digits only) still works as a fallback, and a number saved in the app takes priority.

## Languages

- English
- Egyptian Arabic (العربية المصرية)

Choose the language and the appearance from the top right of the app. Preferences are stored for the current Windows user.

## Contributing

Issues and pull requests are welcome. Please include Windows version, app version, steps to reproduce, and the relevant lines from `%LOCALAPPDATA%\GameLagDoctor\logs`. Remove personal information from screenshots and diagnostic reports before posting.

## License

MIT. See [LICENSE](LICENSE). Third-party components and their licences, including PresentMon and the .NET runtime, are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## What is not done yet

- **Code signing.** Neither the app nor the setup program is signed, so SmartScreen warns the first time each one runs. A certificate costs money: an OV certificate is the cheaper option and still builds reputation slowly, an EV certificate costs more and clears SmartScreen straight away. No code change removes that warning.
- **The installer has not been compiled or run.** The Inno Setup script and `Build-Installer.cmd` have been checked by reading them, not by building them: there was no Windows machine with Inno Setup to compile on. The first compile happens on yours; if it reports anything, send it and it gets fixed.
- **Unverified without Windows.** The overlay over a real game, the two hotkeys, the start-with-Windows task after a sign-out, the frame rate against a known cap, and the before/after measurement. The headless self-test covers what can run without a desktop; these need one, and a game.
- **Exclusive fullscreen.** The overlay is an always-on-top layered window. It appears over windowed and borderless games. A game in exclusive fullscreen owns the display, and the overlay will not show over it. Covering that case needs a graphics-layer overlay, which means hooking or injecting into the game, and this app does neither.
- **The self-test does not run in CI yet.** The token that pushes the branch is not allowed to change workflow files, so the job is written but not enabled. `GameLagDoctor.exe --selftest` runs it by hand until then.

---

<div dir="rtl">

## العربية

GameLagDoctor برنامج لويندوز بيساعدك تتابع استهلاك المعالج والرام، تعرف مواصفات جهازك، وتقيس الـ FPS الحقيقي وانت بتلعب، وتعمل إعدادات ألعاب ترجعها بسهولة.

> **بوضوح:** البرنامج مش بيكسر سرعة المعالج أو كرت الشاشة، ومش بيغيّر الفولت أو يتخطى حدود الحرارة، ومش بيضمن زيادة FPS. ده بيعتمد على موديل القطعة والبيوس والتبريد وأدوات الشركة المصنّعة؛ البرنامج بيستخدم إعدادات ويندوز اللي يقدر يطبقها ويرجعها، ومش بيقول إن فيه تحسن غير لو قاسه على جهازك.

### المميزات

- **متابعة مباشرة:** استخدام المعالج والرام ومعمارية ويندوز.
- **معلومات الجهاز:** المعالج واللوحة الأم والبيوس والرام وكروت الشاشة والأقراص والشبكة، حسب البيانات المتاحة من ويندوز، وإصدار ويندوز باسمه الحقيقي. الاسم بيتحدد من رقم البناء مش من قيمة الريجستري اللي لسه مكتوب فيها "Windows 10" على ويندوز 11، والجدول بيغطي ويندوز 7 و8 و8.1 و10 (بإصداره) و11 وكل إصدارات Windows Server، وكل واحد باسمه. وأي بناء أحدث من المعروف بيتكتب برقمه من غير اسم مخترع.
- **فحص المشاكل:** مساحة الأقراص والبرامج الأكثر استهلاكًا وحالة الأجهزة وبرامج بدء التشغيل وفحص ملفات ويندوز بأدوات SFC وDISM، وكمان قياس تأخير المؤقت وعدّادات DPC. الفحص بيعرض النتائج ومش بيمسح أو يصلّح ملفات تلقائيًا.
- **المراقبة المباشرة:** FPS حقيقي من أداة PresentMon بتاعة إنتل، مع أقل 1% وأقل 0.1% ومتوسط وأوحش زمن إطار، ورسم بياني بمقياس معدل تحديث شاشتك الحقيقي، وتحديد مصدر الحد (كرت الشاشة أو المعالج) بالأرقام اللي اتبنى عليها.
- **أداء الألعاب:** جلسة مؤقتة لخطة الطاقة وأولوية البرنامج، مع مؤقت اختياري واسترجاع كل الإعدادات عند الإيقاف أو إغلاق اللعبة أو البرنامج. وفيه قياس قبل وبعد على نفس اللعبة، وبيقول الفرق الحقيقي حتى لو كان صفر.
- **إيه اللي بينافس الجهاز:** أكتر البرامج استهلاكًا للمعالج والقرص دلوقتي بأرقام حقيقية. خدمة ويندوز ممكن تتوقف من هنا، وترجع تشتغل لما تقفل البرنامج أو لما تشغلها بنفسك. وبرامجك بتتعرض بس وعمرها ما تتلمس.
- **بروفايلات الألعاب:** احفظ اللعبة مرة واحدة، وأول ما تفتح اللعبة البرنامج يجهّزها أوتوماتيك ويرجّع كل حاجة لما تقفل.
- **الأوفرلاي:** بانل صغير فوق اللعبة فيه الأرقام اللي تختارها، بيتسحب وبيتذكر مكانه على كل شاشة، والكليكات بتعديه وهو مقفول.
- **المراقب في الخلفية:** نفس المراقب من غير نافذة، بأيقونة في التراي واختيار البدء مع ويندوز، عشان يجهّز ألعابك من غير ما تفتح البرنامج.
- **الحماية:** تشغيل فحص سريع أو كامل باستخدام Microsoft Defender الموجود في ويندوز.
- **تجربة استخدام مريحة:** إنجليزي وعربي مصري، مظهر داكن وفاتح ومظهر مريح للعين.
- **التحديثات:** فحص لصفحة إصدارات المشروع. بيوازن آخر ملف اترفع بالوقت اللي اتبنت فيه نسختك، فأي ملف متصلح يترفع فوق نفس رقم الإصدار بيتحسب بناء أحدث. بيديك لينك صفحة الإصدار، وعمره ما بينزّل أو يثبّت حاجة لوحده.

### حماية جهازك

- **سجل واحد لكل تغيير:** خطة الطاقة وأولوية المعالج واختيار كرت الشاشة وقيم الشبكة وإعدادات المعالج والخدمات المتوقفة، كلها بتتسجل بقيمتها القديمة قبل ما تتغير.
- **الاسترجاع عند الخروج:** إيقاف الجلسة أو إغلاق اللعبة أو إغلاق البرنامج أو التشغيل اللي بعد انهيار، كلهم بيرجّعوا الجهاز زي ما كان.
- **إلغاء التثبيت بيرجّع كمان:** المثبّت بيشغّل `GameLagDoctor.exe --restore-all` قبل ما يمسح أي ملف.
- **مفيش درايفر ومفيش حقن:** الأوفرلاي بيرسم نافذته بنفسه وبيقرأ الأرقام اللي البرنامج قاسها. مفيش أي حاجة بتتحقن في عملية تانية.
- **مفيش تحديث صامت:** البرنامج مش بينزّل إصدار لوحده.

### تنزيل البرنامج

**[نزّل أحدث إصدار من هنا](https://github.com/besheer2027-ux/GameLagDoctor/releases/latest)** - ملف ZIP واحد، ومش محتاج حساب GitHub.

1. افتح صفحة Releases ونزّل ملف الـ ZIP لأحدث نسخة، مثلًا `GameLagDoctor-1.9.4.zip`.
2. فك الضغط في أي فولدر تقدر تكتب فيه، مثلًا `C:\Users\<اسمك>\GameLagDoctor`. جواه فولدرين: `App` فيه البرنامج جاهز يشتغل على أي جهاز من غير .NET، و`Installer` فيه السكريبت اللي بيبني ملف التثبيت.
3. شغّل `App\GameLagDoctor.exe`. ويندوز هيطلب صلاحية مسؤول لأن الفحوصات محتاجاها. البرنامج لسه مش موقّع بشهادة، فممكن SmartScreen يحذّرك أول مرة؛ اختار **More info** وبعدها **Run anyway**.

### المثبّت

ملف `installer/GameLagDoctor.iss` بيبني مثبّت بـ Inno Setup 6: تثبيت لكل الجهاز في Program Files بشكل افتراضي (محتاج صلاحية مسؤول، لأن برنامج بيشتغل بصلاحيات مش مكانه فولدر انت تقدر تكتب فيه)، وتثبيت للمستخدم الحالي متاح من نفس الشاشة، ومن غير أي تنزيل لوقت التثبيت، وإلغاء التثبيت بيطلب من البرنامج يرجّع كل حاجة ممكن يكون طبقها وبيقوله لو فيه حاجة مرجعتش. البرنامج نفسه محتاج صلاحية مسؤول عشان الفحوصات وجلسة الأداء، فهيطلبها كل مرة تفتحه حتى لو التثبيت للمستخدم. البدء مع ويندوز بيتشغل من كارت الخلفية جوه البرنامج، مش من المثبّت: هو scheduled task للمستخدم بأعلى صلاحيات، وبيبدأ من غير أي طلب صلاحية.

### عايز أحدث نسخة قبل ما تنزل كإصدار؟

كل تعديل بيتبني أوتوماتيك عن طريق GitHub Actions، لنسختي 64 و32 بت:

1. افتح [سجل بناء نسخ ويندوز](https://github.com/besheer2027-ux/GameLagDoctor/actions/workflows/windows-build.yml).
2. اختار أحدث تشغيل ناجح ونزّل **GameLagDoctor-Windows** من Artifacts (محتاج حساب GitHub عشان تنزّلها).
3. فك الضغط وشغّل `Install-GameLagDoctor.cmd`. المثبّت بيختار نسخة 64 أو 32 بت المناسبة ويضيف اختصارًا لقائمة Start.

حزم البناء بتفضل متاحة 14 يوم. الإصدارات (Releases) هي التنزيل الدائم.

### البناء من المصدر

المطلوب Windows 10 أو أحدث (64 أو 32 بت) و.NET 10 SDK. ويندوز 11 مدعوم بالكامل: البرنامج بيسميه صح، وتقرير الجهاز فيه رقم الإصدار (23H2، 24H2، إلخ) ورقم البناء. التقرير كمان بيعرف يسمّي ويندوز الأقدم وإصدارات السيرفر، لكن البرنامج نفسه محتاج Windows 10 إصدار 1607 أو أحدث، لأن ده أقدم ويندوز عميل مدعوم في .NET 10:

```powershell
git clone https://github.com/besheer2027-ux/GameLagDoctor.git
cd GameLagDoctor
./build-release.ps1
```

السكربت بيبني نسختي 64 و32 بت وبيجهز حزمة التثبيت. كل نص ظاهر في البرنامج موجود في `Resources/Strings_en.json` و`Resources/Strings_ar.json`، وبعد أي تعديل شغّل `python3 tools/generate-strings.py`.

### ملفات البرنامج

كلها في `%LOCALAPPDATA%\GameLagDoctor`: السجل `journal.json`، وبروفايلات الألعاب `profiles.json`، وإعدادات الأوفرلاي `overlay.json`، والسجلات وتقارير الانهيار في فولدر `logs`. إعدادات اللغة والمظهر والرقم المحفوظ فضلت في `HKCU\Software\GameLagDoctor` زي النسخة 1.9.1. البدء مع ويندوز هو scheduled task واحد اسمه `GameLagDoctor background` بيشتغل عند تسجيل الدخول بأعلى صلاحيات، والـ checkbox بتاعته بس اللي بتعمله وبتشيله.

### الخصوصية والأمان

- البرنامج مش بيجمع تحليلات ومش بيرفع تقارير الفحص.
- الفحوصات بتستخدم بيانات وأدوات ويندوز على نفس الجهاز. فحص الفيروسات بيتم عن طريق Microsoft Defender.
- الشبكة بتتستخدم في الحاجات دي بس: المساعد الذكي لما تسأله، وفحص تحديثات واحد بعد ما البرنامج يفتح بكام ثانية وكمان لما تدوس عليه، وفتح صفحة الإصدار أو واتساب في المتصفح.
- البرنامج بيطلب صلاحية مسؤول من ويندوز وقت التشغيل، لأن الفحوصات وجلسة الأداء محتاجينها.
- إعدادات الأداء مؤقتة، وسيب البرنامج مفتوح طول الجلسة أو استخدم المراقب في الخلفية.

### زر واتساب

رقم واتساب مش موجود في ملفات المشروع العامة.

أول مرة تضغط زر التواصل في القايمة الجانبية، البرنامج هيطلب منك الرقم مرة واحدة (بكود الدولة وأرقام بس) ويحفظه للمستخدم الحالي في ويندوز (في `HKCU\Software\GameLagDoctor`). وبعدها بيفتح الشات على طول. لو عايز تغيّره، امسح القيمة المحفوظة من نفس المفتاح واضغط الزر تاني.

للمتقدّمين: لسه ينفع تحدد متغير بيئة للمستخدم اسمه `GAME_LAG_DOCTOR_WHATSAPP` بالرقم الدولي (أرقام بس) كبديل، والرقم المحفوظ جوه البرنامج بيكون له الأولوية.

### الترخيص

MIT، شوف ملف `LICENSE`. ومكونات الطرف الثالث وتراخيصها، زي PresentMon وبيئة .NET، موجودة في `THIRD-PARTY-NOTICES.md`.

</div>

<div align="center">

Made with care by **bisho_cs** · [GitHub repository](https://github.com/besheer2027-ux/GameLagDoctor)

</div>
