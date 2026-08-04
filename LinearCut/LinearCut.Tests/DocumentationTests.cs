using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace LinearCut.Tests;

/// <summary>
/// Порт из StageFiller (правило §1/2/5 методологии): для каждого
/// Docs/Classes/&lt;Name&gt;.md существует .cs с тем же именем (нет осиротевших доков).
/// </summary>
public class DocumentationTests
{
    private static readonly string RepoRoot =
        Path.GetFullPath(Path.Combine(Assembly.GetExecutingAssembly().Location,
            "..", "..", "..", "..", ".."));

    private static readonly string ClassesDir = Path.Combine(RepoRoot, "Docs", "Classes");

    [Fact]
    public void ClassesDocsFolderExists()
    {
        Assert.True(Directory.Exists(ClassesDir),
            $"Docs/Classes/ не существует. Создай папку и .md под каждый публичный тип. Ожидался: {ClassesDir}");
    }

    [Fact]
    public void NoOrphanDocs_EachMdHasMatchingCs()
    {
        if (!Directory.Exists(ClassesDir)) return;
        var mdFiles = Directory.GetFiles(ClassesDir, "*.md", SearchOption.AllDirectories);
        Assert.NotEmpty(mdFiles);

        var srcRoot = RepoRoot;
        var sharedRoot = Path.Combine(RepoRoot, "..", "Shared");
        var allCs = Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                     && !p.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .Concat(Directory.Exists(sharedRoot)
                ? Directory.GetFiles(sharedRoot, "*.cs", SearchOption.AllDirectories)
                : Enumerable.Empty<string>())
            .Select(Path.GetFileNameWithoutExtension)
            .Select(n => n.EndsWith(".xaml") ? n[..^5] : n)
            .ToHashSet();

        var orphans = mdFiles
            .Select(f => Path.GetFileNameWithoutExtension(f))
            .Where(name => !allCs.Contains(name))
            .ToList();

        Assert.True(orphans.Count == 0,
            "Осиротевшие .md без парного .cs: " + string.Join(", ", orphans));
    }
}
