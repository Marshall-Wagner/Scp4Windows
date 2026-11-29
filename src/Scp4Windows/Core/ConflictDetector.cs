using System.Diagnostics;

namespace Scp4Windows.Core;

/// <summary>
/// Detects other controller bridges. Two bridges on one controller give games two Xbox pads that both move,
/// which looks like doubled or ghost input.
/// </summary>
public static class ConflictDetector
{
    private static readonly (string Process, string Name)[] Known =
    [
        ("DS4Windows", "DS4Windows"),
        ("ScpTrayApp", "ScpToolkit"),
        ("ScpService", "ScpToolkit"),
        ("ScpServer", "ScpToolkit"),
        ("InputMapper", "InputMapper"),
    ];

    public static IReadOnlyList<string> FindRunning()
    {
        var found = new List<string>();
        foreach (var (process, name) in Known)
        {
            Process[] matches;
            try
            {
                matches = Process.GetProcessesByName(process);
            }
            catch
            {
                continue;
            }
            if (matches.Length > 0 && !found.Contains(name)) found.Add(name);
            foreach (var p in matches) p.Dispose();
        }
        return found;
    }
}
