using Microsoft.Win32;
using System.Collections;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace GameLagDoctor;

internal static class SystemInspector
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private class MemoryStatus
    {
        public uint Length = (uint)Marshal.SizeOf<MemoryStatus>();
        public uint MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    private static ulong _oldIdle, _oldKernel, _oldUser;
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)] private static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatus buffer);
    [StructLayout(LayoutKind.Sequential)] private struct FileTime { public uint Low, High; public ulong Value => ((ulong)High << 32) | Low; }

    public static (double Cpu, double Memory) GetLiveStats()
    {
        double cpu = 0;
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var dt = (kernel.Value - _oldKernel) + (user.Value - _oldUser);
            var di = idle.Value - _oldIdle;
            if (_oldKernel != 0 && dt > 0) cpu = Math.Clamp(100.0 * (dt - di) / dt, 0, 100);
            _oldIdle = idle.Value; _oldKernel = kernel.Value; _oldUser = user.Value;
        }
        var memory = new MemoryStatus();
        GlobalMemoryStatusEx(memory);
        return (cpu, memory.MemoryLoad);
    }

    public static string GetDeviceReport()
    {
        var sb = new StringBuilder();
        var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        var product = key?.GetValue("ProductName")?.ToString() ?? "Windows";
        var displayVersion = key?.GetValue("DisplayVersion")?.ToString() ?? key?.GetValue("ReleaseId")?.ToString() ?? "غير متاح";
        var build = key?.GetValue("CurrentBuildNumber")?.ToString() ?? "غير متاح";
        var memory = new MemoryStatus(); GlobalMemoryStatusEx(memory);
        var computer = QueryWmi("SELECT Manufacturer,Model FROM Win32_ComputerSystem", "Manufacturer", "Model").FirstOrDefault();
        var cpu = QueryWmi("SELECT NumberOfCores,CurrentClockSpeed,MaxClockSpeed,L2CacheSize,L3CacheSize FROM Win32_Processor", "NumberOfCores", "CurrentClockSpeed", "MaxClockSpeed", "L2CacheSize", "L3CacheSize").FirstOrDefault();
        var board = QueryWmi("SELECT Manufacturer,Product,Version FROM Win32_BaseBoard", "Manufacturer", "Product", "Version").FirstOrDefault();
        var bios = QueryWmi("SELECT Manufacturer,SMBIOSBIOSVersion,ReleaseDate FROM Win32_BIOS", "Manufacturer", "SMBIOSBIOSVersion", "ReleaseDate").FirstOrDefault();
        var memoryModules = QueryWmi("SELECT Capacity,Speed,ConfiguredClockSpeed,Manufacturer,PartNumber FROM Win32_PhysicalMemory", "Capacity", "Speed", "ConfiguredClockSpeed", "Manufacturer", "PartNumber");
        var physicalDisks = QueryWmi("SELECT Model,InterfaceType,MediaType,Size,Status FROM Win32_DiskDrive", "Model", "InterfaceType", "MediaType", "Size", "Status");
        var adapters = QueryWmi("SELECT Name,NetEnabled,Speed,MACAddress,Manufacturer FROM Win32_NetworkAdapter WHERE NetEnabled = TRUE", "Name", "NetEnabled", "Speed", "MACAddress", "Manufacturer");
        sb.AppendLine("معلومات الجهاز"); sb.AppendLine(new string('─', 40));
        sb.AppendLine($"نظام التشغيل: {product} {displayVersion} (Build {build})");
        if (computer != null) sb.AppendLine($"الشركة/طراز الجهاز: {computer.GetValueOrDefault("Manufacturer", "غير متاح")} {computer.GetValueOrDefault("Model", "")}");
        if (board != null) sb.AppendLine($"اللوحة الأم: {board.GetValueOrDefault("Manufacturer", "غير متاح")} {board.GetValueOrDefault("Product", "")}");
        if (bios != null) sb.AppendLine($"BIOS: {bios.GetValueOrDefault("Manufacturer", "غير متاح")} {bios.GetValueOrDefault("SMBIOSBIOSVersion", "")}");
        sb.AppendLine($"معمارية البرنامج: {(Environment.Is64BitProcess ? "64 بت" : "32 بت")} | النظام: {(Environment.Is64BitOperatingSystem ? "64 بت" : "32 بت")}");
        sb.AppendLine($"المعالج: {GetCpuName()}");
        sb.AppendLine($"الأنوية: {cpu?.GetValueOrDefault("NumberOfCores", "غير متاح")} | المعالجات المنطقية: {Environment.ProcessorCount}");
        if (cpu != null) sb.AppendLine($"تردد CPU الحالي/الأقصى: {cpu.GetValueOrDefault("CurrentClockSpeed", "غير متاح")} / {cpu.GetValueOrDefault("MaxClockSpeed", "غير متاح")} MHz | L2/L3: {cpu.GetValueOrDefault("L2CacheSize", "-")} / {cpu.GetValueOrDefault("L3CacheSize", "-")} KB");
        sb.AppendLine($"الذاكرة: {memory.TotalPhys / 1073741824.0:0.0} GB إجمالي | {memory.AvailPhys / 1073741824.0:0.0} GB متاح الآن");
        sb.AppendLine($"الذاكرة الافتراضية: {memory.TotalPageFile / 1073741824.0:0.0} GB إجمالي | {memory.AvailPageFile / 1073741824.0:0.0} GB متاح");
        sb.AppendLine(); sb.AppendLine("وحدات RAM");
        if (memoryModules.Count == 0) sb.AppendLine("لا تتوفر تفاصيل وحدات الذاكرة.");
        foreach (var module in memoryModules) { var bytes = ulong.TryParse(module.GetValueOrDefault("Capacity"), out var n) ? n : 0; sb.AppendLine($"• {bytes / 1073741824.0:0.0} GB | {module.GetValueOrDefault("Manufacturer", "-")} | السرعة: {module.GetValueOrDefault("ConfiguredClockSpeed", module.GetValueOrDefault("Speed", "-"))} MHz"); }
        sb.AppendLine(); sb.AppendLine("كروت الشاشة"); sb.AppendLine(new string('─', 40));
        var gpuRoot = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        var count = 0;
        if (gpuRoot != null)
        foreach (var sub in gpuRoot.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsDigit)).OrderBy(n => n))
        {
            using var g = gpuRoot.OpenSubKey(sub);
            var name = g?.GetValue("DriverDesc")?.ToString();
            if (string.IsNullOrWhiteSpace(name)) continue;
            count++; sb.AppendLine($"• {name}");
            sb.AppendLine($"  إصدار التعريف: {g?.GetValue("DriverVersion") ?? "غير متاح"}");
        }
        if (count == 0) sb.AppendLine("تعذر قراءة أسماء كروت الشاشة من سجل Windows.");
        sb.AppendLine(); sb.AppendLine("الأقراص المحلية"); sb.AppendLine(new string('─', 40));
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
        {
            try { if (!drive.IsReady) { sb.AppendLine($"• {drive.Name}: غير جاهز"); continue; }
                var freePct = drive.TotalSize > 0 ? 100.0 * drive.AvailableFreeSpace / drive.TotalSize : 0;
                sb.AppendLine($"• {drive.Name} {drive.DriveFormat}: {drive.TotalSize / 1073741824.0:0.0} GB إجمالي، {drive.AvailableFreeSpace / 1073741824.0:0.0} GB متاح ({freePct:0}%)");
            } catch (Exception ex) { sb.AppendLine($"• {drive.Name}: {ex.Message}"); }
        }
        sb.AppendLine(); sb.AppendLine("تفاصيل الأقراص الفعلية");
        foreach (var d in physicalDisks) { var bytes = ulong.TryParse(d.GetValueOrDefault("Size"), out var n) ? n : 0; sb.AppendLine($"• {d.GetValueOrDefault("Model", "غير معروف")} | {d.GetValueOrDefault("InterfaceType", "-")} | {bytes / 1073741824.0:0.0} GB | الحالة: {d.GetValueOrDefault("Status", "غير متاحة")}"); }
        sb.AppendLine(); sb.AppendLine("محولات الشبكة المتصلة");
        if (adapters.Count == 0) sb.AppendLine("لا توجد محولات متصلة أو تعذر قراءتها.");
        foreach (var a in adapters.Take(12)) { var speed = ulong.TryParse(a.GetValueOrDefault("Speed"), out var bps) ? $"{bps / 1000000.0:0} Mbps" : "سرعة غير متاحة"; sb.AppendLine($"• {a.GetValueOrDefault("Name", "غير معروف")} | {speed}"); }
        sb.AppendLine(); sb.AppendLine("ملحوظة: درجات حرارة المعالج وكرت الشاشة تعتمد على مستشعرات وتعريفات الشركة المصنّعة؛ Windows لا يوفّر قراءة موحّدة لكل الأجهزة.");
        return sb.ToString();
    }

    public static string GetTuningCompatibilityReport()
    {
        var cpu = GetCpuName();
        var system = QueryWmi("SELECT Manufacturer,Model FROM Win32_ComputerSystem", "Manufacturer", "Model").FirstOrDefault();
        var bios = QueryWmi("SELECT Manufacturer,SMBIOSBIOSVersion FROM Win32_BIOS", "Manufacturer", "SMBIOSBIOSVersion").FirstOrDefault();
        var gpus = new List<string>();
        using (var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
        {
            if (root != null)
            foreach (var sub in root.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsDigit)).OrderBy(n => n))
            {
                using var key = root.OpenSubKey(sub);
                var name = key?.GetValue("DriverDesc")?.ToString();
                if (!string.IsNullOrWhiteSpace(name) && !gpus.Contains(name, StringComparer.OrdinalIgnoreCase)) gpus.Add(name.Trim());
            }
        }

        var sb = new StringBuilder();
        var cpuModel = Regex.Match(cpu, @"\bi[3579]-\d{4,5}[A-Z]{0,3}\b", RegexOptions.IgnoreCase).Value;
        var cpuSuffix = Regex.Match(cpuModel, @"[A-Z]+$", RegexOptions.IgnoreCase).Value;
        var intelXtuEligible = cpuSuffix is "K" or "KF" or "HK" or "X" or "XE";
        sb.AppendLine(AppLanguage.T("OVERCLOCK SUPPORT RESULT", "نتيجة دعم كسر السرعة"));
        sb.AppendLine($"{AppLanguage.T("CPU", "المعالج")}: {(cpu.Contains("Intel", StringComparison.OrdinalIgnoreCase) && !intelXtuEligible ? AppLanguage.T("NOT SUPPORTED (locked Intel model)", "لا يدعم كسر السرعة (موديل Intel مقفول)") : AppLanguage.T("NOT AVAILABLE in this build; hardware support is not enough without a verified control adapter.", "غير متاح في النسخة دي؛ دعم القطعة لوحده مش كفاية من غير أداة تحكم مختبرة."))}");
        foreach (var gpu in gpus)
        {
            var state = gpu.Contains("AMD", StringComparison.OrdinalIgnoreCase) || gpu.Contains("Radeon", StringComparison.OrdinalIgnoreCase)
                ? AppLanguage.T("SUPPORT NOT VERIFIED", "الدعم غير مؤكد")
                : AppLanguage.T("NOT AVAILABLE in this build", "غير متاح في النسخة دي");
            sb.AppendLine($"{gpu}: {state}");
        }
        sb.AppendLine(); sb.AppendLine(AppLanguage.T("Detected hardware", "مكونات الجهاز اللي اتكشفت"));
        sb.AppendLine($"{AppLanguage.T("Detected system", "الجهاز اللي اتكشف")}: {system?.GetValueOrDefault("Manufacturer", "Unknown")} {system?.GetValueOrDefault("Model", "")}".Trim());
        sb.AppendLine($"{AppLanguage.T("Processor", "المعالج")}: {cpu}");
        sb.AppendLine($"{AppLanguage.T("Graphics adapters", "كروت الشاشة")}: {(gpus.Count == 0 ? AppLanguage.T("Not detected", "مش متكشفة") : string.Join("; ", gpus))}");
        sb.AppendLine($"{AppLanguage.T("BIOS", "البيوس")}: {bios?.GetValueOrDefault("Manufacturer", "Unknown")} {bios?.GetValueOrDefault("SMBIOSBIOSVersion", "")}".Trim());
        sb.AppendLine();
        sb.AppendLine(AppLanguage.T("Compatibility details", "تفاصيل التوافق"));

        // Intel documents XTU multiplier overclocking only for K/KF/HK/X/XE processor SKUs.
        if (cpu.Contains("Intel", StringComparison.OrdinalIgnoreCase))
        {
            var model = Regex.Match(cpu, @"\bi[3579]-\d{4,5}[A-Z]{0,3}\b", RegexOptions.IgnoreCase).Value;
            var suffix = Regex.Match(model, @"[A-Z]+$", RegexOptions.IgnoreCase).Value;
            var xtuEligible = suffix is "K" or "KF" or "HK" or "X" or "XE";
            sb.AppendLine(xtuEligible
                ? AppLanguage.T("CPU: POTENTIALLY SUPPORTED by Intel XTU; this app has no verified XTU control adapter yet, so automatic overclock is unavailable.", "المعالج: ممكن يدعم Intel XTU، لكن البرنامج لسه ما فيهوش تحكم موثوق بـXTU؛ فكسر السرعة التلقائي مش متاح.")
                : AppLanguage.T("CPU: NOT SUPPORTED for Intel XTU overclocking. This model is locked; voltage and multiplier changes are unavailable.", "المعالج: لا يدعم كسر السرعة عن طريق Intel XTU. الموديل مقفول، وتغيير الفولت أو معامل الضرب مش متاح."));
        }
        else if (cpu.Contains("AMD", StringComparison.OrdinalIgnoreCase))
            sb.AppendLine(AppLanguage.T("CPU: SUPPORT NOT VERIFIED. A compatible AMD control interface and motherboard firmware are required; automatic overclock is unavailable in this build.", "المعالج: الدعم غير مؤكد. لازم واجهة AMD متوافقة والبيوس يسمحوا بالتحكم؛ كسر السرعة التلقائي مش متاح في النسخة دي."));
        else
            sb.AppendLine(AppLanguage.T("CPU: NOT SUPPORTED by a verified tuning interface in this build.", "المعالج: لا توجد واجهة ضبط موثوقة مدعومة في النسخة دي."));

        foreach (var gpu in gpus)
        {
            if (gpu.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
                sb.AppendLine($"{AppLanguage.T("GPU", "الكرت")}: {gpu}\r\n{AppLanguage.T("Status: NOT AVAILABLE in this build. No verified clock change and restore path for this GPU/driver.", "الحالة: غير متاح في النسخة دي. مفيش طريقة موثوقة ومختبرة لتغيير التردد واسترجاعه للكرت والتعريف دول.")}");
            else if (gpu.Contains("AMD", StringComparison.OrdinalIgnoreCase) || gpu.Contains("Radeon", StringComparison.OrdinalIgnoreCase))
                sb.AppendLine($"{AppLanguage.T("GPU", "الكرت")}: {gpu}\r\n{AppLanguage.T("Status: SUPPORT NOT VERIFIED. ADLX and this exact driver/model must expose change and reset operations.", "الحالة: الدعم غير مؤكد. لازم ADLX والتعريف والموديل يسمحوا بالتغيير والاسترجاع.")}");
            else if (gpu.Contains("Intel", StringComparison.OrdinalIgnoreCase))
                sb.AppendLine($"{AppLanguage.T("GPU", "الكرت")}: {gpu}\r\n{AppLanguage.T("Status: NOT SUPPORTED by a verified clock-control adapter in this build.", "الحالة: مفيش أداة موثوقة لتغيير تردد كرت Intel في النسخة دي.")}");
            else
                sb.AppendLine($"{AppLanguage.T("GPU", "الكرت")}: {gpu}\r\n{AppLanguage.T("Status: NOT SUPPORTED by a verified vendor clock-control adapter in this build.", "الحالة: مفيش أداة موثوقة من الشركة لتغيير تردد الكرت ده في النسخة دي.")}");
        }

        sb.AppendLine();
        sb.AppendLine(AppLanguage.T("Result: the app makes no clock or voltage changes during this check. Temporary overclock buttons stay disabled unless the exact hardware and driver support read, write, and restore operations.", "النتيجة: الفحص ما بيغيّرش أي تردد أو فولت. زر كسر السرعة المؤقت هيفضل مقفول لحد ما البرنامج يتأكد إن نفس القطعة والتعريف بيدعموا القراءة والتغيير والاسترجاع."));
        return sb.ToString();
    }

    private static List<Dictionary<string, string>> QueryWmi(string query, params string[] properties)
    {
        var rows = new List<Dictionary<string, string>>(); object? locatorObject = null, serviceObject = null, setObject = null;
        try
        {
            var locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator"); if (locatorType == null) return rows;
            locatorObject = Activator.CreateInstance(locatorType); dynamic locator = locatorObject!;
            serviceObject = locator.ConnectServer(".", @"root\cimv2"); dynamic service = serviceObject!;
            setObject = service.ExecQuery(query); dynamic resultSet = setObject!;
            foreach (object item in (IEnumerable)resultSet)
            {
                var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); dynamic obj = item;
                foreach (var propertyName in properties)
                {
                    object? propertySetObject = null, propertyObject = null;
                    try { dynamic propertySet = obj.Properties_; propertySetObject = propertySet; dynamic property = propertySet.Item(propertyName); propertyObject = property; object? value = property.Value; row[propertyName] = WmiValue(value); }
                    catch { }
                    finally { ReleaseCom(propertyObject); ReleaseCom(propertySetObject); }
                }
                rows.Add(row); ReleaseCom(item);
            }
        }
        catch { }
        finally { ReleaseCom(setObject); ReleaseCom(serviceObject); ReleaseCom(locatorObject); }
        return rows;
    }
    private static string WmiValue(object? value)
    {
        if (value == null) return string.Empty;
        if (value is Array array) return string.Join(", ", array.Cast<object?>().Select(v => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)));
        return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
    }
    private static void ReleaseCom(object? value) { try { if (value != null && Marshal.IsComObject(value)) Marshal.FinalReleaseComObject(value); } catch { } }
    private static string GetCpuName()
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try { using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view); using var key = baseKey.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                var name = key?.GetValue("ProcessorNameString")?.ToString(); if (!string.IsNullOrWhiteSpace(name)) return name.Trim();
            } catch { }
        }
        return "غير متاح";
    }

    public static List<RunningProcessInfo> GetRunningUserProcesses()
    {
        var result = new List<RunningProcessInfo>();
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id == Environment.ProcessId || p.MainWindowHandle == IntPtr.Zero || p.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase)) continue;
                string? path = null; try { path = p.MainModule?.FileName; } catch { }
                result.Add(new RunningProcessInfo(p.Id, p.ProcessName, path, p.WorkingSet64 / 1048576.0));
            }
            catch { }
            finally { p.Dispose(); }
        }
        return result.OrderByDescending(x => x.MemoryMb).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static string ProcessResourceReport()
    {
        var sb = new StringBuilder(); sb.AppendLine("البرامج الظاهرة الشغالة حاليًا (مرتبة حسب استهلاك المعالج)");
        var samples = new List<(Process Process, string Name, TimeSpan Cpu, long Memory)>();
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                try { if (p.Id == Environment.ProcessId || p.MainWindowHandle == IntPtr.Zero || p.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase)) { p.Dispose(); continue; } p.Refresh(); samples.Add((p, p.ProcessName, p.TotalProcessorTime, p.WorkingSet64)); }
                catch { p.Dispose(); }
            }
            var watch = Stopwatch.StartNew(); Thread.Sleep(600); watch.Stop(); var elapsed = Math.Max(0.1, watch.Elapsed.TotalSeconds);
            var rows = new List<(string Name, double Cpu, double Memory)>();
            foreach (var item in samples)
            {
                try { item.Process.Refresh(); var delta = (item.Process.TotalProcessorTime - item.Cpu).TotalSeconds; var cpu = Math.Clamp(delta / elapsed / Math.Max(1, Environment.ProcessorCount) * 100, 0, 100); rows.Add((item.Name, cpu, Math.Max(item.Memory, item.Process.WorkingSet64) / 1048576.0)); }
                catch { }
                finally { item.Process.Dispose(); }
            }
            foreach (var row in rows.OrderByDescending(x => x.Cpu).ThenByDescending(x => x.Memory).Take(30)) sb.AppendLine($"• {row.Name}: CPU {row.Cpu:0.0}% | RAM {row.Memory:0} MB");
            if (rows.Count == 0) sb.AppendLine("لا توجد برامج مستخدم ظاهرة يمكن قراءتها الآن.");
        }
        catch (Exception ex) { sb.AppendLine("تعذر أخذ عينة العمليات: " + ex.Message); }
        return sb.ToString();
    }
    public static string ScanWindows(IProgress<string>? progress = null)
    {
        var sb = new StringBuilder(); sb.AppendLine("نتائج فحص Windows"); sb.AppendLine(new string('─', 40));
        progress?.Report(AppLanguage.T("Checking fixed drives", "بيفحص الأقراص الثابتة"));
        try
        {
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            {
                var pct = drive.TotalSize > 0 ? 100.0 * drive.AvailableFreeSpace / drive.TotalSize : 0;
                if (pct < 10) sb.AppendLine($"⚠ مساحة القرص {drive.Name} منخفضة: {pct:0.0}% متاحة.");
                else sb.AppendLine($"✓ مساحة {drive.Name}: {pct:0.0}% متاحة.");
            }
        } catch (Exception ex) { sb.AppendLine("تعذر فحص الأقراص: " + ex.Message); }
        progress?.Report(AppLanguage.T("Sampling running processes", "بياخد عينة من البرامج الشغالة"));
        sb.AppendLine(); sb.AppendLine(ProcessResourceReport());
        progress?.Report(AppLanguage.T("Checking Windows device status", "بيفحص حالة أجهزة ويندوز"));
        var wmiAvailable = QueryWmi("SELECT Manufacturer FROM Win32_ComputerSystem", "Manufacturer").Count > 0;
        var devices = QueryWmi("SELECT Name,ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0", "Name", "ConfigManagerErrorCode");
        sb.AppendLine(); sb.AppendLine("الأجهزة التي أبلغ Windows عن مشكلة بها:");
        if (devices.Count == 0) sb.AppendLine(wmiAvailable ? "لم يُبلغ Windows عن رموز مشاكل للأجهزة المتصلة." : "تعذر الوصول إلى WMI؛ لم يمكن تأكيد حالة الأجهزة.");
        foreach (var d in devices.Take(80))
        {
            var code = d.GetValueOrDefault("ConfigManagerErrorCode", "?");
            var meaning = code == "22" ? "الجهاز معطّل في Windows؛ قد يكون ذلك مقصودًا" : $"رمز Windows {code}";
            sb.AppendLine($"• {d.GetValueOrDefault("Name", "جهاز غير معروف")} — {meaning}");
        }
        progress?.Report(AppLanguage.T("Reviewing startup apps", "بيراجع برامج بدء التشغيل"));
        var startup = QueryWmi("SELECT Name,Command,Location FROM Win32_StartupCommand", "Name", "Command", "Location");
        sb.AppendLine(); sb.AppendLine($"برامج بدء التشغيل: {startup.Count}");
        foreach (var item in startup.Take(25)) sb.AppendLine($"• {item.GetValueOrDefault("Name", "غير معروف")} | {item.GetValueOrDefault("Location", "")} | {item.GetValueOrDefault("Command", "")}");
        foreach (var check in new[] { (Name: "SFC /verifyonly", File: "sfc.exe", Args: "/verifyonly", Timeout: 900000), (Name: "DISM /ScanHealth", File: "dism.exe", Args: "/Online /Cleanup-Image /ScanHealth", Timeout: 1200000) })
        {
            progress?.Report(check.File == "sfc.exe" ? AppLanguage.T("Verifying Windows system files (this can take several minutes)", "بيتحقق من ملفات ويندوز (الخطوة دي ممكن تاخد كام دقيقة)") : AppLanguage.T("Scanning the Windows image (this can take several minutes)", "بيفحص صورة ويندوز (الخطوة دي ممكن تاخد كام دقيقة)"));
            try { var r = RunCapture(check.File, check.Args, check.Timeout); sb.AppendLine(); sb.AppendLine($"{check.Name} (exit {r.ExitCode}):"); var text = r.Output.Trim(); sb.AppendLine(text.Length > 5000 ? text[..5000] + "\r\n[...output shortened...]" : text); }
            catch (Exception ex) { sb.AppendLine(); sb.AppendLine(check.Name + ": " + ex.Message); }
        }        sb.AppendLine("فحص البرمجيات الخبيثة يتم عبر Microsoft Defender من صفحة الحماية.");
        return sb.ToString();
    }

    public static (int ExitCode, string Output) RunCapture(string file, string args, int timeoutMs)
    {
        using var p = new Process { StartInfo = new ProcessStartInfo(file, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true } };
        p.Start(); using var stdout = new MemoryStream(); using var stderr = new MemoryStream(); var outTask = p.StandardOutput.BaseStream.CopyToAsync(stdout); var errTask = p.StandardError.BaseStream.CopyToAsync(stderr);
        if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } throw new TimeoutException($"{file} لم ينته خلال الوقت المحدد."); }
        Task.WaitAll(new Task[] { outTask, errTask }, TimeSpan.FromSeconds(5)); return (p.ExitCode, Decode(stdout.ToArray()) + Environment.NewLine + Decode(stderr.ToArray()));
    }
    private static string Decode(byte[] bytes)
    {
        if (bytes.Length == 0) return string.Empty;
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        var sample = Math.Min(bytes.Length, 1000); var zeroEven = 0; var zeroOdd = 0;
        for (var i = 0; i < sample; i++) if (bytes[i] == 0) { if ((i & 1) == 0) zeroEven++; else zeroOdd++; }
        if (zeroOdd > sample / 8) return Encoding.Unicode.GetString(bytes);
        if (zeroEven > sample / 8) return Encoding.BigEndianUnicode.GetString(bytes);
        try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); return Encoding.GetEncoding(OperatingSystem.IsWindows() ? (int)GetOEMCP() : 65001).GetString(bytes); }
        catch { return Encoding.UTF8.GetString(bytes); }
    }
    [DllImport("kernel32.dll")] private static extern uint GetOEMCP();

}

internal sealed record RunningProcessInfo(int Id, string Name, string? Path, double MemoryMb);
