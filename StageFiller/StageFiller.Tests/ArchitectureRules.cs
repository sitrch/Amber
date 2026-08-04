using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace StageFiller.Tests;

/// <summary>
/// Правило §7 методологии: запрет отладчика в исходниках.
/// </summary>
public class ArchitectureRules
{
    private static readonly string RepoRoot =
        Path.GetFullPath(Path.Combine(Assembly.GetExecutingAssembly().Location,
            "..", "..", "..", "..", ".."));

    private static readonly string SrcRoot = Path.Combine(RepoRoot, "StageFiller");

    [Fact]
    public void NoDebuggerCallsInSource()
    {
        var srcFiles = Directory.GetFiles(SrcRoot, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                     && !p.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .ToList();

        Assert.NotEmpty(srcFiles);

        var banned = new[] { "Debugger.Launch", "Debugger.Break", "System.Diagnostics.Debugger" };
        var hits = new System.Collections.Generic.List<string>();

        foreach (var f in srcFiles)
        {
            var lines = File.ReadAllLines(f);
            for (int i = 0; i < lines.Length; i++)
            {
                var t = lines[i].Trim();
                if (t.StartsWith("//") || t.StartsWith("/*")) continue;
                foreach (var b in banned)
                    if (t.Contains(b))
                        hits.Add($"{Path.GetFileName(f)}:{i + 1} -> {b}");
            }
        }

        Assert.True(hits.Count == 0,
            "Найдены вызовы отладчика (запрещено §7): " + string.Join("; ", hits));
    }
}
