// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Text;
using System.Text.RegularExpressions;

namespace A2v10.Metadata.Tests;

/* The decisions of the layer: CLAUDE.md is a map, loaded into every session that touches the folder, the sections are
 * in decisions/. It was one file, grew to 178 KB and reached a session cut off, silently. Held here: the map stays a
 * map, it names every section where it lies, and a comment naming a section names one that exists.
 */
public partial class DecisionsMapTests
{
    const Int32 MaxMapBytes = 10 * 1024;

    static String RepoPath(String path) => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../..", path));

    const String Layer = "Platform/A2v10.Metadata";
    static readonly String MapPath = RepoPath($"{Layer}/CLAUDE.md");

    // a bare name of the file is this map here; elsewhere it is another area's, unless written with the folder
    static readonly String[] OwnFolders = [Layer, "Platform/A2v10.Metadata.Xaml", "Tests/TestsMetadata"];
    static readonly String[] OtherFolders = ["Platform", "Tests", "Tools", "ReportEngines", "A2v10.Mcp"];

    // section -> the file it lies in, as the map has it: '**[file](...)**', then '- <section> — <hint>'
    static List<(String Section, String File)> ReadMap()
    {
        var result = new List<(String, String)>();
        String? file = null;
        foreach (var line in File.ReadAllLines(MapPath))
        {
            if (MapFileRegex().Match(line) is { Success: true } m)
                file = m.Groups[1].Value;
            else if (line.StartsWith('#'))
                file = null;
            else if (file != null && line.StartsWith("- "))
                result.Add((line[2..].Split(" — ")[0], file));
        }
        return result;
    }

    [Fact]
    public void Map_stays_a_map()
    {
        var size = new FileInfo(MapPath).Length;
        Assert.True(size <= MaxMapBytes,
            $"{Layer}/CLAUDE.md is {size} bytes, the limit is {MaxMapBytes}. A decision goes to its section in decisions/, the map gets a line");
    }

    [Fact]
    public void Map_names_every_section_where_it_lies()
    {
        var inMap = ReadMap().Where(x => x.File.StartsWith("decisions/")).Select(x => $"{x.File}: {x.Section}");
        var inFiles = Directory.EnumerateFiles(RepoPath($"{Layer}/decisions"), "*.md")
            .SelectMany(f => File.ReadLines(f).Where(l => l.StartsWith("## ")).Select(l => $"decisions/{Path.GetFileName(f)}: {l[3..]}"));
        Assert.Equal(inFiles.Order(StringComparer.Ordinal), inMap.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Comment_names_a_section_that_exists()
    {
        var sections = ReadMap().Select(x => x.Section).ToList();
        var own = Sources(OwnFolders).ToHashSet();
        var found = 0;
        var errors = new List<String>();
        foreach (var file in own.Union(Sources(OtherFolders)))
        {
            // a comment wraps anywhere, inside the name too
            var text = WrapRegex().Replace(File.ReadAllText(file, Encoding.UTF8), " ");
            foreach (Match m in ReferenceRegex().Matches(text))
            {
                if (!own.Contains(file) && m.Groups["folder"].Value != "A2v10.Metadata/")
                    continue;
                found++;
                var names = m.Groups["name"].Captures.Select(c => c.Value).ToList();
                if (names.Count == 0)
                    errors.Add($"{Path.GetFileName(file)}: a section is named in double quotes - '{m.Value}'");
                errors.AddRange(names.Where(n => !sections.Any(s => IsNameOf(n, s)))
                    .Select(n => $"{Path.GetFileName(file)}: the map has no section '{n}'"));
            }
        }
        Assert.True(errors.Count == 0, String.Join(Environment.NewLine, errors));
        // a reference spelled another way would leave this test green over nothing
        Assert.True(found > 40, $"only {found} references found");
    }

    // the whole heading or its beginning, cut at a word: "Forms", "Two files in one folder"
    static Boolean IsNameOf(String name, String section) =>
        section.StartsWith(name, StringComparison.Ordinal) && (section.Length == name.Length || !Char.IsLetterOrDigit(section[name.Length]));

    static IEnumerable<String> Sources(IEnumerable<String> folders) =>
        folders.SelectMany(f => Directory.EnumerateFiles(RepoPath(f), "*.cs", SearchOption.AllDirectories))
            .Where(f => !BuildOutputRegex().IsMatch(f));

    [GeneratedRegex(@"^\*\*\[([^\]]+)\]")]
    private static partial Regex MapFileRegex();

    [GeneratedRegex(@"\s*\n[\s*/]*")]
    private static partial Regex WrapRegex();

    [GeneratedRegex("""(?<folder>[\w.]+/)?CLAUDE\.md, (?:"(?<name>[^"]+)"(?: and "(?<name>[^"]+)")?|.{0,30})""")]
    private static partial Regex ReferenceRegex();

    [GeneratedRegex(@"[\\/](bin|obj)[\\/]")]
    private static partial Regex BuildOutputRegex();
}
