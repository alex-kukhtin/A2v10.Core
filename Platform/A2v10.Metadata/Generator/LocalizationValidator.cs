// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using A2v10.Infrastructure;

namespace A2v10.Metadata;

// '@Agent.All' as a dictionary line spells it; 'Used' - the endpoints and the files it was found in
public sealed record MissingLocalizationKey(String Key, IReadOnlyList<String> Used);

// an endpoint whose texts could not be built: not checked, which must not read as translated
public sealed record UnscannedEndpoint(String Endpoint, String Error);

public sealed record LocalizationValidation(String Locale,
    IReadOnlyList<MissingLocalizationKey> Missing, IReadOnlyList<UnscannedEndpoint> Unscanned);

/* The keys the application shows that the dictionary of one language has no value for - the whole
 * application, because the dictionary is one: a key is shared by every screen that shows it.
 *
 * Two sources, one regex over both:
 * - what the AUTHOR wrote: every file of the modules, read as text whatever its extension, except
 *   what is not the author's - the build output and the platform's copies ('@schemas', '@types');
 * - what the PLATFORM generates and no file holds: the screens (ScreenTexts - the ones validate
 *   builds) and the keys it writes into data - seed rows, operation names, monikers, the empty group
 *   of a report. Each of the last comes from the generator that writes it, in its one spelling.
 *
 * Nothing is run and the database is not read. A key composed at run time from a value - in the
 * author's SQL or TS - is in no text and is not seen.
 *
 * A key is missing when the localizer answers it with itself - the very answer the page gets.
 */
public sealed class LocalizationValidator(DatabaseMetadataProvider _metadataProvider,
    IAppCodeProvider _codeProvider, IServiceProvider _serviceProvider, ILocalizer _localizer)
{
    // a name, dotted: '@[Date:2026-12-01]' and the head of a composed key ('@[OpShort.' + ...) are not keys
    private static readonly Regex KeyRegex = new(@"@\[([A-Za-z_]\w*(?:\.[\w\-]+)*)\]", RegexOptions.Compiled);

    /* A key of each platform dictionary - default.* of A2v10.Web.Assets, metadata.* of this package.
     * Both are files of the BUILD (wwwroot/localization); without them every key of the platform
     * would be listed as the application's, so their absence is the tool unable to run.
     */
    private static readonly String[] PlatformProbes = ["Save", "Report.Run"];

    public async Task<LocalizationValidation> ValidateAsync(String locale)
    {
        if (PlatformProbes.FirstOrDefault(k => IsMissing(locale, k)) is { } probe)
            throw new InvalidOperationException(
                $"The platform's dictionary for '{locale}' has no '@{probe}': it is copied to wwwroot/localization by the build - build the application. Or the platform ships no '{locale}'.");
        var platformId = await _metadataProvider.RequireDeclaredPlatformIdAsync();

        var used = new Dictionary<String, SortedSet<String>>(StringComparer.Ordinal);
        void Read(String text, String where)
        {
            foreach (Match m in KeyRegex.Matches(text))
            {
                var key = m.Groups[1].Value;
                if (!used.TryGetValue(key, out var set))
                    used.Add(key, set = new SortedSet<String>(StringComparer.Ordinal));
                set.Add(where);
            }
        }

        var unscanned = new List<UnscannedEndpoint>();
        foreach (var path in _metadataProvider.EndpointPaths())
        {
            try
            {
                var (schema, table) = DatabaseMetadataProvider.ParsePath(path);
                var endpoint = await _metadataProvider.GetEndpointAsync(null, schema, table);
                foreach (var text in GeneratedTexts(endpoint, platformId))
                    Read(text, path);
            }
            catch (Exception ex)
            {
                unscanned.Add(new UnscannedEndpoint(path, ex.Message));
            }
        }

        foreach (var file in _codeProvider.EnumerateAllFilesRecursive("", "*").Where(IsAuthors))
        {
            using var stream = _codeProvider.FileStreamRO(file);
            if (stream == null)
                continue;
            using var sr = new StreamReader(stream);
            Read(sr.ReadToEnd(), file.NormalizeSlash());
        }

        var missing = used
            .Where(kv => IsMissing(locale, kv.Key))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new MissingLocalizationKey($"@{kv.Key}", [.. kv.Value]))
            .ToList();
        return new LocalizationValidation(locale, missing, unscanned);
    }

    private Boolean IsMissing(String locale, String key) =>
        _localizer.Localize(locale, $"@[{key}]", replaceNewLine: false) == $"@{key}";

    /* What the generators write for this endpoint. A type with no arm brings nothing: its screen is
     * in code, and its keys are the platform's.
     */
    private IEnumerable<String> GeneratedTexts(EndpointMetadata endpoint, AppPlatformId platformId)
    {
        switch (endpoint)
        {
            case NormalEndpointMetadata normal:
                foreach (var text in ScreenTexts.Of(_serviceProvider, normal, platformId))
                    yield return text;
                // the names of a set's values and of a numbering (SetRows, AutonumRows)
                foreach (var row in normal.Storage.Rows)
                    foreach (var value in row.Values.Values.OfType<String>())
                        yield return value;
                // the rows of the operation registry (OperationRows)
                foreach (var code in normal.DocumentOperations())
                    yield return MetadataExtensions.OperationLabel(code);
                if (normal.Declaration.Posts().Any())
                    foreach (var key in new PostStatements(normal).MonikerKeys)
                        yield return key;
                break;
            case ReportEndpointMetadata report:
                foreach (var text in ScreenTexts.Of(_serviceProvider, report, platformId))
                    yield return text;
                foreach (var key in BaseReportBuilder.Create(_serviceProvider, report, platformId, useGrants: false).DataKeys())
                    yield return key;
                break;
        }
    }

    /* Not the author's: the build output (DatabaseMetadataProvider.IsBuildOutput), the scripts the
     * deploy writes (SqlDbGenerator.ScriptsFolder - their keys are the generated ones, read above),
     * the platform's copies - a folder of the module named '@...' ('@schemas' holds '@[Key]' in its
     * descriptions) - and the packages of a TS build.
     */
    private static Boolean IsAuthors(String file)
    {
        if (DatabaseMetadataProvider.IsBuildOutput(file))
            return false;
        var segments = file.NormalizeSlash().Split('/');
        var first = segments.SkipWhile(s => s.StartsWith('$')).FirstOrDefault();
        return first != null && !first.StartsWith('@') && first != SqlDbGenerator.ScriptsFolder
            && !segments.Contains("node_modules");
    }
}
