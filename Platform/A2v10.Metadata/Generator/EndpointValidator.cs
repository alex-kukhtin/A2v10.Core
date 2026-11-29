// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using A2v10.Infrastructure;

namespace A2v10.Metadata;

/* What one endpoint's assembly refuses, reported instead of thrown. The map lists EVERY stage that
 * exists FOR THIS ENDPOINT, because "not checked" has to read on the spot: a missing key is read as
 * a passing one. 'Error' is a string and which stage produced it is the single 'failed' in the map -
 * a second field naming the stage would be a second place to disagree.
 */
public sealed record EndpointValidation(
    String Endpoint, IReadOnlyDictionary<String, String> Checks, String? Error);

/* The beam of goal #1 at the assembly seam: everything the layer can produce for one endpoint,
 * built and thrown away, so what is reported is what threw. Nothing is parsed - not the generated
 * SQL, not the author text spliced into it - and nothing is written. See CLAUDE.md, "Validation:
 * the endpoint assembled, never the file parsed".
 *
 * The stages are chained and stopped at the first throw; the order is dependency and nothing else,
 * and everything after the failure is 'unknown' - requested, not reached, nothing known. The
 * generators throw rather than accumulate, so one error per run is the shape of the loop, not a
 * limitation being tolerated.
 *
 * A stage's exception is a FINDING and is caught here. Anything thrown outside the stages means
 * the tool could not run and escapes into the caller's failure shape - the one distinction this
 * result exists to make.
 */
