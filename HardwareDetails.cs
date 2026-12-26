using System.Text;
using System.Text.Json;

namespace GameLagDoctor;

/// <summary>
/// Deeper hardware detail than WMI's summary: RAM type, module identity and a plain-language
/// authenticity hint, plus storage type, bus and health. Everything is read locally.
/// </summary>
internal static class HardwareDetails
{
    private static readonly Dictionary<string, string> KnownBrands = new(StringComparer.OrdinalIgnoreCase)
    {
        ["samsung"] = "M", ["kingston"] = "K", ["crucial"] = "CT", ["micron"] = "MT",
        ["hynix"] = "H", ["sk hynix"] = "H", ["corsair"] = "CM", ["adata"] = "AD",
        ["g.skill"] = "F", ["gskill"] = "F", ["team"] = "T", ["teamgroup"] = "T",
        ["patriot"] = "P", ["pny"] = "P", ["apacer"] = "A", ["transcend"] = "T",
        ["silicon power"] = "S", ["lexar"] = "L", ["netac"] = "N", ["klevv"] = "K",
        ["hyperx"] = "K", ["kingmax"] = "K", ["geil"] = "G", ["v-color"] = "V", ["vcolor"] = "V"
    };

    private static string DdrType(int smbios) => smbios switch
    {
        20 => "DDR", 21 => "DDR2", 22 => "DDR2 FB-DIMM", 24 => "DDR3", 26 => "DDR4",
        27 => "LPDDR", 28 => "LPDDR2", 29 => "LPDDR3", 30 => "LPDDR4", 34 => "DDR5",
        35 => "LPDDR5", 36 => "HBM", 37 => "HBM2", 0 => "غير معروف", _ => "نوع " + smbios
    };

    private static string FormFactor(int value) => value switch
    {
        8 => "DIMM", 12 => "SODIMM", 13 => "SRIMM", 0 => "غير معروف", _ => "شكل " + value
    };

    private static string BusType(int value) => value switch
    {
        3 => "ATA", 7 => "USB", 8 => "RAID", 10 => "SAS", 11 => "SATA", 12 => "SD",
        13 => "MMC", 14 => "Virtual", 15 => "File-backed", 16 => "Storage Spaces",
        17 => "NVMe", 18 => "SCM", 19 => "UFS", _ => "غير معروف"
    };

    private static string MediaType(string value) => value switch
    {
        "SSD" => "SSD (قرص حالة صلبة)", "HDD" => "HDD (قرص ميكانيكي)",
        "SCM" => "SCM", _ => "غير معروف"
    };

