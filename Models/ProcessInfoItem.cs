namespace GameLagDoctor.Models;

/// <summary>A visible user application, as offered in the performance session list.</summary>
public sealed record ProcessInfoItem(int Id, string Name, string? Path, double MemoryMb)
{
    public string Label => $"{Name}  (PID {Id})";
}

/// <summary>A line the app reports back after a change, kept as a key so it follows the UI language.</summary>
public sealed record OperationMessage(string Key, params object?[] Args)
{
    public string Render() => Core.Loc.Format(Key, Args);
}
