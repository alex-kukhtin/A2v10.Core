// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace A2v10.Metadata.Tests;

/* Version.props is the version of the packages that import it. What cannot import it is held here:
 * the nuspecs, and the a2meta stamp - the deploy refuses a database stamped with another version.
 */
public partial class VersionTests
{
    // bin/<Configuration>/<tfm> -> the repository root
    static String RepoPath(String path) => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../..", path));

    static String Version => XDocument.Load(RepoPath("Version.props")).Descendants("Version").Single().Value;

    [Theory]
    [InlineData("Platform/A2v10.Web.Assets/A2v10.Web.Assets.nuspec")]
    [InlineData("Platform/A2v10.App.Assets2026/A2v10.App.Assets2026.nuspec")]
    public void Nuspec_has_the_version(String path)
    {
        var version = XDocument.Load(RepoPath(path)).Descendants().Single(e => e.Name.LocalName == "version").Value;
        Assert.Equal(Version, version);
    }

    [GeneratedRegex(@"\[name\] = N'version', \[value\] = N'([^']*)'")]
    private static partial Regex StampRegex();

    [Fact]
    public void Metadata_script_is_stamped_with_the_version()
    {
        var sql = File.ReadAllText(RepoPath("Platform/A2v10.Metadata/SqlScripts/a2v10_metadata.sql"));
        Assert.Equal(Version, StampRegex().Match(sql).Groups[1].Value);
    }
}
