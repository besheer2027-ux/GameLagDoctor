using System.Text.Json;

namespace GameLagDoctor.Infrastructure;

/// <summary>PowerShell behind one interface: no service builds a command line of its own.</summary>
public interface IPowerShellRunner
{
    ProcessResult Run(string script, int timeoutMs);
    void RunDetached(string script);
    IReadOnlyList<IReadOnlyDictionary<string, string>> RunJson(string script, int timeoutMs);
}

public sealed class PowerShellRunner : IPowerShellRunner
{
    private readonly IProcessRunner processRunner;
    public PowerShellRunner(IProcessRunner processRunner) => this.processRunner = processRunner;

    public ProcessResult Run(string script, int timeoutMs) =>
        processRunner.Capture("powershell.exe", "-NoProfile -NonInteractive -Command \"" + script + "\"", timeoutMs);

    public void RunDetached(string script) =>
        processRunner.StartDetached("powershell.exe", "-NoProfile -NonInteractive -WindowStyle Hidden -Command \"" + script + "\"");

    public IReadOnlyList<IReadOnlyDictionary<string, string>> RunJson(string script, int timeoutMs)
    {
        var rows = new List<IReadOnlyDictionary<string, string>>();
        try
        {
            var output = Run(script, timeoutMs).Output.Trim();
            if (output.Length == 0) return rows;
            var start = output.IndexOf('[');
            if (start < 0) start = output.IndexOf('{');
            if (start < 0) return rows;
            using var document = JsonDocument.Parse(output[start..].Trim());
            if (document.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in document.RootElement.EnumerateArray()) rows.Add(Flatten(element));
            }
            else if (document.RootElement.ValueKind == JsonValueKind.Object) rows.Add(Flatten(document.RootElement));
        }
        catch { /* an unavailable CIM class leaves the list empty, exactly as before */ }
        return rows;
    }

    private static IReadOnlyDictionary<string, string> Flatten(JsonElement element)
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
}
