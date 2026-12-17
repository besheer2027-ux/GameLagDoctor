using Microsoft.Win32;
namespace GameLagDoctor;
internal static class AppLanguage
{
    public static bool IsEnglish { get; private set; } = true;
    public static string T(string english, string egyptianArabic) => IsEnglish ? english : egyptianArabic;
    public static void Load()
    {
        try { using var key=Registry.CurrentUser.OpenSubKey(@"Software\GameLagDoctor"); IsEnglish=key?.GetValue("Language")?.ToString()!="ar-EG"; } catch { IsEnglish=true; }
    }
    public static void Toggle()
    {
        IsEnglish=!IsEnglish;
        try { using var key=Registry.CurrentUser.CreateSubKey(@"Software\GameLagDoctor"); key?.SetValue("Language",IsEnglish?"en-US":"ar-EG",RegistryValueKind.String); } catch { }
    }

    public static string Localize(string value)
    {
        if (IsEnglish) return English(value);
        return value
            .Replace("متابعة مباشرة لموارد الجهاز وأدوات عملية لتشخيص Windows وتحسين تشغيل الألعاب.", "تابع استهلاك الكمبيوتر لحظة بلحظة، واستخدم أدوات تساعدك تفهم مشاكل ويندوز وتحسّن تشغيل الألعاب.")
            .Replace("يبدّل خطة الطاقة إلى أعلى أداء متاحة في Windows. يحتفظ بالخطة الحالية لاستعادتها. هذا لا يغيّر تردد القطع ولا يعطّل وسائل الحماية الحرارية.", "بيحوّل خطة الطاقة لأعلى أداء متاح في ويندوز، وبيفتكر خطتك الحالية عشان يرجّعها لما توقفه. مش بيرفع تردد القطع ولا بيعطّل حماية الحرارة.")
            .Replace("اختر برنامجًا يعمل حاليًا لتعيين أولوية CPU إلى High وتفضيل بطاقة الرسوميات عالية الأداء عند تشغيله مجددًا. أعد فتح اللعبة لتطبيق تفضيل GPU. تُستعاد إعدادات التطبيق عند إغلاق GameLagDoctor.", "اختار برنامج شغال عشان ويندوز يديه أولوية أعلى للمعالج، ويفضّل كرت الشاشة الأقوى لما تفتحه تاني. اقفل اللعبة وافتحها عشان اختيار كرت الشاشة يتطبق. الإعدادات بترجع زي ما كانت لما تقفل GameLagDoctor.")
            .Replace("يفحص مساحة الأقراص، والعمليات الأعلى استهلاكًا، وأجهزة PnP، وبرامج بدء التشغيل، ثم يتحقق من ملفات Windows عبر SFC وDISM. الفحص لا يصلح أو يحذف شيئًا تلقائيًا، وقد يستغرق فحص DISM وقتًا طويلًا.", "بيفحص المساحة الفاضية، والبرامج اللي بتستهلك موارد أكتر، والأجهزة اللي ويندوز مبلغ عن مشكلة فيها، وبرامج بدء التشغيل. كمان بيتحقق من ملفات ويندوز بأدوات SFC وDISM من غير ما يصلّح أو يمسح حاجة لوحده. فحص DISM ممكن ياخد وقت.")
            .Replace("يستخدم الفحص محرك Microsoft Defender الموجود في Windows. ستظهر مطالبة تأكيد قبل بدء الفحص، وقد تطلب Windows صلاحية مسؤول. الفحص الكامل قد يستغرق وقتًا طويلًا.", "الفحص بيستخدم Microsoft Defender الموجود في ويندوز. هيطلب منك تأكيد قبل ما يبدأ، وممكن تحتاج تفتح البرنامج بصلاحية مسؤول. الفحص الكامل ممكن ياخد وقت طويل.")
            .Replace("معلومة عن كسر السرعة", "معلومة عن كسر السرعة")
            .Replace("تعذر", "مش قادر")
            .Replace("جارٍ", "جاري")
            .Replace("استخدام المعالج", "استخدام البروسيسور")
            .Replace("استخدام الذاكرة", "استخدام الرام")
            .Replace("الذاكرة", "الرام")
            .Replace("المعالج", "البروسيسور")
            .Replace("الجهاز", "الكمبيوتر")
            .Replace("البرنامج", "البرنامج")
            .Replace("ابدأ الفحص", "ابدأ الفحص")
            .Replace("عرض مواصفات الجهاز", "عرض مواصفات الكمبيوتر")
            .Replace("فحص مشاكل Windows", "فحص مشاكل ويندوز")
            .Replace("مركز أداء الجهاز", "مركز أداء الكمبيوتر")
            .Replace("معلومات الجهاز", "معلومات الكمبيوتر")
            .Replace("فحص الجهاز", "فحص الكمبيوتر")
            .Replace("وضع الألعاب", "وضع الألعاب")
            .Replace("الحماية", "الحماية")
            .Replace("خطة الطاقة", "خطة الطاقة")
            .Replace("تفعيل أعلى أداء", "شغّل أعلى أداء")
            .Replace("إيقاف واستعادة الخطة السابقة", "إيقاف واسترجاع الخطة القديمة")
            .Replace("توجيه أولوية برنامج", "تخصيص الأداء لبرنامج")
            .Replace("تحديث القائمة", "حدّث القائمة")
            .Replace("توجيه الأداء للبرنامج", "خصّص الأداء للبرنامج")
            .Replace("فحص سريع", "فحص سريع")
            .Replace("فحص كامل", "فحص كامل");
    }