    private static List<Dictionary<string, string>> RunPowerShellJson(string script)
    {
        var result = new List<Dictionary<string, string>>();
        try
        {
            var output = SystemInspector.RunCapture("powershell.exe", "-NoProfile -NonInteractive -Command \"" + script + "\"", 25000).Output.Trim();
            if (output.Length == 0) return result;
            var start = output.IndexOf('[');
            if (start < 0) start = output.IndexOf('{');
            if (start < 0) return result;
            var json = output[start..].Trim();
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in document.RootElement.EnumerateArray()) result.Add(Flatten(element));
            }
            else if (document.RootElement.ValueKind == JsonValueKind.Object) result.Add(Flatten(document.RootElement));
        }
        catch { }
        return result;
    }

    private static Dictionary<string, string> Flatten(JsonElement element)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (element.ValueKind != JsonValueKind.Object) return map;
        foreach (var property in element.EnumerateObject())
            map[property.Name] = property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString() ?? "",
                JsonValueKind.Null => "",
                JsonValueKind.Undefined => "",
                _ => property.Value.ToString()
            };
        return map;
    }

    public static string BuildMemoryReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine("تفاصيل وحدات الذاكرة (RAM)");
        sb.AppendLine(new string('─', 40));
        var modules = RunPowerShellJson("Get-CimInstance Win32_PhysicalMemory | Select-Object Manufacturer,PartNumber,Capacity,Speed,ConfiguredClockSpeed,SMBIOSMemoryType,FormFactor,DeviceLocator,BankLabel | ConvertTo-Json -Compress");
        if (modules.Count == 0) { sb.AppendLine("تعذر قراءة تفاصيل وحدات الذاكرة."); return sb.ToString(); }

        var flags = new List<string>();
        var brands = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var module in modules)
        {
            var manufacturer = module.GetValueOrDefault("Manufacturer", "").Trim();
            var part = module.GetValueOrDefault("PartNumber", "").Trim();
            var capacity = double.TryParse(module.GetValueOrDefault("Capacity", "0"), out var bytes) ? bytes / 1073741824.0 : 0;
            var rated = module.GetValueOrDefault("Speed", "-");
            var running = module.GetValueOrDefault("ConfiguredClockSpeed", "-");
            var type = DdrType(int.TryParse(module.GetValueOrDefault("SMBIOSMemoryType", "0"), out var t) ? t : 0);
            var form = FormFactor(int.TryParse(module.GetValueOrDefault("FormFactor", "0"), out var f) ? f : 0);
            var slot = module.GetValueOrDefault("DeviceLocator", module.GetValueOrDefault("BankLabel", "منفذ غير معروف"));

            sb.AppendLine($"• {slot}: {capacity:0} GB {type} {form} | {manufacturer} | موديل: {part} | سرعة مسجلة {rated} MHz، شغالة {running} MHz");
            if (!string.IsNullOrWhiteSpace(manufacturer)) brands.Add(manufacturer);
            if (!string.IsNullOrWhiteSpace(part)) parts.Add(part);

            if (string.IsNullOrWhiteSpace(manufacturer) || manufacturer.Equals("Unknown", StringComparison.OrdinalIgnoreCase) || manufacturer.All(c => c == '0') || manufacturer.Equals("Not Specified", StringComparison.OrdinalIgnoreCase))
                flags.Add($"{slot}: اسم الشركة المصنّعة فاضي أو غير معروف — ده من أشهر علامات الوحدات المقلّدة.");
            if (string.IsNullOrWhiteSpace(part) || part.All(c => c == '0') || part.Equals("Undefined", StringComparison.OrdinalIgnoreCase))
                flags.Add($"{slot}: رقم الموديل فاضي أو غير محدد.");
            if (manufacturer.Length > 0 && KnownBrands.TryGetValue(manufacturer, out var prefix) && part.Length > 0 && !part.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                flags.Add($"{slot}: رقم الموديل ({part}) مش بالشكل المعتاد لـ {manufacturer} — يستاهل تتأكد من الوحدة.");
            if (int.TryParse(rated, out var ratedSpeed) && int.TryParse(running, out var runningSpeed) && ratedSpeed > 0 && runningSpeed > 0 && runningSpeed < ratedSpeed * 0.7)
                flags.Add($"{slot}: بتشتغل على {runningSpeed} MHz من {ratedSpeed} MHz — يا إما المنفذ مش مدعوم، يا إما الوحدة مش مواصفاتها الحقيقية.");
        }

        if (brands.Count > 1) sb.AppendLine($"• ملاحظة: الوحدات من شركات مختلفة ({string.Join(", ", brands)}). ده مش عيب، بس بيقلل فرصة عملها مع بعض بنفس السرعة.");
        if (parts.Count == 1 && modules.Count > 1) sb.AppendLine("• كل الوحدات نفس الموديل، وده أفضل حالة للتوافق.");

        sb.AppendLine();
        if (flags.Count == 0) sb.AppendLine("تقييم أولي: كل بيانات الوحدات مكتملة ومتوافقة، ومفيش علامات على إنها غير أصلية.");
        else
        {
            sb.AppendLine("تقييم أولي — علامات تحتاج مراجعة:");
            foreach (var flag in flags) sb.AppendLine("  - " + flag);
        }
        sb.AppendLine("تنبيه: ده استنتاج من بيانات الجهاز (SPD) واسم الشركة ورقم الموديل، مش فحص رسمي من الشركة المصنّعة. الحكم النهائي بيتأكد من الملصق على الوحدة نفسها أو ببرنامج الشركة.");
        return sb.ToString();
    }

    public static string BuildStorageReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine("تفاصيل وحدات التخزين والصحة");
        sb.AppendLine(new string('─', 40));
        var disks = RunPowerShellJson("Get-PhysicalDisk | Select-Object FriendlyName,MediaType,BusType,Size,HealthStatus,OperationalStatus | ConvertTo-Json -Compress");
        var health = RunPowerShellJson("Get-PhysicalDisk | ForEach-Object { $c = $_ | Get-StorageReliabilityCounter -ErrorAction SilentlyContinue; [pscustomobject]@{ FriendlyName = $_.FriendlyName; Wear = $c.Wear; Temperature = $c.Temperature; Hours = $c.PowerOnHours } } | ConvertTo-Json -Compress");
        if (disks.Count == 0) { sb.AppendLine("تعذر قراءة تفاصيل وحدات التخزين."); return sb.ToString(); }

        foreach (var disk in disks)
        {
            var name = disk.GetValueOrDefault("FriendlyName", "غير معروف");
            var size = double.TryParse(disk.GetValueOrDefault("Size", "0"), out var bytes) ? bytes / 1073741824.0 : 0;
            var media = MediaType(disk.GetValueOrDefault("MediaType", ""));
            var bus = BusType(int.TryParse(disk.GetValueOrDefault("BusType", "0"), out var b) ? b : 0);
            var state = disk.GetValueOrDefault("HealthStatus", "غير متاح");
            sb.AppendLine($"• {name}: {size:0} GB | {media} | الوصلة: {bus} | الحالة: {state}");

            var counter = health.FirstOrDefault(item => string.Equals(item.GetValueOrDefault("FriendlyName", ""), name, StringComparison.OrdinalIgnoreCase));
            if (counter != null)
            {
                var wear = counter.GetValueOrDefault("Wear", "");
                var temperature = counter.GetValueOrDefault("Temperature", "");
                var hours = counter.GetValueOrDefault("Hours", "");
                var extra = new List<string>();
                if (!string.IsNullOrWhiteSpace(wear)) extra.Add($"نسبة الاستهلاك {wear}%");
                if (!string.IsNullOrWhiteSpace(temperature)) extra.Add($"الحرارة {temperature}°C");
                if (!string.IsNullOrWhiteSpace(hours)) extra.Add($"ساعات التشغيل {hours}");
                if (extra.Count > 0) sb.AppendLine("   " + string.Join(" · ", extra));
            }
        }
        sb.AppendLine("تنبيه: لو الحالة Warning أو Unhealthy، خد نسخة احتياطية من بياناتك على قرص تاني قبل أي حاجة.");
        return sb.ToString();
    }
}
