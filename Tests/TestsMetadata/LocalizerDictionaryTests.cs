// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using Microsoft.Extensions.Options;

using A2v10.Infrastructure;
using A2v10.Platform.Web;
using A2v10.Services;

namespace A2v10.Metadata.Tests;

/* Which file a key is read from when several give it: the platform's dictionaries (wwwroot/localization)
 * first, the application's (_localization) after - an application overrides the platform whatever its
 * file is named; within each, the language before the culture. Files on disk, as the server reads them.
 */
public sealed class LocalizerDictionaryTests : IDisposable
{
    private readonly String _root = Path.Combine(Path.GetTempPath(), $"a2loc-{Guid.NewGuid():N}");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private IDictionary<String, String> Read(String locale, params (String File, String Text)[] files)
    {
        foreach (var (file, text) in files)
        {
            var path = Path.Combine(_root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        var options = Options.Create(new AppOptions() { Path = Path.Combine(_root, "app") });
        return new WebLocalizerDictionary(new HostFiles(Path.Combine(_root, "host")),
            new AppCodeProvider(TestHost.Services, options), options).GetLocalizerDictionary(locale);
    }

    [Fact]
    public void The_application_overrides_the_platform_and_the_culture_the_language()
    {
        var map = Read("uk-UA",
            ("host/localization/default.uk.txt", "@Platform=platform\n@ByLanguage=platform\n@ByCulture=platform\n"),
            ("app/_localization/_default.uk.txt", "@ByLanguage=app uk\n@Both=app uk\n"),
            ("app/_localization/_default.uk-UA.txt", "@ByCulture=app uk-UA\n@Both=app uk-UA\n"));

        Assert.Equal("platform", map["@Platform"]);
        Assert.Equal("app uk", map["@ByLanguage"]);
        // read before the platform's 'uk', the application's culture lost to it
        Assert.Equal("app uk-UA", map["@ByCulture"]);
        Assert.Equal("app uk-UA", map["@Both"]);
    }

    // a two-letter locale reads its own files once: no culture to read after them
    [Fact]
    public void A_language_reads_the_language_files()
    {
        var map = Read("uk",
            ("host/localization/default.uk.txt", "@Key=platform\n"),
            ("app/_localization/_default.uk.txt", "@Key=app uk\n"),
            ("app/_localization/_default.uk-UA.txt", "@Key=app uk-UA\n"));

        Assert.Equal("app uk", map["@Key"]);
    }

    private sealed class HostFiles(String root) : IWebHostFilesProvider
    {
        public String MapHostingPath(String path) => Path.Combine(root, path);
    }
}
