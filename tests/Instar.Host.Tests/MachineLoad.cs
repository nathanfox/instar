using System.Diagnostics;

namespace Instar.Host.Tests;

/// <summary>
/// What a timing test's failure says about the machine (M5 T3): whether the test process's thread pool was short of
/// threads (work items waiting) or the machine was short of time for it (few waiting, little CPU used).
/// </summary>
internal static class MachineLoad
{
    public static string Describe()
    {
        using var self = Process.GetCurrentProcess();
        var up = DateTime.Now - self.StartTime;
        return $"thread pool: {ThreadPool.ThreadCount} threads, {ThreadPool.PendingWorkItemCount} items waiting; " +
               $"{Environment.ProcessorCount} processors; this process used {self.TotalProcessorTime.TotalSeconds:F1} s " +
               $"of CPU in {up.TotalSeconds:F1} s";
    }
}