public sealed class EndpointValidator(DatabaseMetadataProvider _metadataProvider,
    IAppCodeProvider _codeProvider, IServiceProvider _serviceProvider, ILocalizer _localizer)
{
    private const String Declaration = "declaration";
    private const String Schema = "schema";
    private const String Screen = "screen";
    private const String Print = "print";
    private const String Localization = "localization";

    private const String Passed = "passed";
    private const String Failed = "failed";
    private const String Unknown = "unknown";

    public async Task<EndpointValidation> ValidateAsync(String endpointPath)
    {
        /* The base an Id is typed by, as APP.JSON declares it. The database's own answer is the
         * fact (LoadPlatformIdAsync), and this check never goes there - so an application that
         * declares none cannot be validated at all. That is the tool failing to run and not a
         * finding about the endpoint, hence the one throw here that is deliberately not caught.
         */
        var platformId = await _metadataProvider.DeclaredPlatformIdAsync()
            ?? throw new InvalidOperationException(
                "app.json declares no 'platformid'. Validation types an Id without reading the database, so it has nowhere else to read the base from.");

        // the address as it will be printed back: the folder, whichever way the argument spelled it
        var name = endpointPath.NormalizeSlash().Trim('/');

        /* The load is the one stage every address has, whatever stands behind it, and it is also
         * what says WHICH stages follow - so the map is filled in two breaths and not one. A load
         * that fails names nothing further: what this address is, is exactly what was not
         * established, and a stage list guessed for it would be the map lying about the other
         * direction.
         */
        var checks = new Dictionary<String, String>() { [Declaration] = Unknown };
        EndpointMetadata endpoint;
        try
        {
            endpoint = await LoadAsync(endpointPath);
            checks[Declaration] = Passed;
        }
        catch (Exception ex)
        {
            checks[Declaration] = Failed;
            return new EndpointValidation(name, checks, ex.Message);
        }

        // outside the stages: a schema that cannot be read says nothing about the endpoint
        var files = await SchemaFilesAsync(endpoint);
        var stages = StagesOf(endpoint, platformId, files);
        foreach (var (stage, _) in stages)
            checks[stage] = Unknown;

        foreach (var (stage, run) in stages)
        {
            try
            {
                run();
                checks[stage] = Passed;
            }
            catch (Exception ex)
            {
                checks[stage] = Failed;
                /* The OUTERMOST message, where JsonResult.Fail takes the innermost: a wrapper here
                 * is the layer adding the context the bare message lacks ("form 'edit': ..."), and
                 * unwrapping would drop exactly the half that says where to look.
                 */
                return new EndpointValidation(name, checks, ex.Message);
            }
        }
        return new EndpointValidation(name, checks, null);
    }

    /* What can be assembled for this endpoint without a database - a property of its TYPE, read
     * here and not at the builder seam: every member of IModelBuilder is an action against data,
     * so the runtime's dispatch cannot answer this question. The price of the second dispatch is
     * accepted and is the reason the default arm is written as it is: a type this tool has not
     * been taught brings NO stages, which reads as "nothing here was checked" and never as consent.
     *
     * Everything after the load is synchronous by construction: nothing a generator builds touches
     * IO, and a stage that did would be a stage this tool cannot own.
     */
    private (String Stage, Action Run)[] StagesOf(EndpointMetadata endpoint, AppPlatformId platformId, SchemaFiles? files) =>
        endpoint switch
        {
            NormalEndpointMetadata normal =>
            [
                (Schema, () => Schemas(files!)),
                (Screen, () => Screens(normal, platformId)),
                (Print, () => Prints(normal)),
                (Localization, () => Localize(normal.Storage))
            ],
            // a report prints from the page it renders, so it has no blank of its own to resolve
            ReportEndpointMetadata report =>
            [
                (Schema, () => Schemas(files!)),
                (Screen, () => ReportScreen(report, platformId))
            ],
            // a system endpoint: described nowhere, screen and data in code, so the load is all there is
            _ => []
        };

    /* The endpoint as the runtime loads it - whatever kind stands behind the address. For a data
     * endpoint that is its own declaration layered over its storage, seeds checked, names checked,
     * forms baked; the reference graph is linked here too. Files only: none of it asks the database
     * anything.
     */
    private Task<EndpointMetadata> LoadAsync(String endpointPath)
    {
        var (schema, table) = DatabaseMetadataProvider.ParsePath(endpointPath);
        return _metadataProvider.GetEndpointAsync(null, schema, table);
    }

    // the files an endpoint writes itself, each with the schema it is read against
    private sealed record SchemaFiles(JsonSchemaSet Set, IReadOnlyList<(String File, String Schema)> Files);

    private const String OperationSchema = "metadata-operation-json-schema.json";

    /* By the folder's kind, never by '$schema' in the file: the pointer is optional and can be
     * wrong, and a file cannot say what it is - the same rule the loader keeps. A kind that writes a
     * metadata.json and is missing here is the tool not knowing it, so it is not a finding.
     */
    private static String SchemaOf(String kind) => kind switch
    {
        Constants.SchemaNames.Catalog or Constants.SchemaNames.Document or Constants.SchemaNames.Journal
            => "metadata-endpoint-json-schema.json",
        Constants.SchemaNames.Report or Constants.SchemaNames.Enum or Constants.SchemaNames.State
            or Constants.SchemaNames.AccPlan or Constants.SchemaNames.Ledger or Constants.SchemaNames.Autonum
            or Constants.SchemaNames.Profile
            => $"metadata-{kind}-json-schema.json",
        _ => throw new InvalidOperationException($"No schema is known for {kind}/")
    };

    /* metadata.json and the operation files it lists - what the author wrote for THIS address.
     * The files it points at (storage, autonum, a state) are checked when they are validated: the
     * unit stays the endpoint. The list of operations is the loaded one, and the load has already
     * refused a file the list does not name.
     *
     * Schemas come from the application's own @schemas, the copy the editor reads: one format for
     * both, of the package version the application is built with.
     */
    private async Task<SchemaFiles?> SchemaFilesAsync(EndpointMetadata endpoint)
    {
        if (endpoint is not (NormalEndpointMetadata or ReportEndpointMetadata))
            return null;
        var schema = SchemaOf(await _metadataProvider.KindFolderAsync(endpoint.Schema));
        List<(String File, String Schema)> files = [(DatabaseMetadataProvider.MetadataFileName(endpoint.Schema, endpoint.Name), schema)];
        if (endpoint is NormalEndpointMetadata normal)
            files.AddRange(normal.Declaration.Operations.Select(op =>
                (Path.Combine(endpoint.Schema, endpoint.Name, $"{op}{DatabaseMetadataProvider.OperationFileSuffix}").NormalizeSlash(),
                    OperationSchema)));
        var set = JsonSchemaSet.Load(ReadSchema, [.. files.Select(f => f.Schema).Distinct()]);
        return new SchemaFiles(set, files);
    }

    private String? ReadSchema(String file)
    {
        using var stream = _codeProvider.FileStreamRO($"@schemas/{file}");
        if (stream == null)
            return null;
        using var sr = new StreamReader(stream);
        return sr.ReadToEnd();
    }

    /* The file as written, against every key the format has. The one stage that reads the text
     * and not the assembled endpoint, because what it catches never reaches the assembly: a key
     * no type of the loader declares is dropped while the file is read, so the endpoint builds,
     * renders and passes - without it.
     */
    private void Schemas(SchemaFiles files)
    {
        foreach (var (file, schema) in files.Files)
        {
            using var stream = _codeProvider.FileStreamRO(file)
                ?? throw new InvalidOperationException($"{file}: not found");
            using var sr = new StreamReader(stream);
            if (files.Set.Validate(schema, JsonSchemaSet.Parse(sr.ReadToEnd())) is { } finding)
                throw new InvalidOperationException(finding.Format(file));
        }
    }

    /* Every screen of the endpoint, built exactly as EndpointMaterializer builds it - the view (the
     * renderer's, IPageRenderer.BuildPages), the template and the .d.ts map - with the text dropped.
     * No renderer registered is a failed stage, never a skipped one: an unchecked view must not read
     * as a passing one.
     *
     * The set is the BAKED FORMS and not a list of actions: a shape nothing renders (a set, a
     * numbering) has none, and "there is nothing to build" is not a finding. Same reason the
     * template of 'browse' is skipped: it shares the index one, and the materializer refuses to
     * write a second copy of it.
     */
    private void Screens(NormalEndpointMetadata endpoint, AppPlatformId platformId)
    {
        IPageRenderer.Of(_serviceProvider, endpoint.Path).BuildPages(endpoint);
        foreach (var action in endpoint.Forms.Keys)
        {
            var descriptor = new BuilderDescriptor()
            {
                Endpoint = endpoint,
                PlatformUrl = endpoint.PlatformUrl(action),
                PlatformId = platformId,
                // TS only - no batch to gate
                UseGrants = false,
            };

            if (action == Constants.FormNames.Browse)
                continue;

            var ts = new ScriptBuilder(descriptor, isTs: true);
            if (action == Constants.FormNames.Index)
            {
                ts.CreateIndexTemplate();
                ts.CreateIndexMapTS();
            }
            else
            {
                ts.CreateEditTemplate();
                ts.CreateEditMapTS();
            }
        }
    }

    /* A report's screen, which is three refusals in a row: the type names a builder and a page, the builder
     * over a ledger demands a ledger, and the picks - filters, groups, data - resolve against the
     * surface column by column. Then the template and the page are built.
     *
     * Built with NO parameters, which is the first open: a report is drawn before it is run, so
     * the defaults of its own declaration are what a page has to survive (IPageRenderer.BuildPages).
     */
    private void ReportScreen(ReportEndpointMetadata endpoint, AppPlatformId platformId)
    {
        BaseReportBuilder.Create(_serviceProvider, endpoint, platformId, useGrants: false).CreateTemplate();
        IPageRenderer.Of(_serviceProvider, endpoint.Path).BuildPages(endpoint);
    }

    /* The 'Model' of every declared blank, resolved against the shape and turned into SQL. The
     * layout is never read, so this is the whole of what can be checked about paper - and the only
     * artifact with no other beam: a broken screen is seen by opening the page, a broken blank by
     * nobody until someone prints.
     */
    private void Prints(NormalEndpointMetadata endpoint)
    {
        foreach (var form in endpoint.Declaration.PrintForms)
        {
            var blank = PrintRequest.BlankOf(_codeProvider, endpoint, form.Path);
            // built, never run: the gate is not what is checked here
            new PrintSqlBuilder(endpoint.Storage, PrintModel.Parse(blank.Text), head: String.Empty).Build();
        }
    }

    /* The keys spelled from the model - the record's title, the list's tab, the picker, a facet's
     * placeholder (MetadataExtensions.RecordLabel and its neighbours) - against the dictionary they
     * are looked up in, which compares ordinally. A miss is silent: the screen and domain_info show
     * the key itself. The usual one is a default: 'bankaccount' gives 'Bankaccount', while the
     * dictionary was written as 'BankAccount'.
     *
     * Only the name spelled one way nowhere and another way somewhere is refused. An untranslated
     * endpoint has no such name and is not a finding; a name present in both spellings is read
     * correctly, whatever the second one is for.
     *
     * The model stands first in a key - whole ('@[Order]') or before a dot ('@[VatRate.All]') - so
     * only first segments are read. A later one is another name, lower case by rule: a folder
     * ('@Documents.order', '@Reports.stockturnover'), an operation's code.
     */
    private void Localize(TableMetadata table)
    {
        var segments = _localizer.Dictionary.Keys
            .Select(k => k.TrimStart('@').Split('.')[0])
            .ToHashSet(StringComparer.Ordinal);
        foreach (var name in new[] { table.Model, table.CollectionName })
        {
            if (segments.Contains(name))
                continue;
            var other = segments.FirstOrDefault(s => String.Equals(s, name, StringComparison.OrdinalIgnoreCase));
            if (other != null)
                throw new InvalidOperationException(
                    $"No localization key spells '{name}', the dictionary has '{other}': keys are case-sensitive, so @[{name}] shows as the key. " +
                    $"'model' is '{table.Model}' - the folder name in PascalCase unless metadata.json writes it; write the model as the dictionary spells it.");
        }
    }
}
