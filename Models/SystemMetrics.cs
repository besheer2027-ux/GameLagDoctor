namespace GameLagDoctor.Models;

/// <summary>One reading of the two numbers the dashboard shows.</summary>
public readonly record struct SystemMetrics(double CpuPercent, double MemoryPercent);
