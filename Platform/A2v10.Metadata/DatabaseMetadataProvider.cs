// Copyright © 2025-2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Dynamic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Data.SqlClient;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using A2v10.Data;
using A2v10.Data.Interfaces;
using A2v10.Infrastructure;

namespace A2v10.Metadata;

internal sealed record PlatformIdType
{
    public String? DataType { get; set; }
}

public class DatabaseMetadataProvider(DatabaseMetadataCache _metadataCache, IDbContext _dbContext, IAppCodeProvider _codeProvider,
        SqlDbGenerator _sqlDbGenerator)
{
    // the request path: when the metadata may differ from the database, once, under the cache's gate
    public Task CheckDeployAsync(String? dataSource) =>
        _metadataCache.CheckDeployAsync(() => DeployDatabaseAllAsync(dataSource));

    public async Task<DeployDatabaseResult> DeployDatabaseAllAsync(String? dataSource)
    {
        var (tables, roles, grants, boundary, platformId) = await DeployInputsAsync(dataSource);
        return await _sqlDbGenerator.CheckDeployAsync(dataSource, tables, roles, grants, boundary, platformId);
    }

    // 'a2 meta deploy --full': the file only, executed inside full.sql
    public async Task WriteDeployDatabaseAllAsync(String? dataSource)
    {
        var (tables, roles, grants, boundary, platformId) = await DeployInputsAsync(dataSource);
        await _sqlDbGenerator.WriteDeployAsync(dataSource, tables, roles, grants, boundary, platformId);
    }

    /* Everything a deploy is handed, gathered once for its callers. The one place the database is
     * asked about the platform at all before the script runs: that a2meta is there, and that the base
     * it rests on is the declared one.
     */
    private async Task<(IEnumerable<TableMetadata> Tables, IReadOnlyList<AppRole>? Roles,
        IReadOnlyList<(String Endpoint, EndpointGrant Grant)> Grants, IReadOnlyList<BoundaryDimension> Boundary, AppPlatformId PlatformId)>
        DeployInputsAsync(String? dataSource)
    {
        await EnsureMetaAsync(dataSource);
        var platformId = await GetPlatformIdAsync(dataSource);
        await CheckPlatformIdAsync(dataSource, platformId);
        var (tables, grants) = await AllElementsMetadata(dataSource);
        return (tables, await DeclaredRolesAsync(), grants, await BoundaryAsync(dataSource), platformId);
    }

    /* Is the platform in the database? a2meta is created by a2v10_metadata.sql - by full.sql, never
     * by the metadata deploy - and all the deploy reads (the hash, the platformid) lives in it.
     */
    public async Task<Boolean> HasMetaAsync(String? dataSource)
    {
        using var dbConn = await _dbContext.GetDbConnectionAsync(dataSource);
        using var cmd = dbConn.CreateCommand() as SqlCommand
            ?? throw new InvalidOperationException("Invalid Database provider");
        cmd.CommandText = "select schema_id(N'a2meta')";
        return await cmd.ExecuteScalarAsync() is not (null or DBNull);
    }

    public async Task EnsureMetaAsync(String? dataSource)
    {
        if (!await HasMetaAsync(dataSource))
            throw new InvalidOperationException(
                "The database has no a2meta schema: the platform is not deployed to it yet. Run 'a2 meta deploy --full' right after the build of the host.");
    }

    /* The entry point: no load is running yet, so the cache opens one and publishes it whole.
     * Everything below takes that load as a parameter, which is what tells the two roles apart -
     * see EndpointLoad.
     */
    public Task<EndpointMetadata> GetEndpointAsync(String? dataSource, String schema, String table)
    {
        return _metadataCache.GetOrLoadAsync(dataSource, schema, table, LoadAndCheckAsync);
    }

    /* The four phases of a load: 1 build (LoadEndpointAsync, the declaration's bake), 2 link
     * (LinkReferencesAsync), 3 forms (BakeForms), 4 checks (CheckReferencesAsync). 1 and 2 are the
     * descent; 3 and 4 wait until it is over - nothing is half linked then - and run per endpoint, in
     * turn: a check may load another endpoint, which is linked whole and queued behind. A form reads
     * the links and what the targets built in phase 1, and loads nothing; no check reads a form.
     */
    private async Task<EndpointMetadata> LoadAndCheckAsync(EndpointLoad load, String? dataSource, String schema, String table)
    {
        var endpoint = await LoadAsync(load, dataSource, schema, table);
        while (load.NextUnchecked() is { } next)
        {
            if (next is NormalEndpointMetadata normal)
                BakeForms(normal, await GetPlatformIdAsync(dataSource));
            await CheckReferencesAsync(load, next, dataSource);
        }
        return endpoint;
    }

    /* Phases 1 and 2. Build, then link, and between the two the endpoint is put into the load: the
     * graph is cyclic, so a descent that comes back around has to find the instance and return.
     */
    private async Task<EndpointMetadata> LoadAsync(EndpointLoad load, String? dataSource, String schema, String table)
    {
        var found = load.Find(dataSource, schema, table);
        if (found != null)
            return found;
        var endpoint = await LoadEndpointAsync(load, dataSource, schema, table);
        load.Add(dataSource, schema, table, endpoint);
        await LinkReferencesAsync(load, endpoint, dataSource);
        load.Linked(endpoint);
        return endpoint;
    }

    // a reference target must resolve to one of our tables, so a report is not a legal target
    public async Task<NormalEndpointMetadata> GetNormalEndpointAsync(String? dataSource, String schema, String table)
        => await GetEndpointAsync(dataSource, schema, table) as NormalEndpointMetadata
            ?? throw new InvalidOperationException($"Endpoint /{schema}/{table} is not a data endpoint");

    internal async Task<ReportEndpointMetadata> GetReportEndpointAsync(String? dataSource, String schema, String table)
        => await GetEndpointAsync(dataSource, schema, table) as ReportEndpointMetadata
            ?? throw new InvalidOperationException($"Endpoint /{schema}/{table} is not a report");

    private async Task<NormalEndpointMetadata> GetNormalEndpointAsync(EndpointLoad load, String? dataSource, String schema, String table)
        => await LoadAsync(load, dataSource, schema, table) as NormalEndpointMetadata
            ?? throw new InvalidOperationException($"Endpoint /{schema}/{table} is not a data endpoint");

    internal Task<AppPlatformId> GetPlatformIdAsync(String? dataSource)
    {
        return _metadataCache.GetPlatformIdAsync(dataSource, LoadPlatformIdAsync);
    }

    internal T GetOrAddArtifact<T>(String? dataSource, EndpointMetadata endpoint, String key, Func<T> build)
        where T : class =>
        _metadataCache.GetOrAddArtifact(dataSource, endpoint, key, build);

    /* The base an Id rests on. Declared in app.json, that is the answer and no database is read: a
     * load - and so a validate - types an Id from the declaration alone. Not declared, the database is
     * asked; it holds the type once the first deploy made it. Absent in both is an error: guessing a
     * base would not surface as a failure, it would write values of the wrong shape into a live
     * database. The two are compared where the database is read anyway, by the deploy
     * (CheckPlatformIdAsync): the base never changes, and a declaration disagreeing with it is refused
     * there - before, every cold load paid the round trip for that check.
     */
    private async Task<AppPlatformId> LoadPlatformIdAsync(String? dataSource)
    {
        if (await DeclaredPlatformIdAsync() is { } declared)
            return declared;
        return await DatabasePlatformIdAsync(dataSource)
            ?? throw new InvalidOperationException(
                "The 'platformid' type is not defined in the database, and app.json declares no 'platformid' to create it from");
    }

    private async Task<AppPlatformId?> DatabasePlatformIdAsync(String? dataSource) =>
        (await _dbContext.LoadAsync<PlatformIdType>(dataSource, "a2meta.[GetPlatformIdType]"))?.DataType is String fact
            ? AppPlatformId.FromSqlName(fact)
            : null;

    private async Task CheckPlatformIdAsync(String? dataSource, AppPlatformId platformId)
    {
        if (await DatabasePlatformIdAsync(dataSource) is { } fact && fact != platformId)
            throw new InvalidOperationException(
                $"app.json: 'platformid' is '{platformId.SqlTypeName}', but the database rests on '{fact.SqlTypeName}'. The base never changes.");
    }

    internal async Task<AppPlatformId?> DeclaredPlatformIdAsync() =>
        (await AppJsonAsync()).DeclaredPlatformId;

    /* For a check that never reads the database (EndpointValidator, LocalizationValidator): the
     * declaration is the only answer it can have. None declared is the tool unable to run, not a
     * finding - the generators type an Id by the base and have nowhere else to read it from.
     */
    internal async Task<AppPlatformId> RequireDeclaredPlatformIdAsync() =>
        await DeclaredPlatformIdAsync()
            ?? throw new InvalidOperationException(
                "app.json declares no 'platformid'. The generators type an Id by it, and a check does not read the database, so it has nowhere else to read the base from.");

    // rows of a platform table, not a table: they travel to the deploy beside the tables, not among them
    internal async Task<IReadOnlyList<AppRole>?> DeclaredRolesAsync() =>
        (await AppJsonAsync()).Roles;

    // the switch of the rights; read by the runtime only - the deploy writes Grants whatever it says
    internal async Task<Boolean> UseGrantsAsync() =>
        (await AppJsonAsync()).UseGrants;

    // the deploy makes a table per dimension, the users screen a tab per dimension
    internal async Task<IReadOnlyList<BoundaryDimension>> BoundaryAsync(String? dataSource)
    {
        List<BoundaryDimension> dimensions = [];
        foreach (var path in (await AppJsonAsync()).Boundary)
        {
            var (schema, table) = ParsePath(path);
            dimensions.Add(new BoundaryDimension(path, (await GetNormalEndpointAsync(dataSource, schema, table)).Storage));
        }
        return dimensions;
    }

    private Task<AppJson> AppJsonAsync() =>
        _metadataCache.GetAppJsonAsync(async () => AppJson.From(await ReadAppJsonAsync()));

    private async Task<AppJsonMetadata?> ReadAppJsonAsync()
    {
        using var stream = _codeProvider.FileStreamRO("app.json", primaryOnly: true);
        if (stream == null)
            return null;
        using var sr = new StreamReader(stream);
        return JsonConvert.DeserializeObject<AppJsonMetadata>(await sr.ReadToEndAsync());
    }

    /* The kind a folder is written for. The address stays the folder - the file is read from it,
     * the cache is keyed by it, messages name it - and only what the folder IS is asked here: every
     * decision the loader takes by the first segment takes it by this answer instead.
     */
    internal async Task<String> KindFolderAsync(String folder) =>
        (await AppJsonAsync()).Folders.KindOf(folder);

    // the endpoints open to the model - see Mcp/McpIndex
    internal Task<McpIndex> GetMcpIndexAsync() =>
        _metadataCache.GetMcpIndexAsync(() => McpIndex.LoadAsync(_codeProvider, KindFolderAsync));


    /* The endpoint is built here, once, before it is published to the cache: its own
     * declaration comes from its own folder, and the shape it works on is resolved
     * through 'storage'. An endpoint that owns its shape gets Table and Declaration
     * equal - the same instance, not a copy.
     */
    /* The address as the author sees it - what goes into a message they have to act on, so
     * always the path they would open, never the internal (schema, table) pair.
     */
    internal static String MetadataFileName(String schema, String table) =>
        Path.Combine(schema, table, "metadata.json").NormalizeSlash();

    /* A missing file is an address with nothing behind it, not an empty declaration: read as '{}' it
     * was refused for a 'table' the author can see in the very file they meant - when the address
     * itself was wrong (a '\r' from a shell loop). Written out with what cannot be seen.
     */
    private async Task<(String Text, String Hash)> ReadMetadataFileAsync(String schema, String table)
    {
        var fileName = MetadataFileName(schema, table);
        using var stream = _codeProvider.FileStreamRO(fileName)
            ?? throw new InvalidOperationException(
                $"No endpoint at {Literal(Path.Combine(schema, table).NormalizeSlash().TrimEnd('/'))}: {Literal(fileName)} does not exist.");
        using var sr = new StreamReader(stream);
        var text = await sr.ReadToEndAsync();
        // a file of nothing is not '{}': there is nothing to parse, and 'deserialization fails' would send the author to look for a syntax error
        if (String.IsNullOrWhiteSpace(text))
            throw new InvalidOperationException($"{fileName} is empty");
        return (text, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant());
    }

    // a name as it reached us, quoted, with every character that prints as nothing written out
    private static String Literal(String text)
    {
        var sb = new StringBuilder("\"");
        foreach (var c in text)
            sb.Append(c switch
            {
                '\r' => "\\r",
                '\n' => "\\n",
                '\t' => "\\t",
                _ when Char.IsControl(c) || Char.GetUnicodeCategory(c) == UnicodeCategory.Format
                    || (Char.IsWhiteSpace(c) && c != ' ') => $"\\u{(Int32)c:x4}",
                _ => c.ToString()
            });
        return sb.Append('"').ToString();
    }

    /* One of our tables, built from the file that declares it and defaulted from its own
     * folder - never from the folder of whoever asked for it.
     *
     * Takes the text instead of reading it, so that an endpoint which owns its storage builds
     * it from the same read: one file, one read, one hash. Two reads of one file are not only
     * wasted io - they can see two different contents and put a declaration and a shape that
     * never coexisted into the same endpoint.
     *
     * The kind comes in beside the folder, not instead of it: under an alias the two differ, and the
     * table is defaulted from what the folder IS, while its Path is still where the file lies.
     */
    private async Task<TableMetadata> BuildStorageAsync(TableKind kind, String folderKind, String schema, String table, String text, String? hash)
    {
        var storage = JsonConvert.DeserializeObject<TableMetadata>(text, JsonSettings.CamelCaseSerializerSettings)
            ?? throw new InvalidOperationException($"{MetadataFileName(schema, table)}: TableMetadata deserialization fails");
        storage.FileHash = hash;
        storage.SetDefaults(kind, folderKind, schema, table);
        CheckNames(storage, schema, table);
        CheckPlatformColumns(storage, schema, table);
        CheckOnePerTable(storage, schema, table);
        CheckRowKindColumn(storage, schema, table);
        CheckProvenance(storage, schema, table);
        CheckCompanyColumn(storage, schema, table);
        CheckOwnerColumn(storage, schema, table);
        CheckImageColumns(storage, schema, table);
        CheckTraits(storage, schema, table);
        CheckLedgerKeys(storage, schema, table);
        await RegistryRows.LoadAsync(storage, schema, table, _codeProvider);
        return storage;
    }

    /* Columns the platform declares itself and reads by their platform name: a key, the presentation
     * (SqlModelColumnName spells [Name] for a column of that type whatever it is called), a link the
     * platform emits, a stamp the statements write by name, a flag they filter or set (Void, IsSystem,
     * Done), the number of a row. An author column of such a type is a second one standing under the
     * first's name - refused rather than spelled wrong.
     */
    private static readonly ColumnType[] _platformTypes = [ColumnType.Id, ColumnType.NaturalKey, ColumnType.Name,
        ColumnType.Master, ColumnType.Parent, ColumnType.Folder, ColumnType.RowVersion, ColumnType.PlatformId,
        ColumnType.StampUser, ColumnType.StampDate, ColumnType.StampUserNull, ColumnType.StampDateNull,
        ColumnType.Void, ColumnType.IsSystem, ColumnType.Done, ColumnType.RowNumber];

    internal static void CheckPlatformColumns(TableMetadata storage, String schema, String table)
    {
        foreach (var (where, columns) in new[] { ("", storage.Columns) }.Concat(storage.AllDetails().Select(d => ($"details '{d.Path}': ", d.Table.Columns))))
            if (columns.FirstOrDefault(c => _platformTypes.Contains(c.Type)) is { } column)
                throw new InvalidOperationException(
                    $"{MetadataFileName(schema, table)}: {where}[{column.Name}] is '{column.Type}', a column the platform declares itself - it is in the record already, under its own name");
    }

    /* Columns the platform finds by their type, so a table holds one: with two, the first in 'fields'
     * silently wins. The company splits the counter and gives '{p}', the autonum takes the issued
     * number, the row kind says which collection a row lands in. The text says what the other one is.
     */
    private static readonly Dictionary<ColumnType, String> _onePerTable = new()
    {
        [ColumnType.Company] = "A record belongs to one company; another reference to the same catalog is a 'ref'",
        [ColumnType.Autonum] = "The platform issues one number per table; a number typed by hand is a 'string'",
        [ColumnType.RowKind] = "A row is of one kind",
        [ColumnType.Document] = "A row is written by one document, and the unpost deletes by it; a reference to another document is a 'ref'",
        [ColumnType.Moniker] = "A row is written by one writer, and the unpost deletes by it",
        [ColumnType.Direction] = "A row has one sign, and the post and the turnover read it",
    };

    /* What a posting is undone by: the unpost deletes the rows of its writer (PostStatements.UnPost),
     * a procedure's included - by Document or by Moniker, whichever the writer writes (PostStatements.WriterColumn). Asked at the journal's own load - otherwise it surfaced only when a
     * document first posted there, naming the document and not the file that lacks the column.
     */
    // what posts is a document: nothing else has the Done the post and the unpost are guarded by
    internal static void CheckPoster(TableMetadata storage, String file)
    {
        if (storage.Kind != TableKind.Document)
            throw new InvalidOperationException(
                $"{file}: declares 'post', and a {storage.Kind.ToString().ToLowerInvariant()} does not post - only a document does");
    }

    internal static void CheckProvenance(TableMetadata storage, String schema, String table)
    {
        if (storage.IsWrittenByPost && storage.WriterColumns.Count == 0)
            throw new InvalidOperationException(
                $"{MetadataFileName(schema, table)}: has no field of type 'document' or 'moniker'. A posting is undone by the rows of its writer; add 'document' with the 'target' where the documents live, or 'moniker' for writers of tables of their own");
    }

    internal static void CheckOnePerTable(TableMetadata storage, String schema, String table)
    {
        foreach (var (where, t) in new[] { ("", storage) }.Concat(storage.AllDetails().Select(d => ($"details '{d.Path}': ", d.Table))))
            foreach (var (type, why) in _onePerTable)
                if (t.AllColumns(c => c.Type == type).ToList() is { Count: > 1 } found)
                    throw new InvalidOperationException(
                        $"{MetadataFileName(schema, table)}: {where}{String.Join(", ", found.Select(c => $"[{c.Name}]"))} are all '{type}'. {why}");
    }

    /* A set of values, the registry of numberings, the profile: no screen of forms, no user editing a
     * record against rules, no address in the menu to grant. The loader reads these keys for every
     * kind, so here they were read and dropped - the schema refused them, the load did not.
     */
    internal static void CheckFormless(String file, DeclarationMetadata declaration, TableMetadata storage)
    {
        if (storage.HasForms())
            return;
        String[] written = [.. new (String Key, Boolean Written)[] {
                ("forms", declaration.Forms.Count > 0),
                ("rules", declaration.Rules.IsWritten || declaration.Rules.When.Count > 0),
                ("grants", declaration.Grants != null)
            }.Where(k => k.Written).Select(k => $"'{k.Key}'")];
        if (written.Length > 0)
            throw new InvalidOperationException(
                $"{file}: declares {String.Join(", ", written)}, and a {storage.Kind.ToString().ToLowerInvariant()} has no forms, rules or grants - nothing reads them");
    }

    /* The kind of a row is kept in its 'rowKind' column: the load splits the rows by it, the save writes
     * it. Without one the collection loaded, and the first read of its rows failed in SQL.
     */
    internal static void CheckRowKindColumn(TableMetadata storage, String schema, String table)
    {
        foreach (var (key, details) in storage.Details)
            if (details.Kinds.Count > 0 && !details.AllColumns().Any(c => c.Type == ColumnType.RowKind))
                throw new InvalidOperationException(
                    $"{MetadataFileName(schema, table)}: details '{key}' declares kinds ({String.Join(", ", details.Kinds.Keys)}) and no field of type 'rowKind'. The kind of a row is kept there; declare one");
    }

    // a row belongs to its record, and the record to one company
    internal static void CheckCompanyColumn(TableMetadata storage, String schema, String table)
    {
        var file = MetadataFileName(schema, table);
        foreach (var (key, details, _) in storage.AllDetails())
            if (details.Columns.FirstOrDefault(c => c.Type == ColumnType.Company) is { } column)
                throw new InvalidOperationException(
                    $"{file}: [{column.Name}] in '{key}' is 'company'. A row belongs to its record, so the company is a field of the record");
    }

    /* The owner makes the record subordinate - a contract of an agent - and only a catalog is: a record
     * of any other kind belongs to nobody, so nothing would ever filter by it (MetadataExtensions.OwnerColumns).
     */
    internal static void CheckOwnerColumn(TableMetadata storage, String schema, String table)
    {
        if (storage.Kind != TableKind.Catalog && storage.AllColumns(c => c.Type == ColumnType.Owner).FirstOrDefault() is { } column)
            throw new InvalidOperationException(
                $"{MetadataFileName(schema, table)}: [{column.Name}] is 'owner'. A record with an owner is subordinate, and only a catalog is; elsewhere it is a 'ref'");
    }

    /* A blob reference is checked on Save by <model>.<Key> (BlobService.CheckReferencesAsync), so only a
     * root field of a record the user keeps can hold one: in a row it is unaddressed, and unchecked it
     * is a leak (design/blobs.md, "Only a root field"). maxSize is the upload limit of an Image alone.
     */
    internal static void CheckImageColumns(TableMetadata storage, String schema, String table)
    {
        var file = MetadataFileName(schema, table);
        foreach (var (key, details, _) in storage.AllDetails())
            if (details.Columns.FirstOrDefault(c => c.Type == ColumnType.Image) is { } row)
                throw new InvalidOperationException(
                    $"{file}: [{row.Name}] in '{key}' is 'image'. An image is a field of the record, never of a row");
        if (storage.Kind is not (TableKind.Catalog or TableKind.Document) && storage.Columns.FirstOrDefault(c => c.Type == ColumnType.Image) is { } column)
            throw new InvalidOperationException(
                $"{file}: [{column.Name}] is 'image'. Only a catalog or a document holds one");
        if (storage.AllColumns(c => c.MaxSize != null && c.Type != ColumnType.Image).FirstOrDefault() is { } sized)
            throw new InvalidOperationException(
                $"{file}: [{sized.Name}] has 'maxSize', which is the upload limit of an 'image' alone");
    }

    /* The kinds a trait works on. Elsewhere it is silent (hierarchy: Parent comes with a catalog's
     * baseline alone) or breaks late (folders: the list filters by the Folder column a catalog alone
     * has). Tags and attachments hang on a record the user keeps, with its card. Audit is absent: it
     * does nothing on any kind yet.
     */
    private static readonly Dictionary<TableTrait, TableKind[]> _traitKinds = new()
    {
        [TableTrait.Hierarchy] = [TableKind.Catalog],
        [TableTrait.Folders] = [TableKind.Catalog],
        [TableTrait.Tags] = [TableKind.Catalog, TableKind.Document],
        [TableTrait.Attachments] = [TableKind.Catalog, TableKind.Document],
    };

    internal static void CheckTraits(TableMetadata storage, String schema, String table)
    {
        foreach (var trait in storage.Traits)
            if (_traitKinds.TryGetValue(trait, out var kinds) && !kinds.Contains(storage.Kind))
                throw new InvalidOperationException(
                    $"{MetadataFileName(schema, table)}: '{trait.ToString().ToLowerInvariant()}' is a trait of {String.Join(" or ", kinds.Select(k => $"a {k.ToString().ToLowerInvariant()}"))}");
    }

    /* A ledger posts against one chart, and nothing names it but this key - no default, and not the
     * ledger's folder name: ledger/national -> accplan/national is a coincidence, not a rule. Anywhere
     * else the key is refused rather than dropped, and so is 'currency'. That the paths are a chart and
     * a catalog is asked in phase 2, where the targets are linked (LinkReferencesAsync), and later
     * (CheckLedgerColumns).
     */
    internal static void CheckLedgerKeys(TableMetadata storage, String schema, String table)
    {
        var file = MetadataFileName(schema, table);
        if (storage.Kind != TableKind.Ledger)
        {
            if (!String.IsNullOrEmpty(storage.AccPlan))
                throw new InvalidOperationException(
                    $"{file}: 'accplan' names the chart a ledger posts against; {schema}/ is not {Constants.SchemaNames.Ledger}/");
            if (!String.IsNullOrEmpty(storage.Currency))
                throw new InvalidOperationException(
                    $"{file}: 'currency' names the catalog a ledger's legs are kept in; {schema}/ is not {Constants.SchemaNames.Ledger}/");
            return;
        }
        if (String.IsNullOrEmpty(storage.AccPlan))
            throw new InvalidOperationException(
                $"{file}: does not declare 'accplan'. A ledger posts against one chart of accounts: \"accplan\": \"/{Constants.SchemaNames.AccPlan}/<name>\"");
    }

    /* A name becomes a SQL identifier, a TS type or member and a step of a binding path - and only
     * the first of these is quoted. So the rule is what all of them accept: letters, digits and '_',
     * not starting with a digit; letters of any script, as a JS identifier allows. '$' falls out of
     * it and is why the rule exists: it separates what the platform adds to a name
     * (cat.[Agent$TagEntries]), and an author name holding one could spell that table - two CREATE
     * TABLEs collapsing into one, silently.
     *
     * Asked after SetDefaults, so a name derived from the folder is checked with the written ones.
     * The platform's own '$' tables are built in code and never pass through here.
     */
    internal static void CheckNames(TableMetadata storage, String schema, String table)
    {
        var file = MetadataFileName(schema, table);

        void Check(String? name, String what)
        {
            if (String.IsNullOrEmpty(name))
                return;
            if ((Char.IsLetter(name[0]) || name[0] == '_') && name.All(ch => Char.IsLetterOrDigit(ch) || ch == '_'))
                return;
            throw new InvalidOperationException(
                $"{file}: '{name}' ({what}) - a name is letters, digits and '_', not starting with a digit. '$' separates what the platform adds: cat.[Agent$TagEntries]");
        }

        void CheckShape(TableMetadata t, String where)
        {
            Check(t.Table, $"{where}table");
            Check(t.Model, $"{where}model");
            foreach (var column in t.Columns)
                Check(column.Name, $"{where}fields");
        }

        Check(storage.Schema, "schema");
        CheckShape(storage, String.Empty);
        foreach (var (key, details, _) in storage.AllDetails())
        {
            Check(details.DetailsKey, "details");
            /* Refused and never defaulted: singularising the key is the guess SetDefaults refuses
             * to make with a folder name, and only the main table has a default at all. Unwritten,
             * it used to travel empty into the row type ('T'), into the type the rows are saved in
             * (doc.[.Meta.TableType]) and into the envelope ([Rows!T!Array]) - all silently.
             */
            if (String.IsNullOrEmpty(details.Model))
                throw new InvalidOperationException(
                    $"{file}: details '{key}' does not declare 'model'. It names the row type (T<model>) and the type its rows are saved in");
            CheckShape(details, $"details.{key}.");
            foreach (var kind in details.Kinds.Keys)
                Check(kind, $"details.{key}.kinds");
        }

        /* Legal names, composed, may still meet: a type is T{kind}{model}, a row set's array is
         * {kind}{key}, and neither composition knows the others. Two shapes under one type name, or
         * two things under one member of the record, reach the model and the .d.ts as one - silently,
         * the second wins. So the check is on what lands, not on what was written: a repeated
         * 'model' is one way to collide, a kind spelling another collection's name is the other.
         */
        static String RowSetOf(String key, String? kind) =>
            kind == null ? $"details '{key}'" : $"details '{key}' (kind '{kind}')";

        void Unique(IEnumerable<String> landed)
        {
            foreach (var g in landed.GroupBy(x => x).Where(g => g.Count() > 1))
                throw new InvalidOperationException($"{file}: {g.Key} - duplicate name");
        }

        Unique([storage.TypeName, .. storage.AllDetails().SelectMany(d => d.Table.RowSets().Select(rs => rs.Type))]);

        // 'RowsParts' beside 'Parts' inside 'Rows': two collections, one CREATE TABLE. The server compares without case
        foreach (var g in storage.AllDetails().GroupBy(d => d.Table.Table, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            throw new InvalidOperationException(
                $"{file}: details {String.Join(" and ", g.Select(d => $"'{d.Path}'"))} land in one table [{g.Key}]. Rename one of them");

        // the members of an object, the record's or a row's: its columns and an array per row set
        static List<(String Name, String Source)> MembersOf(TableMetadata t, String where) => [
            .. t.AllColumns().Select(c => (c.ModelName, $"{where}field '{c.Name}'")),
            .. t.Details.SelectMany(d => d.Value.RowSets().Select(rs => (rs.Collection, $"{where}{RowSetOf(d.Key, rs.Kind)}")))
        ];

        var members = MembersOf(storage, String.Empty);
        if (storage.HasTags)
            members.Add((Constants.FieldNames.Tags, "the tags trait"));
        Unique(members.Select(m => m.Name));

        /* The data loader refuses these as a property name (FieldInfo.ReservedWords), and it reads the
         * model only when a form opens - long after validate and deploy passed. Checked on what lands,
         * as above: the baseline 'Parent' lands as 'ParentElem' and passes.
         */
        void NotReserved(IEnumerable<(String Name, String Source)> landed)
        {
            foreach (var (name, source) in landed)
                if (FieldInfo.ReservedWords.Contains(name))
                    throw new InvalidOperationException(
                        $"{file}: {source} lands in the model as '{name}', a name the data loader reserves ({String.Join(", ", FieldInfo.ReservedWords)}). Rename it.");
        }

        NotReserved(members);
        foreach (var (key, details, _) in storage.AllDetails())
        {
            var row = MembersOf(details, $"details '{key}', ");
            Unique(row.Select(m => m.Name));
            NotReserved(row);
        }
    }

    /* Endpoints the platform serves itself - no file to read, no shape to build, told apart by their
     * type. Recognised before the folder is asked what it declares, since it declares nothing.
     * A table and not a chain of ifs: HasEndpoint asks the same list.
     */
    private delegate Task<EndpointMetadata> InternalEndpoint(EndpointLoad load, String? dataSource, String schema, String table);

    private static readonly Dictionary<String, InternalEndpoint> _internalEndpoints = new()
    {
        [Constants.SchemaNames.Tag] = (_, _, schema, table) => Task.FromResult<EndpointMetadata>(new TagEndpointMetadata()
        {
            Schema = schema,
            Name = table
        }),
        [Constants.SchemaNames.Operation] = async (load, dataSource, schema, table) => new OperationEndpointMetadata()
        {
            Schema = schema,
            Name = table,
            // through the load like every other storage: the instance is shared, not remade
            Storage = await load.StorageAsync(dataSource, schema, table,
                () => Task.FromResult(TableMetadataDefaults.OperationsTable()))
        },
        [Constants.SchemaNames.User] = async (load, dataSource, schema, table) => new UserEndpointMetadata()
        {
            Schema = schema,
            Name = table,
            Storage = await load.StorageAsync(dataSource, schema, table,
                () => Task.FromResult(TableMetadataDefaults.UsersTable()))
        },
        [Constants.SchemaNames.Admin] = (_, _, _, table) => Task.FromResult<EndpointMetadata>(AdminEndpointMetadata.Create(table)),
        [Constants.SchemaNames.ProfilePage] = (_, _, schema, table) => Task.FromResult<EndpointMetadata>(String.IsNullOrEmpty(table)
            ? new ProfilePageEndpointMetadata() { Schema = schema, Name = table }
            : throw new InvalidOperationException($"'/{schema}/{table}': the profile is one page, '/{schema}'")),
        [Constants.SchemaNames.Attachment] = (_, _, schema, table) => Task.FromResult<EndpointMetadata>(new AttachmentEndpointMetadata()
        {
            Schema = schema,
            Name = table
        })
    };

    // whether a request routed by its folder lands here: a segment of the platform's own, or a file in that folder
    internal Boolean HasEndpoint(String path) =>
        _internalEndpoints.ContainsKey(path.Split('/')[0]) || _codeProvider.IsFileExists(MetadataFileName(path, String.Empty));

    /* The endpoint is built here, once, before it is published to the cache: the table it works
     * on is the same instance for every endpoint that points at it, and its declaration is what
     * that table declares with this file's own declaration on top.
     *
     * The file is read once. The text is deserialized twice, once per type; each picks up the
     * keys it declares, and a key both types declare ('inherit', 'table') is legitimately read
     * twice - see DeclarationMetadata.
     */
    private async Task<EndpointMetadata> LoadEndpointAsync(EndpointLoad load, String? dataSource, String schema, String table)
    {
        if (_internalEndpoints.TryGetValue(schema, out var internalEndpoint))
            return await internalEndpoint(load, dataSource, schema, table);

        var (text, hash) = await ReadMetadataFileAsync(schema, table);
        var declaration = JsonConvert.DeserializeObject<DeclarationMetadata>(text, JsonSettings.CamelCaseSerializerSettings)
            ?? throw new InvalidOperationException($"{MetadataFileName(schema, table)}: DeclarationMetadata deserialization fails");

        /* What the folder IS decides everything below; a folder that is nothing to the platform is
         * refused here with its name, not three calls later as a table with no baseline.
         */
        var kind = await KindFolderAsync(schema);
        if (!kind.IsFolderKind())
            throw new InvalidOperationException(
                $"{MetadataFileName(schema, table)}: '{schema}/' is not a kind of endpoint. A first segment is a kind ({String.Join(", ", MetadataExtensions.FolderKinds.Keys)}) or an alias of one (app.json 'aliases')");
        CheckShapeSource(kind, schema, table, declaration);
        if (kind == Constants.SchemaNames.Document)
            declaration = await LoadOperationsAsync(schema, table, declaration);

        /* An endpoint that owns its shape builds it from the text already in hand; one that points
         * elsewhere asks for the endpoint at that address, because a shared table comes with a
         * shared declaration - what /document says about its columns holds for every operation
         * over it. Both roads end in the same storage cache, so every endpoint pointing at one
         * table still gets one instance.
         *
         * A report takes the first half only - the shape it reads. It lays no behaviour over the
         * journal's, so the declaration fetched here reaches the normal endpoint below and nobody
         * else.
         *
         * The path is there for certain: a kind that may point elsewhere was made to say where by
         * the check above, and a kind that may not never leaves the first branch.
         */
        TableMetadata storage;
        DeclarationMetadata? storageDeclaration = null;
        if (declaration.HasOwnShape)
            // a report never owns a shape (CheckShapeSource), so the folder's kind is a table's here
            storage = await load.StorageAsync(dataSource, schema, table,
                () => BuildStorageAsync(kind.ToTableKind() ?? throw new InvalidOperationException(
                    $"{MetadataFileName(schema, table)}: '{kind}/' declares no table of its own"), kind, schema, table, text, hash));
        else
        {
            var (targetSchema, targetTable) = ParsePath(declaration.SharedShape!);
            CheckSharedShapeTarget(schema, table, declaration, targetSchema, targetTable);
            NormalEndpointMetadata targetEndpoint;
            using (load.Hop(dataSource, schema, table, declaration.SharedShapeKey, targetSchema, targetTable))
                targetEndpoint = await GetNormalEndpointAsync(load, dataSource, targetSchema, targetTable);
            CheckSharedShapeOwnsTable(schema, table, declaration, targetEndpoint);
            storage = targetEndpoint.Storage;
            storageDeclaration = targetEndpoint.Declaration;
        }
        if (kind == Constants.SchemaNames.Document)
            CheckOperationColumn(MetadataFileName(schema, table), declaration, storage);
        if (kind != Constants.SchemaNames.Report)
            CheckFormless(MetadataFileName(schema, table), declaration, storage);

        var grants = EndpointGrants.From(MetadataFileName(schema, table), declaration.Grants,
            declaration.Grants == null ? null : await DeclaredRolesAsync());

        /* The only place that decides which kind of endpoint this is. The discriminator is the
         * folder, not a key in the file: a file cannot lie about what it is. An alias names the
         * folder's kind in app.json, which is the same answer given one step away.
         */
        return kind switch
        {
            Constants.SchemaNames.Report => new ReportEndpointMetadata()
                {
                    Schema = schema,
                    Name = table,
                    // the shape a report reads, resolved from 'surface'. It owns none of it
                    Surface = storage,
                    Report = CheckedReport(text, MetadataFileName(schema, table), storage),
                    FileHash = hash,
                    Grants = grants
                },
            _ => new NormalEndpointMetadata()
                {
                    Schema = schema,
                    Name = table,
                    Storage = storage,
                    // layered first, then read against the shape - both while the endpoint is built,
                    // so what leaves here is finished and nothing has to come back to it
                    Declaration = BakeDeclaration(MergeDeclaration(declaration, storageDeclaration), storage, schema, table),
                    FileHash = hash,
                    Grants = grants
                }
        };
    }

    private static ReportMetadata CheckedReport(String text, String file, TableMetadata surface)
    {
        var report = JsonConvert.DeserializeObject<ReportMetadata>(text, JsonSettings.CamelCaseSerializerSettings)
            ?? throw new InvalidOperationException($"{file}: ReportMetadata deserialization fails");
        report.Check(file, surface);
        return report;
    }

    /* Everything the bake can say is about the file being loaded, and not one of its messages can
     * name it: the bake is handed a table, never an address, and for an endpoint over a shared
     * table the two are different files - a message reading 'not found in /document' sends the
     * author to the wrong one.
     *
     * So the name is put on here, once, at the only level that knows both, rather than threaded
     * through six methods that would each have to remember to pass it on. Nothing loaded through
     * 'storage' is inside this try: that endpoint is built by its own call and carries its own
     * name already, so a message is never prefixed twice.
     */
    private static DeclarationMetadata BakeDeclaration(DeclarationMetadata declaration, TableMetadata storage,
        String schema, String table)
    {
        try
        {
            CheckAutonumColumn(declaration, storage);
            return declaration.Bake(storage);
        }
        // the author's refusals only - all InvalidOperationException; a fault of the platform passes as it is, not as this file's
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException($"{MetadataFileName(schema, table)}: {ex.Message}", ex);
        }
    }

    // phase 3; named by the file for the reason BakeDeclaration is
    private static void BakeForms(NormalEndpointMetadata endpoint, AppPlatformId platformId)
    {
        try
        {
            endpoint.BakeForms(platformId);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException($"{MetadataFileName(endpoint.Schema, endpoint.Name)}: {ex.Message}", ex);
        }
    }

    /* 'autonum' says which numbering to draw from; the column of that type is where the number is
     * written. One without the other is unusable in a way nothing downstream reports - the save has
     * nowhere to put what it was given. The reverse is legitimate and is not checked: a column with
     * no numbering is a document numbered by hand.
     *
     * Called from inside the bake's try, which is what puts the file name on the message.
     */
    private static void CheckAutonumColumn(DeclarationMetadata declaration, TableMetadata storage)
    {
        if (String.IsNullOrEmpty(declaration.Autonum))
            return;
        if (storage.AllColumns().Any(c => c.Type == ColumnType.Autonum))
            return;
        throw new InvalidOperationException(
            $"'autonum' names the numbering '{declaration.Autonum}', but {storage.Path} declares no column of type 'autonum' for the number to land in");
    }

    internal const String OperationFileSuffix = ".operation.json";

    /* A document's operations: every name in 'operations' is a file '<name>.operation.json' beside
     * metadata.json, and every such file is a name in the list. Both ways - a name without a file is
     * an operation that cannot post, a file nobody lists is one that silently does not exist. Read
     * here, with the document's own text, so the endpoint is published whole.
     */
    private async Task<DeclarationMetadata> LoadOperationsAsync(String schema, String table, DeclarationMetadata declaration)
    {
        var folder = Path.Combine(schema, table).NormalizeSlash();
        var files = _codeProvider.EnumerateAllFiles(folder, $"*{OperationFileSuffix}")
            .Select(f => Path.GetFileName(f)[..^OperationFileSuffix.Length])
            .ToList();
        CheckOperations(MetadataFileName(schema, table), table, declaration, files);
        if (declaration.Operations.Count == 0)
            return declaration;

        var operations = new List<OperationDeclaration>();
        foreach (var name in declaration.Operations)
        {
            var fileName = Path.Combine(folder, $"{name}{OperationFileSuffix}").NormalizeSlash();
            using var stream = _codeProvider.FileStreamRO(fileName)
                ?? throw new InvalidOperationException($"{fileName}: not found");
            using var sr = new StreamReader(stream);
            var operation = JsonConvert.DeserializeObject<OperationFileMetadata>(await sr.ReadToEndAsync(),
                JsonSettings.CamelCaseSerializerSettings)
                ?? throw new InvalidOperationException($"{fileName}: OperationFileMetadata deserialization fails");
            operations.Add(ToOperationDeclaration(fileName, table, name, operation));
        }
        return declaration with { OperationDeclarations = operations };
    }

    /* What 'operations' says in metadata.json, checked against the files that lie beside it. The
     * storage (/document, no name of its own) is every document, not one act, so it has none.
     */
    internal static void CheckOperations(String file, String table, DeclarationMetadata declaration, IReadOnlyCollection<String> files)
    {
        var names = declaration.Operations;
        if (names.Count > 0 && String.IsNullOrEmpty(table))
            throw new InvalidOperationException(
                $"{file}: declares 'operations', and this is the storage - every document, not one of them. Declare them on the document that is opened from the menu.");
        foreach (var name in names)
            if (!IsIdentifier(name))
                throw new InvalidOperationException(
                    $"{file}: operation '{name}' - a name is letters, digits and '_', not starting with a digit: it is a file name, a url parameter and the tail of a code");
        if (names.GroupBy(n => n).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new InvalidOperationException($"{file}: operation '{twice.Key}' is listed twice");
        if (names.Count > 0 && declaration.Post != null)
            throw new InvalidOperationException(
                $"{file}: declares both 'operations' and 'post'. Each operation posts in its own way, so 'post' is written in each {OperationFileSuffix} and not here.");
        if (names.FirstOrDefault(n => !files.Contains(n)) is { } noFile)
            throw new InvalidOperationException(
                $"{file}: operation '{noFile}' has no file. Add '{noFile}{OperationFileSuffix}' beside metadata.json.");
        if (files.FirstOrDefault(f => !names.Contains(f)) is { } noName)
            throw new InvalidOperationException(names.Count == 0
                ? $"{file}: '{noName}{OperationFileSuffix}' lies beside it, and it declares no 'operations'. List it there, or remove the file."
                : $"{file}: '{noName}{OperationFileSuffix}' lies beside it and is not in 'operations': [{String.Join(", ", names)}]. List it, or remove the file.");
    }

    private static Boolean IsIdentifier(String name) =>
        name.Length > 0 && !Char.IsDigit(name[0]) && name.All(c => Char.IsLetterOrDigit(c) || c == '_');

    // 'post' is required: an operation IS what posting does, so one without it is a switch that changes nothing
    internal static OperationDeclaration ToOperationDeclaration(String fileName, String document, String name, OperationFileMetadata operation)
    {
        if (operation.Post is not { Count: > 0 } post)
            throw new InvalidOperationException($"{fileName}: declares no 'post'. What posting does is the whole of an operation.");
        static Boolean HasProperties(DeclarationMetadata d) =>
            d.Properties.Count > 0 || d.Array.Properties.Count > 0
            || d.Kinds.Values.Any(k => k.Properties.Count > 0 || k.Array.Properties.Count > 0)
            || d.Details.Values.Any(HasProperties);

        if (operation.Properties.Count > 0 || operation.Details.Values.Any(HasProperties))
            throw new InvalidOperationException(
                $"{fileName}: declares 'properties'. One type serves every operation of the document, so a property of one operation is a test of the Operation column, and that is not generated yet. Put them on the document for now.");
        // the rules become 'when' under the operation's code, and are checked as such by the bake
        return new OperationDeclaration(name, $"{document}.{name}", post, operation.Rules, operation.Details);
    }

    /* Which rows of the table are this document's is told by the column of type 'operation', so every
     * rule that needs to tell them apart needs that column - and one that has it must use it.
     *
     *  - 'operations' writes a code per document into it;
     *  - 'storage' shares the table with other documents, and the code is what separates their rows:
     *    a storage without the column mixes them, and nothing can sort them out again;
     *  - a document with the column, its own table and its own 'post' but no 'operations' puts one
     *    value into it forever: the column carries nothing, and it reads as a missing 'operations';
     *  - the column is never an initial value: where a new document starts is the list and the url.
     */
    internal static void CheckOperationColumn(String file, DeclarationMetadata declaration, TableMetadata storage)
    {
        var column = storage.AllColumns().FirstOrDefault(c => c.IsOperation);
        if (column == null)
        {
            if (declaration.Operations.Count > 0)
                throw new InvalidOperationException(
                    $"{file}: declares 'operations', and {storage.Path} has no field of type 'operation' to hold the code. Add one to its 'fields'.");
            if (!String.IsNullOrEmpty(declaration.Storage))
                throw new InvalidOperationException(
                    $"{file}: 'storage' points at {storage.Path}, which has no field of type 'operation'. The rows of the documents over one table are told apart by it; add one to the 'fields' of {storage.Path}.");
            return;
        }
        if (declaration.HasOwnShape && declaration.Operations.Count == 0 && declaration.Post != null)
            throw new InvalidOperationException(
                $"{file}: has a field of type 'operation' and a 'post' of its own, and no 'operations' - the field would hold one value forever. Add 'operations', or remove the field.");
        if (declaration.InitialValues.ContainsKey(column.Name))
            throw new InvalidOperationException(
                $"{file}: 'initialValues' names [{column.Name}], the operation. Where a new document starts is the first of 'operations', or the one '?Op=' names.");
    }

    /* 'storage' and 'surface' both name another endpoint, and a shape is declared by the endpoint
     * that owns it. Both rules below say that, and they are two because they can be asked at
     * different moments: pointing at yourself is answerable from the path alone, before anything
     * is loaded, and it has to be - the descent would re-enter this very endpoint, which is not
     * in the cache yet.
     *
     * The remaining shape - a and b naming each other - cannot be answered here: it means
     * loading b, which is the descent itself. The descent answers it (EndpointLoad.Hop): a hop
     * that lands on an address still on its own hop is the cycle, named by both paths.
     *
     * The messages name the key the author wrote, never the other one: a report told to fix its
     * 'storage' would be told to fix something it does not have.
     */
    private static void CheckSharedShapeTarget(String schema, String table, DeclarationMetadata declaration,
        String targetSchema, String targetTable)
    {
        if (!String.Equals(schema, targetSchema, StringComparison.OrdinalIgnoreCase)
            || !String.Equals(table, targetTable, StringComparison.OrdinalIgnoreCase))
            return;
        var key = declaration.SharedShapeKey;
        var hint = key == "storage" ? ", or declare 'table' here instead" : "";
        throw new InvalidOperationException($"""
            {MetadataFileName(schema, table)}: '{key}' points at this endpoint itself.
            '{key}': "{declaration.SharedShape}"
            '{key}' names the endpoint that declares the shape, which is never the one declaring '{key}'.
            Point at that endpoint{hint}.
            """);
    }

    private static void CheckSharedShapeOwnsTable(String schema, String table, DeclarationMetadata declaration,
        NormalEndpointMetadata targetEndpoint)
    {
        if (targetEndpoint.Declaration.HasOwnShape)
            return;
        var key = declaration.SharedShapeKey;
        var targetKey = targetEndpoint.Declaration.SharedShapeKey;
        throw new InvalidOperationException($"""
            {MetadataFileName(schema, table)}: '{key}' points at {targetEndpoint.Path}, which declares '{targetKey}' itself.
            '{key}': '{declaration.SharedShape}' - here;
            '{targetKey}': '{targetEndpoint.Declaration.SharedShape}' - there.
            '{key}' is one hop: it names the endpoint that declares the shape, not another one pointing at it.
            Point at {targetEndpoint.Declaration.SharedShape} instead.
            """);
    }

    /* The two layers a declaration comes in: what the shared table declares about itself, and
     * what this endpoint declares on top of it. An endpoint owning its table has no layer below
     * and is returned untouched.
     *
     * The law is one sentence - mine wins - and the shape of the value decides at what
     * granularity: a map merges by key, a set unions, a scalar is all-or-nothing.
     *
     * 'forms' is a map whose value is all-or-nothing. A form is a tree and its nodes carry no
     * names, so there is nothing inside one to address, and the only unit that can be chosen is
     * the whole form: an operation writing its own 'edit' still shows the storage's 'index'.
     *
     * Written as 'own with', so only the keys named here are layered and everything else stays
     * the endpoint's own. What is deliberately not named:
     *
     *   'table'/'storage'/'surface' - where MY shape comes from. Inheriting them would produce a
     *                       declaration naming two of them at once, the one state CheckShapeSource
     *                       exists to make unreachable.
     *   'post'            - what the operation DOES. The table is shared, the act is not: two
     *                       operations over one table post in opposite directions, which is
     *                       most of why they are two.
     *   'printForms'      - the blanks, for the same reason: a blank is paper under one act, and
     *                       two operations over one table print different papers. Storage holds
     *                       the shape and has no act, so there is nothing there to inherit.
     *   'basedOn'         - what may be created from this document: a command of its screen, and
     *                       two documents over one table give rise to different ones.
     *   'fill'            - the fills of the card, for the reason 'printForms' is not.
     *   'grants'          - the rights on an address, and every document over the storage is an
     *                       address of its own. Read off the endpoint's file before this merge.
     */
    private static DeclarationMetadata MergeDeclaration(DeclarationMetadata own, DeclarationMetadata? storage)
    {
        if (storage == null)
            return own;
        return own with
        {
            InitialValues = MergeByKey(own.InitialValues, storage.InitialValues),
            Rules = RuleMetadata.Merge(own.Rules, storage.Rules),
            Properties = RuleMetadata.ByKey(own.Properties, storage.Properties),
            Array = new() { Properties = RuleMetadata.ByKey(own.Array.Properties, storage.Array.Properties) },
            Kinds = MergeKinds(own.Kinds, storage.Kinds),
            Autonum = Mine(own.Autonum, storage.Autonum),
            Details = MergeDetails(own.Details, storage.Details),
            Forms = MergeByKey(own.Forms, storage.Forms)
        };
    }

    private static String? Mine(String? own, String? storage) =>
        String.IsNullOrEmpty(own) ? storage : own;

    private static Dictionary<String, T> MergeByKey<T>(Dictionary<String, T> own, Dictionary<String, T> storage)
    {
        if (storage.Count == 0)
            return own;
        var merged = new Dictionary<String, T>(storage);
        foreach (var (key, value) in own)
            merged[key] = value;
        return merged;
    }

    /* The merge law itself lives on RuleMetadata.Merge - it is asked on two axes (storage under
     * operation here, collection under row kind in DeclarationMetadata.RulesFor) and one law
     * with two implementations is one law that can drift.
     *
     * Kinds layer by kind key, and inside a kind by the same law: an operation refining the
     * rules of one kind says nothing about the others.
     */
    private static Dictionary<String, KindDeclarationMetadata> MergeKinds(
        Dictionary<String, KindDeclarationMetadata> own, Dictionary<String, KindDeclarationMetadata> storage)
    {
        if (storage.Count == 0)
            return own;
        var merged = new Dictionary<String, KindDeclarationMetadata>(storage);
        foreach (var (key, value) in own)
            merged[key] = storage.TryGetValue(key, out var below)
                ? new KindDeclarationMetadata()
                {
                    Rules = RuleMetadata.Merge(value.Rules, below.Rules),
                    Properties = RuleMetadata.ByKey(value.Properties, below.Properties),
                    Array = new() { Properties = RuleMetadata.ByKey(value.Array.Properties, below.Array.Properties) }
                }
                : value;
        return merged;
    }

    /* Rows layer the same way rows are shaped: by detail name, which is a key of the shared
     * TableMetadata.Details, so the two sides are talking about the same collection.
     */
    private static Dictionary<String, DeclarationMetadata> MergeDetails(
        Dictionary<String, DeclarationMetadata> own, Dictionary<String, DeclarationMetadata> storage)
    {
        if (storage.Count == 0)
            return own;
        var merged = new Dictionary<String, DeclarationMetadata>(storage);
        foreach (var (key, value) in own)
            merged[key] = MergeDeclaration(value, storage.GetValueOrDefault(key));
        return merged;
    }

    /* Where the shape comes from is declared, never guessed.
     *
     * Three keys on one axis - 'table' (my own), 'storage' (a table declared elsewhere, which I
     * write to), 'surface' (a shape I only read) - and which are legal is decided per folder:
     * 'table' or 'storage' for the kinds that render (document, catalog, journal - an operation,
     * or a second address with screens of its own over the same rows), 'surface' for a report,
     * which owns no table and therefore never reaches deploy, 'table' alone for a set, nothing at
     * all for the numbering registry, whose names default. Writing the wrong key never moves an
     * endpoint into another rule - it is an error naming the rule it broke.
     *
     * There used to be a default - an absent 'storage' under document/ meant the shared
     * doc.Documents - and it was the single place in the format where writing nothing meant
     * *someone else's* table, while everywhere else writing nothing means your own. Nothing
     * replaces it: both readings of an undeclared endpoint are plausible and the wrong one is
     * silent, so the file is asked instead of guessed at. The same reasoning brought the report
     * in here: an unasked report built an empty shape out of its own file and reported nothing.
     *
     * An empty {} gets the same message as a file with other keys and none of these: 'the file is
     * empty' would say less than 'nothing says where the shape comes from'. A missing file never
     * gets here (ReadMetadataFileAsync) - its fix is the address, not a key.
     *
     * The rules are asked by kind and the messages name the folder: under an alias the two differ.
     */
    internal static void CheckShapeSource(String kind, String schema, String table, DeclarationMetadata declaration)
    {
        var hasTable = !String.IsNullOrEmpty(declaration.Table);
        var hasStorage = !String.IsNullOrEmpty(declaration.Storage);
        var hasSurface = !String.IsNullOrEmpty(declaration.Surface);
        var file = MetadataFileName(schema, table);

        // asked of every kind, before the early returns: on an own table 'fixed' hid rows that no other address shows
        if (declaration.Fixed.Count > 0 && !hasStorage)
            throw new InvalidOperationException(
                $"{file}: declares 'fixed' without 'storage'. 'fixed' limits this endpoint over the table it shares ('storage'); without 'storage' the endpoint is the whole of its table, and there is nothing to limit.");

        /* One registry at one address: its names default and a written 'table' wins (SetDefaults).
         * Nothing to point elsewhere with - a second address to it would address nothing, as for a
         * set, and it reads no shape but its own.
         */
        if (kind == Constants.SchemaNames.Autonum)
        {
            if (hasStorage || hasSurface)
                throw new InvalidOperationException($"""
                    {file}: declares '{(hasStorage ? "storage" : "surface")}', which {kind}/ may not do.
                      The numbering registry has one address and its table defaults; the numberings are declared under 'autonums'.
                    """);
            return;
        }

        // a row per user, one address: nothing to point elsewhere with
        if (kind == Constants.SchemaNames.Profile)
        {
            if (hasStorage || hasSurface)
                throw new InvalidOperationException(
                    $"{file}: declares '{(hasStorage ? "storage" : "surface")}', which {kind}/ may not do. The profile is one table of its own; its slots are 'fields'.");
            return;
        }

        if (kind == Constants.SchemaNames.Report)
        {
            if (hasTable || hasStorage)
            {
                var owning = hasTable ? "table" : "storage";
                throw new InvalidOperationException($"""
                    {file}: declares '{owning}', which a report may not do.
                      A report is a window into a shape declared elsewhere: it owns no table and writes to none.
                      Declare "surface": "<path to a journal>" instead.
                    """);
            }
            if (!hasSurface)
                throw new InvalidOperationException($"""
                    {file}: does not declare 'surface', so nothing says which shape this report reads.
                      Add "surface": "/journal/<name>".
                      There is no default: an absent 'surface' is not a shape of the report's own.
                    """);
            return;
        }

        if (hasSurface)
            throw new InvalidOperationException($"""
                {file}: declares 'surface', which only a report may do.
                  'surface' names a shape that is read and never written; every other kind works on data of its own.
                  Declare "table": "<TableName>" instead.
                """);

        /* The kinds that render: a second endpoint over one table is a second window on the same
         * rows - an operation of a document, a catalog or a journal with its own screens and its own
         * address. A set has no screen, so a second address to it would be an address to nothing.
         */
        if (kind is not (Constants.SchemaNames.Document or Constants.SchemaNames.Catalog or Constants.SchemaNames.Journal))
        {
            if (hasStorage)
                throw new InvalidOperationException($"""
                    {file}: declares 'storage', which '{kind}/' may not do.
                      'storage' is a second endpoint over one table, with screens of its own; a set has no screens.
                      Declare "table": "<TableName>" instead.
                    """);
            if (!hasTable)
                throw new InvalidOperationException($"""
                    {file}: does not declare 'table', so nothing says where the data lives.
                      Add "table": "<TableName>".
                      There is no default: a table name is never derived from the folder name.
                    """);
            return;
        }

        if (hasTable == hasStorage)
            throw new InvalidOperationException(hasTable
                ? $"""
                    {file}: declares both 'table' and 'storage'. These are two different layouts:
                        "table":   "{declaration.Table}" - this endpoint has its own table;
                        "storage": "{declaration.Storage}" - this endpoint is a second one over a table declared elsewhere.
                      Keep one.
                    """
                : $"""
                    {file}: declares neither 'table' nor 'storage', so nothing says where the data lives.
                        "table":   "<TableName>"     - if this endpoint has its own table;
                        "storage": "/{kind}/<name>" - if it is a second one over a table declared elsewhere (a document over a shared table, a second screen).
                      There is no default: an absent 'table' is not a shared table and not a derived name.
                    """);
    }

    /* The address of an endpoint: the folder, two segments. One segment is a registry with no name
     * of its own (/autonum, /operation). A third is refused, never dropped: it used to be cut off
     * silently, and while only paths the platform composed from a metadata.json folder came here
     * that was unreachable - now a 'model: $meta' written by hand in a deeper folder comes here too,
     * and truncating it would serve another endpoint's data under this one's screen.
     */
    internal static (String schema, String table) ParsePath(String path)
    {
        var split = path.RemoveHeadSlash().ToLowerInvariant().Split('/', StringSplitOptions.RemoveEmptyEntries);
        return split.Length switch
        {
            1 => (split[0], String.Empty),
            2 => (split[0], split[1]),
            _ => throw new InvalidOperationException(
                $"'{path}': the metadata layer is addressed by two segments, <kind>/<name>; this path has {split.Length}")
        };
    }

    /* The targets of 'post' are references like any other, so they are resolved through the load
     * as the others are: phase 4 - once, before publication, and cycle-safe (a journal's
     * Document column points back at the document). It used to run from the request pipeline,
     * after publication: it wrote into a container the loader declares immutable, on every request,
     * and left every entry point that is not a request holding null journals.
     *
     * The mapping is then built and dropped - the throw is what it is built for.
     */
    private async Task ResolvePostAsync(EndpointLoad load, EndpointMetadata endpoint, String? dataSource)
    {
        if (endpoint is not NormalEndpointMetadata normal)
            return;
        normal.Declaration.CheckPost(normal.Path);
        var post = normal.Declaration.Posts().SelectMany(p => p.Post).ToList();
        if (post.Count == 0)
            return;
        CheckPoster(normal.Storage, MetadataFileName(normal.Schema, normal.Name));

        async Task<TableMetadata> JournalAsync(String path)
        {
            var (schema, table) = ParsePath(path);
            return (await GetNormalEndpointAsync(load, dataSource, schema, table)).Storage;
        }

        /* The key names the kind of its target, so a path of the other kind is refused here - past this
         * point a ledger under 'journal' fails as a column nobody can resolve, far from the cause.
         * 'journals' of a procedure takes both: what reads a procedure's result (the provenance delete,
         * the transactions dialog) counts tables, and a ledger is one.
         */
        /* An account literal in a leg is referenced by code, and the code is in the chart's file - so it
         * is checked here, without a database, like an autonum name. Only the file: code does not refer
         * to an account a user adds. The rest of the legs is checked by PostStatements below.
         */
        async Task CheckConstAccountsAsync(PostMetadata p)
        {
            var ledger = p.TargetTableCheck;
            foreach (var (leg, blocks) in new[] { ("dt", p.Dt!), ("ct", p.Ct!) })
                foreach (var (name, code) in blocks.Const)
                {
                    if (ledger.AllColumns().FirstOrDefault(c => c.Name == name && c.Type == ColumnType.Account) is not { } column)
                        continue;
                    var chart = await JournalAsync(column.Target!);
                    var account = chart.Rows.FirstOrDefault(r => r.Id == code)
                        ?? throw new InvalidOperationException(
                            $"post: {normal.Path} -> {ledger.Path}: '{leg}' const [{name}] = '{code}' is not an account of {chart.Path}");
                    CheckAccountLeg($"post: {normal.Path} -> {ledger.Path}", leg, blocks, account);
                }
        }

        async Task<TableMetadata> TargetAsync(String key, String path, params TableKind[] kinds)
        {
            var target = await JournalAsync(path);
            if (!kinds.Contains(target.Kind))
                throw new InvalidOperationException(
                    $"post: {normal.Path}: '{key}' names {path}, which is a {target.Kind}, not a {String.Join(" or ", kinds)}");
            return target;
        }

        foreach (var p in post)
        {
            if (!p.IsSql)
            {
                p.TargetTable = p.IsLedger
                    ? await TargetAsync("ledger", p.Ledger!, TableKind.Ledger)
                    : await TargetAsync("journal", p.Journal!, TableKind.Journal);
                if (p.IsLedger)
                    await CheckConstAccountsAsync(p);
                continue;
            }
            // assigned, never appended: a second pass would otherwise double the list
            var journals = new List<TableMetadata>();
            foreach (var path in p.Journals)
                journals.Add(await TargetAsync("journals", path, TableKind.Journal, TableKind.Ledger));
            p.SqlTargets = journals;
        }
        _ = new PostStatements(normal);
    }

    /* What an account asks of a leg posting to it. A Split account: every column it is split by - a
     * payment leg without the Agent a sale leg carries lands at another object, and the two never net,
     * a receivable and a payable that are one debt. An IsCurrency account: the currency and the sum in
     * it - a leg onto 312 without them silently breaks the balance in currency. Only a literal account
     * is known here; one taken from a field of the document is the Account domain's, not built.
     */
    internal static void CheckAccountLeg(String head, String leg, PostLegMetadata blocks, SeedRow account)
    {
        var named = blocks.Const.Keys.Concat(blocks.Document.Keys).Concat(blocks.Row.Keys).ToHashSet();
        var missing = account.SplitBy.Where(c => !named.Contains(c)).ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException(
                $"{head}: '{leg}' posts to '{account.Id}', which is split by {String.Join(", ", account.SplitBy.Select(c => $"[{c}]"))}, and names no {String.Join(", ", missing.Select(c => $"[{c}]"))}");
        String[] currency = [Constants.FieldNames.Currency, Constants.FieldNames.CurSum];
        if (account.IsCurrency && currency.Where(c => !named.Contains(c)).ToList() is { Count: > 0 } absent)
            throw new InvalidOperationException(
                $"{head}: '{leg}' posts to '{account.Id}', which is kept in currencies, and names no {String.Join(", ", absent.Select(c => $"[{c}]"))}");
    }

    /* 'basedOn' names other documents, so it is resolved where references are: phase 4, through the
     * same load. The target is a document; its operation is named exactly when it lists some, and is
     * one of them; a target is offered once; what is copied can be (BasedOnMapping) - asked in the
     * direction the file points, from this document to the target's columns. Where the basis lands in
     * the target is the target's question, asked at birth - it knows its source from the url.
     */
    private async Task ResolveBasedOnAsync(EndpointLoad load, EndpointMetadata endpoint, String? dataSource)
    {
        if (endpoint is not NormalEndpointMetadata normal)
            return;
        var declaration = normal.Declaration;
        foreach (var b in declaration.BasedOn)
        {
            if (String.IsNullOrEmpty(b.Target))
                throw new InvalidOperationException($"basedOn: {normal.Path}: an entry declares no 'target'");
            var head = $"basedOn: {normal.Path} -> {b.Target}";
            var (schema, table) = ParsePath(b.Target);
            var target = await GetNormalEndpointAsync(load, dataSource, schema, table);
            if (target.Storage.Kind != TableKind.Document)
                throw new InvalidOperationException($"{head}: a {target.Storage.Kind}, and only a document is created on basis");
            CheckBasedOnOperation(head, b, target);
            BasedOnMapping.CheckDocument(head, b, target.Storage, normal.Storage, normal.Path);
            BasedOnMapping.Rows(head, b, target.Storage, normal.Storage);
            b.TargetEndpoint = target;
        }
        CheckOfferedOnce(normal.Path, declaration);
    }

    // the target finds its entry by two paths, this one and its own
    internal static void CheckOfferedOnce(String path, DeclarationMetadata declaration)
    {
        var twice = declaration.BasedOn.GroupBy(b => ParsePath(b.Target)).FirstOrDefault(g => g.Count() > 1);
        if (twice != null)
            throw new InvalidOperationException($"basedOn: {path}: {twice.First().Target} is offered twice");
    }

    // the rule '?Op=' follows: the name is the target's choice to offer, and a target with a list needs one
    internal static void CheckBasedOnOperation(String head, BasedOnMetadata b, NormalEndpointMetadata target)
    {
        var names = target.Declaration.Operations;
        if (names.Count == 0)
        {
            if (b.Operation != null)
                throw new InvalidOperationException($"{head}: names the operation '{b.Operation}', and {target.Path} lists none. Drop 'operation'.");
            return;
        }
        if (b.Operation == null)
            throw new InvalidOperationException($"{head}: {target.Path} lists operations - name one in 'operation': {String.Join(", ", names)}");
        if (!names.Contains(b.Operation))
            throw new InvalidOperationException($"{head}: '{b.Operation}' is not an operation of {target.Path}. Its operations: {String.Join(", ", names)}");
    }

    private static TableMetadata? ShapeOf(EndpointMetadata endpoint) => endpoint switch
    {
        NormalEndpointMetadata n => n.Storage,
        ReportEndpointMetadata r => r.Surface,
        // a shape with no declared columns: the walk finds nothing and that is correct,
        // its only column is the operation code and it points at this very endpoint
        OperationEndpointMetadata o => o.Storage,
        // a key and a name, neither a reference
        UserEndpointMetadata => null,
        // no shape, so no references - said by name, so an unknown subtype still fails loudly
        TagEndpointMetadata or AdminEndpointMetadata or AttachmentEndpointMetadata or ProfilePageEndpointMetadata => null,
        _ => throw new InvalidOperationException($"Unknown endpoint {endpoint.Path}")
    };

    /* Phase 2, the link: run once per endpoint by LoadAsync and by nobody else. Reachable targets descend
     * through the same load, so one that comes back around finds the instance and returns -
     * which is what terminates a cycle, and what a second call from outside would undo.
     */
    private async Task LinkReferencesAsync(EndpointLoad load, EndpointMetadata endpoint, String? dataSource)
    {
        if (ShapeOf(endpoint) is { } meta && meta.Path == endpoint.Path)
            await ResolveColumnsAsync(load, endpoint, meta, dataSource);
    }

    /* Phase 4, what reads the links - after the descent, never inside it: reached through a cycle,
     * an address over a shared table was checked while the owner was still walking its columns, and
     * whether a column was linked by then depended on the order of the fields.
     */
    private async Task CheckReferencesAsync(EndpointLoad load, EndpointMetadata endpoint, String? dataSource)
    {
        if (ShapeOf(endpoint) is not { } meta)
            return;

        CheckLiteralInitials(endpoint, meta);

        if (endpoint is NormalEndpointMetadata { Storage.Kind: TableKind.Ledger } ledger)
            CheckLedgerColumns(ledger.Storage);

        if (endpoint is NormalEndpointMetadata normal)
            CheckVatHops(normal.Path, normal.Declaration);

        await CheckAutonumDeclaredAsync(load, endpoint, dataSource);

        await CheckProfileInitialsAsync(load, endpoint, dataSource);

        await ResolvePostAsync(load, endpoint, dataSource);

        await ResolveBasedOnAsync(load, endpoint, dataSource);

        await CheckEntriesAsync(load, endpoint, dataSource);
        await CheckDrilldownAsync(load, endpoint, dataSource);
    }

    /* 'entries' leads a turnover to the reports it is made of, and each must add up to it: a breakdown
     * over the same ledger, taking the row's account, every filter the source passes on (else it drops
     * the company and shows more), and requiring none the source may leave empty (else the click is refused).
     */
    private async Task CheckEntriesAsync(EndpointLoad load, EndpointMetadata endpoint, String? dataSource)
    {
        if (endpoint is not ReportEndpointMetadata source)
            return;
        foreach (var path in source.Report.Entries)
        {
            var (schema, table) = ParsePath(path);
            CheckBreakdown(source, "entries", path, await LoadAsync(load, dataSource, schema, table), ReportMetadata.Breakdowns);
        }
    }

    /* 'drilldown' breaks an account's turnover down by its analytics: the key an account of the chart
     * the surface posts to - checked against the file, like an account in a leg - and each report an
     * account turnover, under the same checks as 'entries'.
     */
    private async Task CheckDrilldownAsync(EndpointLoad load, EndpointMetadata endpoint, String? dataSource)
    {
        if (endpoint is not ReportEndpointMetadata { Report.Drilldown.Count: > 0 } source)
            return;
        var account = source.Surface.AllColumns().First(c => c.Name == Constants.FieldNames.Acc);
        var (chartSchema, chartTable) = ParsePath(account.Target!);
        CheckDrilldownAccounts(source, (await GetNormalEndpointAsync(load, dataSource, chartSchema, chartTable)).Storage);
        foreach (var (code, paths) in source.Report.Drilldown)
            foreach (var path in paths)
            {
                var (schema, table) = ParsePath(path);
                CheckBreakdown(source, $"drilldown: {code}", path, await LoadAsync(load, dataSource, schema, table), [ReportType.AccountTurnover]);
            }
    }

    internal static void CheckDrilldownAccounts(ReportEndpointMetadata source, TableMetadata chart)
    {
        foreach (var code in source.Report.Drilldown.Keys.Where(code => !chart.Rows.Any(r => r.Id == code)))
            throw new InvalidOperationException(
                $"{MetadataFileName(source.Schema, source.Name)}: drilldown: '{code}' is not an account of {chart.Path}");
    }

    internal static void CheckBreakdown(ReportEndpointMetadata source, String key, String path, EndpointMetadata found, ReportType[] types)
    {
        var head = $"{MetadataFileName(source.Schema, source.Name)}: {key}: {path}";
        if (found is not ReportEndpointMetadata target)
            throw new InvalidOperationException($"{head} is not a report");
        if (!types.Contains(target.Report.Type))
            throw new InvalidOperationException($"{head} is a '{target.Report.TypeName}' report, and it leads to {ReportMetadata.Names(types)}");
        if (target.Surface.Path != source.Surface.Path)
            throw new InvalidOperationException($"{head} reads {target.Surface.Path}, and this report reads {source.Surface.Path}");
        var row = source.Report.RowAccount;
        if (!target.Report.Filters.Contains(row))
            throw new InvalidOperationException($"{head} has no filter '{row}': it cannot take the account of this report's row");
        foreach (var name in source.Report.Filters.Where(f => !target.Report.Filters.Contains(f)))
            throw new InvalidOperationException($"{head} has no filter '{name}': it would not add up to the number it opens from");
        // the row's account every link carries
        foreach (var name in target.Report.Required.Where(r => r != row && !source.Report.Required.Contains(r)))
            throw new InvalidOperationException($"{head} requires '{name}', and this report may leave it empty: the click would be refused");
    }

    /* The columns of a table are linked once, by the endpoint at the table's own address (TableMetadata.Path
     * is the declaring file's). A second address ('storage') and a report ('surface') do not walk it:
     * the owner links it, in the same load, before anyone reads it. Walking it again wrote into a table already published
     * to another endpoint - and what differs by endpoint (the folders' address) went to the last writer.
     */
    private async Task ResolveColumnsAsync(EndpointLoad load, EndpointMetadata endpoint, TableMetadata meta, String? dataSource)
    {
        static IEnumerable<TableColumn> GetAllReferences(TableMetadata table)
        {
            // the baseline too: its columns are materialized (TableMetadata.Construct) and keep RefTable
            return table.AllColumns(c => c.IsRef)
                .Concat(table.Details.Values.SelectMany(GetAllReferences));
        }

        var allRefs = GetAllReferences(meta).GroupBy(x => x.Target);

        foreach (var group in allRefs)
        {
            var column = group.First();
            foreach (var gcol in group) {

                if (gcol.Type == ColumnType.Parent)
                {
                    // self! - and a report has no columns, so this can only be a data endpoint
                    gcol.RefTable = endpoint as NormalEndpointMetadata
                        ?? throw new InvalidOperationException($"{endpoint.Path} cannot have a Parent column");
                    continue;
                }
                else if (gcol.Type == ColumnType.Folder)
                {
                    // the rows are the owner's $Folders; no address - see FoldersTarget
                    gcol.RefTable = new FoldersTarget(TableMetadataDefaults.CreateFoldersTable(meta));
                    continue;
                }
                else if (gcol.Type == ColumnType.Operation)
                {
                    // a system endpoint, so not a data endpoint - asked for as a reference target
                    gcol.RefTable = await LoadAsync(load, dataSource, Constants.SchemaNames.Operation,
                            String.Empty) as IRefTarget
                        ?? throw new InvalidOperationException(
                            $"/{Constants.SchemaNames.Operation} is not a reference target");
                    continue;
                }
                else if (gcol.Type == ColumnType.User)
                {
                    // a fixed target, as the operation's
                    CheckFixedTarget(endpoint.Path, gcol);
                    gcol.RefTable = await LoadAsync(load, dataSource, Constants.SchemaNames.User,
                            String.Empty) as IRefTarget
                        ?? throw new InvalidOperationException(
                            $"/{Constants.SchemaNames.User} is not a reference target");
                    continue;
                }
                else if (gcol.Type == ColumnType.Moniker)
                {
                    // a platform table with no address - see MonikersTarget
                    CheckFixedTarget(endpoint.Path, gcol);
                    gcol.RefTable = MonikersTarget.Instance;
                    continue;
                }
            }

            if (column.Target == null)
            {
                CheckUntargeted(endpoint, group);
                continue;
            }

            var (schema, table) = ParsePath(column.Target);
            var refMeta = await GetNormalEndpointAsync(load, dataSource, schema, table);
            foreach (var gcol in group)
            {
                CheckTargetKind(endpoint, gcol, refMeta.Storage);
                gcol.RefTable = refMeta;
            }
        }
    }

    /* 'autonum' names a row of another endpoint's file, so it can only be checked here - phase 4,
     * through the same load, the way a reference target is resolved. Deferring it was a mistake
     * paid for once already: the failure surfaced at the first save of the first document, from
     * inside a procedure, which is as far from the file as it gets.
     *
     * The numbering is not stored on the endpoint afterwards. It is a key the save writes into a
     * call and nothing else reads, so keeping the resolved row would put a second copy of what the
     * file says next to the file's own word.
     */
    /* 'source: profile' names a slot of profile/metadata.json, and the value lands in a field of this
     * endpoint (a record's) or a filter (a report's). Unasked, a missing slot failed in the database at
     * the first 'new', and a slot of another catalog put one catalog's key into a reference to another.
     * A reference is compared by the table it points at - two addresses over one table hold one key -
     * the rest by type.
     */
    private async Task CheckProfileInitialsAsync(EndpointLoad load, EndpointMetadata endpoint, String? dataSource)
    {
        (IReadOnlyDictionary<String, InitialMetadata>? initials, TableMetadata? receiver) = endpoint switch
        {
            NormalEndpointMetadata normal => (normal.Declaration.Initials, normal.Storage),
            ReportEndpointMetadata report => (report.Report.InitialValues, report.Surface),
            _ => (null, null)
        };
        var slots = initials?.Where(x => x.Value.Source == InitialSource.Profile).ToList() ?? [];
        if (slots.Count == 0)
            return;

        var profile = (await ProfileEndpointAsync(load, dataSource))?.Storage
            ?? throw new InvalidOperationException(
                $"{endpoint.Path}: initialValues: '{slots[0].Key}' reads the profile slot '{slots[0].Value.Value}', and the application has no {MetadataFileName(Constants.SchemaNames.Profile, String.Empty)}");
        foreach (var (name, initial) in slots)
            CheckProfileSlot(endpoint.Path, initial.Value, profile, receiver!.AllColumns().First(c => c.Name == name));
    }

    // the slots, if the application declares any: without the file a user has no defaults, and nothing reads them
    internal async Task<NormalEndpointMetadata?> ProfileEndpointAsync(String? dataSource) =>
        HasProfileFile ? await GetNormalEndpointAsync(dataSource, Constants.SchemaNames.Profile, String.Empty) : null;

    private async Task<NormalEndpointMetadata?> ProfileEndpointAsync(EndpointLoad load, String? dataSource) =>
        HasProfileFile ? await GetNormalEndpointAsync(load, dataSource, Constants.SchemaNames.Profile, String.Empty) : null;

    private Boolean HasProfileFile => _codeProvider.IsFileExists(MetadataFileName(Constants.SchemaNames.Profile, String.Empty));

    internal static void CheckProfileSlot(String path, String slotName, TableMetadata profile, TableColumn field)
    {
        var head = $"{path}: initialValues: '{field.Name}' reads the profile slot '{slotName}'";
        var slot = profile.Columns.FirstOrDefault(c => c.Name == slotName)
            ?? throw new InvalidOperationException(
                $"{head}, which {MetadataFileName(Constants.SchemaNames.Profile, String.Empty)} does not declare. Slots: {String.Join(", ", profile.Columns.Select(c => c.Name))}");
        var same = slot.Type == field.Type
            && (!field.IsRef || slot.RefTableCheck.Storage.SqlTableName == field.RefTableCheck.Storage.SqlTableName);
        if (!same)
            throw new InvalidOperationException(field.IsRef
                ? $"{head}, a '{slot.Type}' to {slot.RefTable?.Path}; '{field.Name}' is a '{field.Type}' to {field.RefTable?.Path}"
                : $"{head}, a '{slot.Type}'; '{field.Name}' is a '{field.Type}'");
    }

    private async Task CheckAutonumDeclaredAsync(EndpointLoad load, EndpointMetadata endpoint, String? dataSource)
    {
        if (endpoint is not NormalEndpointMetadata normal)
            return;
        var autonum = normal.Declaration.Autonum;
        if (String.IsNullOrEmpty(autonum))
            return;

        var registryFile = MetadataFileName(Constants.SchemaNames.Autonum, String.Empty);
        if (!_codeProvider.IsFileExists(registryFile))
            throw new InvalidOperationException(
                $"{endpoint.Path}: 'autonum' names '{autonum}', and the application has no {registryFile}");
        var registry = (await GetNormalEndpointAsync(load, dataSource,
            Constants.SchemaNames.Autonum, String.Empty)).Storage;
        if (registry.Autonums.FirstOrDefault(a => a.Id == autonum) is { } numbering)
        {
            CheckPrefix(normal, numbering);
            return;
        }

        var declared = registry.Autonums.Count == 0
            ? "it declares none"
            : $"declared: {String.Join(", ", registry.Autonums.Select(a => $"'{a.Id}'"))}";
        throw new InvalidOperationException(
            $"{endpoint.Path}: 'autonum' names '{autonum}', which {registryFile} does not declare - {declared}");
    }

    /* '{p}' is read at the far end of a chain - the company column of this table, the catalog it
     * points at, the prefix column there - and the procedure substitutes whatever arrives, so a
     * missing link would issue numbers with the prefix silently gone. Asked per endpoint and not per
     * numbering: documents share one, and only some of them may have a company. Here, because the
     * company's target is linked just above.
     */
    internal static void CheckPrefix(NormalEndpointMetadata endpoint, AutonumMetadata numbering)
    {
        if (!numbering.Pattern.Contains("{p}"))
            return;
        var head = $"{endpoint.Path}: numbering '{numbering.Id}' writes {{p}}";
        var company = endpoint.Storage.AllColumns().FirstOrDefault(c => c.Type == ColumnType.Company)
            ?? throw new InvalidOperationException(
                $"{head}, the company's prefix, and {endpoint.Storage.Path} declares no column of type 'company'");
        var catalog = company.RefTableCheck.Storage;
        var prefixes = catalog.AllColumns(c => c.Type == ColumnType.Prefix).ToList();
        if (prefixes.Count != 1)
            throw new InvalidOperationException(prefixes.Count == 0
                ? $"{head}, and {catalog.Path}, the catalog [{company.Name}] points at, declares no column of type 'prefix'"
                : $"{head}, and {catalog.Path} declares {String.Join(", ", prefixes.Select(c => $"[{c.Name}]"))} of type 'prefix' - which one is the prefix would be a guess");
    }

    // a written target would be resolved over the platform's: the group of its target is resolved after this one
    internal static void CheckFixedTarget(String path, TableColumn column)
    {
        if (column.Target != null)
            throw new InvalidOperationException(
                $"{path}: [{column.Name}] is '{column.Type.ToString().ToLowerInvariant()}' and declares 'target' - {(column.Type == ColumnType.Moniker ? "a moniker" : "a login")} has one target, the platform's. Write no 'target'");
    }

    /* Five column types name WHAT they point at and not merely that they point: an account is a
     * code of a chart, a value a code of a set, a state a code of a set that carries a life cycle,
     * a company a row of a catalog, a basis a document. The first three are spelled as their target's
     * key (ToSqlDbTypeInfo), so a target of another kind is a foreign key that cannot hold - platformid
     * against nvarchar, discovered at deploy. The last two would hold: '{p}' would then read a prefix
     * off a document, and a document would be born from a catalog row.
     *
     * One table rather than an 'if' per type: until now only the account was asked, and an enum
     * column pointing at a catalog went all the way to the database before saying anything. The
     * two facts travel together because the message needs both - the kind to compare and the
     * address to suggest.
     */
    private static (TableKind Kind, String What)? TargetOf(ColumnType type) => type switch
    {
        ColumnType.Account => (TableKind.AccPlan, $"a chart of accounts (/{Constants.SchemaNames.AccPlan}/<name>)"),
        ColumnType.Enum => (TableKind.Enum, $"a set of values (/{Constants.SchemaNames.Enum}/<name>)"),
        ColumnType.State => (TableKind.State, $"a set of states (/{Constants.SchemaNames.State}/<name>)"),
        ColumnType.Company => (TableKind.Catalog, $"a catalog (/{Constants.SchemaNames.Catalog}/<name>)"),
        ColumnType.BasedOn => (TableKind.Document, $"a document (/{Constants.SchemaNames.Document}/<name>)"),
        _ => null
    };

    /* What the ledger's columns point at, checked where the targets are linked - just above. The chart
     * is written apart from the ledger and asks things of it, so they are checked where the two meet.
     * Every ledger over the chart must answer: one chart says one thing about 361 to all of its ledgers.
     * - SplitBy names an analytic of the author, never the provenance (the posting document would split
     *   every invoice from its payment) nor a measure;
     * - an IsCurrency account needs the currency columns, so the ledger declares 'currency'. A budget
     *   ledger without currencies over such a chart pays the same price as for SplitBy;
     * - 'currency' names a catalog: a ref column takes any target, this one is a row of currencies.
     */
    internal static void CheckLedgerColumns(TableMetadata ledger)
    {
        var chart = ledger.AllColumns().First(c => c.Name == Constants.FieldNames.Acc).RefTableCheck.Storage;
        foreach (var row in chart.Rows)
        {
            foreach (var name in row.SplitBy)
            {
                var column = ledger.Columns.FirstOrDefault(c => c.Name == name);
                if (column == null || column.IsProvenance || column.IsAdditive)
                    throw new InvalidOperationException(
                        $"{ledger.Path}: account '{row.Id}' of {chart.Path} is split by [{name}], which {(column == null
                            ? "is not a column of the ledger" : column.IsProvenance ? "the platform fills" : "is a measure")} - SplitBy names an analytic the ledger declares");
            }
            if (row.IsCurrency && ledger.Currency == null)
                throw new InvalidOperationException(
                    $"{ledger.Path}: account '{row.Id}' of {chart.Path} is kept in currencies, and the ledger declares no 'currency': \"currency\": \"/{Constants.SchemaNames.Catalog}/<name>\"");
        }
        if (ledger.Currency != null
                && ledger.DefaultColumns.First(c => c.Name == Constants.FieldNames.Currency) is var currency
                && currency.RefTableCheck.Storage is { Kind: not TableKind.Catalog } target)
            throw new InvalidOperationException(
                $"{ledger.Path}: 'currency' names {currency.Target}, which is a {target.Kind}, not a catalog");
    }

    /* The far half of a 'vat' path, checked where the target is linked - just above. A path reads what
     * the reference brings (TableMetadata.RefColumns): a set's own fields, and nothing of a catalog. A
     * second way of delivering a column is not built for it; the rate lives on a set.
     */
    internal static void CheckVatHops(String path, DeclarationMetadata declaration)
    {
        foreach (var rowSet in declaration.AllRowSets())
            foreach (var (role, operand) in rowSet.Vat?.Roles ?? new Dictionary<String, VatOperand>())
            {
                if (operand.RefField is not { } name)
                    continue;
                var head = $"{path}: vat '{role}' of {rowSet.Collection} reads '{name}' through [{operand.Column.Name}]";
                var target = operand.Column.RefTableCheck.Storage;
                var carried = target.RefColumns.ToList();
                var column = carried.FirstOrDefault(c => c.Name == name)
                    ?? throw new InvalidOperationException(carried.Count == 0
                        ? $"{head}, and a reference to {target.Path} carries nothing beyond its key and name"
                        : $"{head}, and a reference to {target.Path} carries {String.Join(", ", carried.Select(c => $"[{c.Name}]"))}");
                var domain = VatRoles.Of(role).Domain;
                if (column.Type != domain)
                    throw new InvalidOperationException($"{head}: '{role}' is '{domain}', and [{name}] of {target.Path} is '{column.Type}'");
            }
    }

    /* A column that points somewhere and names no target is skipped by the linking and read as nothing.
     * Ref and Owner may point at any kind, so they are not in TargetOf.
     */
    internal static void CheckUntargeted(EndpointMetadata endpoint, IEnumerable<TableColumn> group)
    {
        if (group.FirstOrDefault(c => TargetOf(c.Type) != null) is { } untargeted)
            throw new InvalidOperationException(
                $"{endpoint.Path}: [{untargeted.Name}] is '{untargeted.Type}' and declares no 'target' - it has to name {TargetOf(untargeted.Type)!.Value.What}");
        if (group.FirstOrDefault(c => c.Type is ColumnType.Ref or ColumnType.Owner) is { } unnamed)
            throw new InvalidOperationException(
                $"{endpoint.Path}: [{unnamed.Name}] is '{unnamed.Type}' and declares no 'target' - it has to name the endpoint it points at (/catalog/<name>, /document/<name>)");
    }

    internal static void CheckTargetKind(EndpointMetadata endpoint, TableColumn column, TableMetadata target)
    {
        if (TargetOf(column.Type) is not { } required || target.Kind == required.Kind)
            return;
        throw new InvalidOperationException(
            $"{endpoint.Path}: [{column.Name}] is '{column.Type}', so '{column.Target}' has to name {required.What} - and {target.Path} is a {target.Kind}");
    }

    /* A literal initial value on a set column names a code, and here - and only here - is the
     * first moment the codes are known: the set is the far half of a reference, linked just above.
     * Without this the typo is silent in the worst way: '@map' finds no row, the RefId resolves to
     * nothing, and a NEW card simply opens with an empty control.
     *
     * Only sets are checked, because only they declare their rows. A literal pointing at a catalog
     * names an identifier that exists in the database and not in any file.
     */
    private static void CheckLiteralInitials(EndpointMetadata endpoint, TableMetadata meta)
    {
        if (endpoint is not NormalEndpointMetadata normal)
            return;
        foreach (var (key, initial) in normal.Declaration.Initials)
        {
            if (initial.Source != InitialSource.Literal)
                continue;
            var column = meta.AllColumns().FirstOrDefault(c => c.Name == key && c.IsSetRef);
            if (column == null)
                continue;
            var target = column.RefTableCheck.Storage;
            if (target.Values.Count == 0)
                continue;
            var value = target.Values.FirstOrDefault(v => v.Id == initial.Value)
                ?? throw new InvalidOperationException(
                    $"{endpoint.Path}: initial value '{initial.Value}' for '{key}' is not a value of {target.Path}");
            if (value.Void)
                throw new InvalidOperationException(
                    $"{endpoint.Path}: initial value '{initial.Value}' for '{key}' is void in {target.Path}");
        }
    }


    public Task<IEnumerable<TableReferrer>> GetTableReferrersAsync(String? dataSource, TableMetadata table)
    {
        return _metadataCache.GetTableReferrersAsync(dataSource, table, LoadTableReferrersAsync);
    }

    /* A build copies the declarations next to its output, and the walk would read 'bin/Debug' as an
     * endpoint address. Only the first segment of the module is asked: 'obj' deeper down is a table.
     */
    internal static Boolean IsBuildOutput(String file) =>
        file.NormalizeSlash().Split('/').SkipWhile(s => s.StartsWith('$')).FirstOrDefault() is "bin" or "obj";

    // every address with a metadata.json, as the code provider names it ('$module/' kept): the deploy set
    internal IEnumerable<String> EndpointPaths() =>
        _codeProvider.EnumerateAllFilesRecursive("", "metadata.json")
            .Where(f => !IsBuildOutput(f))
            .Select(f => Path.GetDirectoryName(f)?.NormalizeSlash())
            .OfType<String>();

    internal async Task<(IEnumerable<TableMetadata> Tables, IReadOnlyList<(String Endpoint, EndpointGrant Grant)> Grants)>
        AllElementsMetadata(String? dataSource)
    {
        var tables = new List<TableMetadata>();
        var operations = new List<OperationMetadata>();
        var grants = new List<(String Endpoint, EndpointGrant Grant)>();
        foreach (var endpointPath in EndpointPaths())
        {
            var (schema, table) = ParsePath(endpointPath);
            // rights are held on an address, a report's and a document's over a storage too - so before both filters
            var loaded = await GetEndpointAsync(dataSource, schema, table);
            grants.AddRange((loaded.Grants ?? []).Select(g => (loaded.Path, g)));
            /* Only a data endpoint declares a table, and only one that does not point elsewhere:
             * a shared storage is deployed by the file that declares it, a report declares none.
             * Every operation of a document is a row of the registry - the ones it lists, whatever
             * table it lives in, and the implicit one of a document over a shared storage.
             */
            if (loaded is not NormalEndpointMetadata endpoint)
                continue;
            operations.AddRange(endpoint.DocumentOperations()
                .Select((id, ix) => new OperationMetadata(id, endpoint.Name, endpoint.Path, ix + 1)));
            if (!endpoint.Declaration.HasOwnShape)
                continue;
            tables.Add(endpoint.Storage);
        }
        /* The registry is a table like a set: deployed with its rows (OperationRows), and the rows
         * reach the hash through Xtra.
         *
         * An operation's Id starts with the last segment of its document's address, so two folders
         * of one kind (an alias, app.json) can give two documents one name and their operations one
         * Id. Merged, they would be one row, and both registers would filter by it and show each
         * other's documents - so it is refused here, where both addresses are still known.
         */
        var twice = operations.GroupBy(o => o.Id).FirstOrDefault(g => g.Count() > 1);
        if (twice != null)
            throw new InvalidOperationException($"""
                {String.Join(" and ", twice.Select(o => o.Path))} give one operation '{twice.Key}': an operation's Id is the name of its document's folder (and '.<operation>'), and the folders around it do not count.
                  Rename one of them.
                """);
        if (operations.Count > 0)
            tables.Add(TableMetadataDefaults.OperationsTable() with { Rows = OperationRows.Rows(operations) });
        return (tables, grants);
    }
    private async Task<IEnumerable<TableReferrer>> LoadTableReferrersAsync(String? dataSource, TableMetadata table)
    {
        var prms = new ExpandoObject()
        {
            {"Schema", table.SqlSchema},
            {"Table", table.Table},
        };
        return await _dbContext.LoadListAsync<TableReferrer>(dataSource, "a2meta.[GetFkReferrers]", prms)
            ?? throw new InvalidOperationException("a2meta.[GetFkReferrers] returns null");
    }
}
