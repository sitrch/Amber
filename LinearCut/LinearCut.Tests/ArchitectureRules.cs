using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace LinearCut.Tests;

/// <summary>
/// Порт из StageFiller (правило §7 методологии): запрет отладчика в исходниках.
/// </summary>
public class ArchitectureRules
{
    private static readonly string RepoRoot =
        Path.GetFullPath(Path.Combine(Assembly.GetExecutingAssembly().Location,
            "..", "..", "..", "..", ".."));

    private static readonly string SrcRoot = RepoRoot;

    [Fact]
    public void SqliteOpen_IsNotBlockedByFileLockCheck()
    {
        // Регрессия: файл .sqlite на Яндекс.Диске держится открытым клиентом синхронизации,
        // поэтому проверка IsFileLocked (FileShare.None) ошибочно блокировала открытие БД.
        // Проверка блокировки допустима только для .xlsx.
        var src = File.ReadAllText(
            Path.Combine(SrcRoot, "Controls", "DataSettingsControl.xaml.cs"));

        var methodStart = src.IndexOf("private async void OnOpenFileClick");
        Assert.True(methodStart >= 0, "Не найден метод OnOpenFileClick");

        var method = src.Substring(methodStart);
        var lockBlock = method.IndexOf("IsFileLocked(ofd.FileName)");
        Assert.True(lockBlock >= 0, "Проверка IsFileLocked не найдена");

        var guard = method.Substring(0, lockBlock);
        Assert.True(guard.Contains("\".xlsx\"", StringComparison.Ordinal),
            "IsFileLocked должна вызываться только под проверкой расширения .xlsx");
    }

    [Fact]
    public void NoDebuggerCallsInSource()
    {
        var srcFiles = Directory.GetFiles(SrcRoot, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                     && !p.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                     && !p.Contains(Path.DirectorySeparatorChar + "LinearCut.Tests" + Path.DirectorySeparatorChar))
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