    private static string English(string value)
    {
        (string Key,string Value)[] map = {
            ("مركز أداء الجهاز", "Performance Center"), ("جاهز — البيانات تُقرأ من Windows مباشرة", "Ready — live data from Windows"),
            ("أدوات تشخيص Windows", "Windows diagnostics and tuning"), ("لوحة التحكم", "Dashboard"), ("معلومات الجهاز", "Device information"), ("فحص المشاكل", "Diagnostics"), ("وضع الألعاب", "Gaming mode"), ("الحماية", "Security"),
            ("متابعة مباشرة لموارد الجهاز وأدوات عملية لتشخيص Windows وتحسين تشغيل الألعاب.", "Live system monitoring and practical tools for Windows diagnostics and gaming."),
            ("استخدام المعالج", "CPU usage"), ("قراءة حية من Windows", "Live reading from Windows"), ("استخدام الذاكرة", "Memory usage"), ("نسبة الذاكرة المستخدمة", "Memory currently in use"), ("معالجات منطقية", "Logical processors"), ("خيطًا", "threads"), ("Windows 64 بت", "64-bit Windows"), ("Windows 32 بت", "32-bit Windows"),
            ("اختصارات", "Quick actions"), ("عرض مواصفات الجهاز", "View device specifications"), ("فحص مشاكل Windows", "Scan for Windows issues"), ("فتح وضع الألعاب", "Open gaming mode"), ("معلومة عن كسر السرعة", "About overclocking"), ("تغيير تردد المعالج أو بطاقة الرسوميات يحتاج دعمًا خاصًا من القطعة وبرنامج الشركة المصنّعة. هذا التطبيق يعرض وضع طاقة Windows ويتيح أولوية أعلى لبرنامج تختاره؛ لن يتجاوز حدود الحرارة أو الجهد.", "Changing CPU or GPU clock speeds requires hardware and manufacturer software support. This app can switch Windows power plans and raise a selected process priority; it will not bypass thermal or voltage limits."),
            ("ملخص العتاد ونظام التشغيل", "Hardware and operating system"), ("جارٍ قراءة معلومات الجهاز...", "Reading device information..."), ("فحص الجهاز", "System scan"), ("ابدأ الفحص", "Start scan"), ("اضغط ابدأ الفحص لعرض تقرير هذا الجهاز.", "Select Start scan to create a report for this PC."),
            ("خطة الطاقة", "Power plan"), ("تفعيل أعلى أداء", "Enable best performance"), ("إيقاف واستعادة الخطة السابقة", "Stop and restore previous plan"), ("توجيه أولوية برنامج", "Set app priority"), ("تحديث القائمة", "Refresh list"), ("توجيه الأداء للبرنامج", "Apply performance settings"), ("ترددات وكسر سرعة العتاد", "Clock speeds and overclocking"), ("عرض ترددات ومعلومات الجهاز", "View clocks and device information"),
            ("فحص Microsoft Defender", "Microsoft Defender scan"), ("فحص سريع", "Quick scan"), ("فحص كامل", "Full scan"), ("طريقة فتح أمان Windows", "Open Windows Security instructions")
            ,("فحص المشاكل", "Diagnostics"), ("اضغط ابدأ الفحص لعرض تقرير هذا الجهاز.", "Select Start scan to create a report for this PC."),
            ("يبدّل خطة الطاقة إلى أعلى أداء متاحة في Windows. يحتفظ بالخطة الحالية لاستعادتها. هذا لا يغيّر تردد القطع ولا يعطّل وسائل الحماية الحرارية.", "Switches Windows to its best available performance plan and restores the previous plan when disabled. It does not change hardware clock speeds or thermal protections."),
            ("اختر برنامجًا يعمل حاليًا لتعيين أولوية CPU إلى High وتفضيل بطاقة الرسوميات عالية الأداء عند تشغيله مجددًا. أعد فتح اللعبة لتطبيق تفضيل GPU. تُستعاد إعدادات التطبيق عند إغلاق GameLagDoctor.", "Choose a running app to set its CPU priority to High and prefer the high performance GPU the next time it starts. GPU preference takes effect after reopening the app. Settings are restored when GameLagDoctor closes."),
            ("يعرض تقرير الجهاز تردد CPU الحالي والأقصى الذي يبلّغ عنه Windows. لا توجد واجهة موحدة وآمنة ترفع تردد أو فولتية كل المعالجات وكروت الشاشة؛ تفعيل كسر السرعة يعتمد على BIOS وأدوات الشركة المصنعة. وضع أعلى أداء وتفضيل GPU لا يتجاوزان حدود الجهد أو الحرارة.", "The device report shows current and maximum CPU clocks reported by Windows. There is no universal safe interface for changing every CPU or GPU clock and voltage; overclocking depends on BIOS and vendor tools. Power plan and GPU preferences do not bypass thermal or voltage limits."),
            ("يفحص مساحة الأقراص، والعمليات الأعلى استهلاكًا، وأجهزة PnP، وبرامج بدء التشغيل، ثم يتحقق من ملفات Windows عبر SFC وDISM. الفحص لا يصلح أو يحذف شيئًا تلقائيًا، وقد يستغرق فحص DISM وقتًا طويلًا.", "Checks disk space, high resource processes, Plug and Play devices, startup entries, and Windows files using SFC and DISM. It does not automatically repair or delete anything. DISM may take a while."),
            ("يستخدم الفحص محرك Microsoft Defender الموجود في Windows. ستظهر مطالبة تأكيد قبل بدء الفحص، وقد تطلب Windows صلاحية مسؤول. الفحص الكامل قد يستغرق وقتًا طويلًا.", "Uses the Microsoft Defender engine installed in Windows. You will be asked to confirm before scanning; Windows may request administrator access. A full scan can take a long time."),
            ("ملخص العتاد ونظام التشغيل", "Hardware and operating system"), ("الأجهزة التي أبلغ Windows عن مشكلة بها:", "Devices reporting a Windows issue:"), ("العمليات الأعلى استهلاكًا خلال عينة قصيرة", "Highest resource use during a short sample"), ("نتائج فحص Windows", "Windows scan results"), ("الأقراص المحلية", "Local drives"), ("تفاصيل الأقراص الفعلية", "Physical disk details"), ("محولات الشبكة المتصلة", "Connected network adapters"), ("كروت الشاشة", "Graphics cards"), ("وحدات RAM", "RAM modules"), ("لا تتوفر تفاصيل وحدات الذاكرة.", "RAM module details are unavailable."), ("معمارية البرنامج:", "Application architecture:"), ("المعالج:", "Processor:"), ("نظام التشغيل:", "Operating system:"), ("الذاكرة:", "Memory:"), ("الذاكرة الافتراضية:", "Virtual memory:"), ("الأنوية:", "Cores:"), ("اللوحة الأم:", "Motherboard:"), ("الشركة/طراز الجهاز:", "System manufacturer/model:"), ("إصدار التعريف:", "Driver version:"), ("برامج بدء التشغيل:", "Startup entries:"), ("مساحة القرص ", "Disk space "), ("منخفضة:", "is low:"), ("متاحة.", "available."), ("متاح الآن", "available now"), ("إجمالي", "total"), ("الحالة:", "Status:"), ("السرعة:", "Speed:"), ("تعذر قراءة استهلاك العمليات.", "Could not read process usage."), ("لا توجد محولات متصلة أو تعذر قراءتها.", "No connected adapters found or they could not be read."), ("درجات حرارة المعالج وكرت الشاشة تعتمد على مستشعرات وتعريفات الشركة المصنّعة؛ Windows لا يوفّر قراءة موحّدة لكل الأجهزة.", "CPU and GPU temperatures depend on vendor sensors and drivers; Windows does not provide a universal reading for all devices.")
        };
        foreach (var item in map) value=value.Replace(item.Key,item.Value,StringComparison.Ordinal);
        return value;
    }
}
