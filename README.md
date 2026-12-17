# GameLagDoctor

Windows desktop app for hardware information, Windows diagnostics, Microsoft Defender scans, and reversible gaming performance settings. The interface starts in English, includes Egyptian Arabic, and saves the user's language and light/dark appearance choices.

## Features

- Live CPU and memory usage.
- Hardware and Windows details exposed by the system, including CPU, motherboard, BIOS, RAM, graphics adapters, drives, network adapters, and architecture.
- Diagnostics for drive space, high-resource processes, Plug and Play device status, startup entries, SFC verification, and DISM health checks.
- Microsoft Defender quick and full scans.
- Windows High Performance power plan with restoration on normal application exit.
- Per-process High CPU priority and Windows high-performance GPU preference for the next launch, with prior values restored on normal exit.
- Explanations for PID, ApplicationFrameHost, and process priority.
- Self-contained x86 and x64 Windows builds.

## Requirements

- Windows 10 or later.
- .NET 10 SDK with Windows Desktop targeting support to build from source.
- Administrator access may be needed for some Windows scans or settings.

## Build from source

```powershell
dotnet restore GameLagDoctor.csproj
dotnet build GameLagDoctor.csproj -c Release
```

To publish a self-contained build for either architecture:

```powershell
dotnet publish GameLagDoctor.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts/win-x64
dotnet publish GameLagDoctor.csproj -c Release -r win-x86 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts/win-x86
```

Or run `./build-release.ps1` to build both architectures and create an installer bundle ZIP under the ignored `artifacts` directory. The installer expects the complete bundle and chooses the matching architecture automatically.

## Contact button

To configure the WhatsApp copy button without committing a phone number, set the `GAME_LAG_DOCTOR_WHATSAPP` environment variable to an international number containing the country code, then restart the app. For the current PowerShell session:

```powershell
$env:GAME_LAG_DOCTOR_WHATSAPP = "COUNTRYCODEANDNUMBER"
```

Avoid committing personal contact details or generated installer ZIPs to a public repository.

## Hardware limits

Windows does not expose one universal safe way to overclock every CPU or GPU. GameLagDoctor does not change clock voltage or thermal limits. Overclocking depends on the hardware, firmware, cooling, and vendor tools. Temperature readings also depend on vendor sensors. Diagnostic scans report findings; they do not automatically repair Windows.

## License

No license has been selected yet. Add a license before inviting others to reuse, modify, or redistribute this source.

## إعداد المستودع على GitHub

ارفع ملفات المصدر فقط. ملفات البناء والحزم الناتجة مستبعدة في `.gitignore`. يوجد Workflow يبني نسختَي Windows تلقائيًا عند كل `push` أو Pull Request، ويحفظ حزمة التثبيت كـ Action Artifact لمدة 14 يومًا.

قبل اختيار مستودع عام، راجع بيانات التواصل التي تضيفها واختر ترخيصًا مناسبًا. رقم واتساب لا يُضمّن في المصدر؛ يتطلب تشغيله ضبط متغير البيئة `GAME_LAG_DOCTOR_WHATSAPP` على الجهاز.
