// Copyright © 2025-2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Microsoft.Data.SqlClient;

using A2v10.Data.Interfaces;
using A2v10.Infrastructure;
using A2v10.Metadata.Cli;

namespace A2v10.Metadata;

internal sealed record DbHash
{
    public String? Hash { get; set; }
    public String? Version { get; set; }
}

/*
 * Generator of deploydatabase.sql.
 *
 * THE FILE IS A BUILD ARTIFACT, NOT A SIDE EFFECT OF THE DEPLOYMENT. It is the goal
 * here, not a log: this very file is what gets applied at the customer site, because
 * there is no other way into production. In production the metadata is compiled in and
 * the Clr provider does not enumerate it at all (EnumerateFilesRecursive => []), so the
 * runtime deployment degenerates there on its own.
 *
 * Hence the order: build the WHOLE script -> materialize it -> execute that same text.
 * Never apply it piecemeal while generating: what is executed and what is written would
 * stop being the same thing, and the developer would be debugging something other than
 * what ships.
 *
 * The cost of this design falls on the generator rather than on the process: it must be
 * deterministic (same metadata -> same bytes) and complete (everything deployed is
 * derived from the declaration). Then the file is correct by construction, and there is
 * no separate "build a release" step at all.
 */

public sealed record DeployDatabaseResult(String File, Boolean Applied);

public class SqlDbGenerator(IAppCodeProvider _appCodeProvider, IDbContext _dbContext)
{
    private const String DB_FILE = "deploydatabase.sql";
    // the folder of the main module the scripts are written to - built, never the author's
    internal const String ScriptsFolder = "_sqlscripts";

    private readonly CliDatabaseCreator _dbCreator = new();

    // a text as a literal of a script this class writes, null as null; a column's value goes through SqlLiteral
    private static String Str(String? val) =>
        val == null ? "null" : $"N'{val.Replace("'", "''")}'";

    /* Every table variable of the deploy is filled here, in batches: one 'insert ... values' takes at
     * most 1000 rows (error 10738), and these rows grow with the application - a row per column of
     * every table, per endpoint and role. No rows - no insert.
     */
    private const Int32 InsertBatch = 200;

    private static String InsertValues(String into, IEnumerable<String> rows) =>
        String.Concat(rows.Chunk(InsertBatch).Select(batch => $"""
                insert into {into} values
            {String.Join($",{Environment.NewLine}", batch)};

            """));

    private String DatabaseFilePath => _appCodeProvider.GetMainModuleFullPath(ScriptsFolder, DB_FILE);

    private String DeployFile => DatabaseFilePath.NormalizeSlash();

    internal async Task<DeployDatabaseResult> CheckDeployAsync(String? dataSource, IEnumerable<TableMetadata> tables,
        IReadOnlyList<AppRole>? roles, IEnumerable<(String Endpoint, EndpointGrant Grant)> grants,
        IReadOnlyList<BoundaryDimension> boundary, AppPlatformId platformId)
    {
        if (await WriteDeployAsync(dataSource, tables, roles, grants, boundary, platformId) is not var (script, hash))
            return new DeployDatabaseResult(DeployFile, false);

        await EnsurePlatformVersionAsync(dataSource);

        // DEPLOY DATABASE
        // Running it here verifies the artifact against a live database;
        // it is not a separate deployment path.
        await DeployDatabaseAsync(dataSource, DatabaseFilePath, script);

        // save hash
        await _dbContext.ExecuteAsync<DbHash>(dataSource, "a2meta.[SetDbHash]", new DbHash() { Hash = hash });
        return new DeployDatabaseResult(DeployFile, true);
    }

    /* The script calls a2meta procedures of this very version, and an older one does not fail - it
     * does less: SyncSchema before 10.1.8663 is empty, so a new column is never added and the deploy
     * breaks further on, on a statement that uses it, the same way on every run. Equality and not
     * 'at least': the procedures and the generator are one design, released together.
     * Here and not in WriteDeployAsync: --full writes the file against exactly such a database,
     * and it is what brings the procedures up to date.
     */
    private async Task EnsurePlatformVersionAsync(String? dataSource)
    {
        var dbVersion = (await _dbContext.LoadAsync<DbHash>(dataSource, "a2meta.[GetDbHash]"))?.Version;
        if (dbVersion != PlatformVersion)
            throw new InvalidOperationException(
                $"The a2meta procedures in the database are {dbVersion ?? "of no version (the script before its stamp)"}, this deploy is {PlatformVersion}. Build the host and run 'a2 meta deploy --full', then deploy again.");
    }

    /* Generate and write deploydatabase.sql, without executing it. On its own - for
     * 'a2 meta deploy --full', where the file is executed inside full.sql and the hash is left to the
     * next plain deploy: that one sees the mismatch, runs the idempotent script again and writes it.
     * null - the hash matched: the database got this very file already, and it lies on disk.
     */
    internal async Task<(String Script, String Hash)?> WriteDeployAsync(String? dataSource, IEnumerable<TableMetadata> tables,
        IReadOnlyList<AppRole>? roles, IEnumerable<(String Endpoint, EndpointGrant Grant)> grants,
        IReadOnlyList<BoundaryDimension> boundary, AppPlatformId platformId)
    {
        CheckOneCompanyCatalog(tables);
        var seedScript = await GenerateMetadataSeedAsync(tables);
        /* The roles, the grants and the boundary are not in a2meta, so its seed cannot fingerprint
         * them: their scripts join the hash themselves. Empty when app.json declares none - the hash
         * of such an application stays what it was.
         */
        var rolesScript = CreateRolesScript(roles);
        var grantsScript = CreateGrantsScript(grants);
        var boundaryScript = CreateBoundaryScript(boundary);
        var seedHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes((seedScript ?? "new") + rolesScript + grantsScript + boundaryScript
            + TableTypesFingerprint(tables)))).ToLowerInvariant();
        // read hash from DB
        var dbHash = await _dbContext.LoadAsync<DbHash>(dataSource, "a2meta.[GetDbHash]");

        if (dbHash?.Hash == seedHash)
            return null;

        var allScript = new StringBuilder();

        // CREATE SCRIPT
        // The order is forced from both sides: SyncSchema needs the tables to already
        // exist (step above), and must run BEFORE the foreign keys, since those
        // reference columns it has just added.
        allScript.AppendLine(seedScript);
        // dbo.platformid is not created here: the application declares it, first in full.sql (design/platformid.md)
        allScript.AppendLine(CreateSchemasScript(tables));
        allScript.AppendLine(CreateTablesScript(tables, platformId));
        allScript.AppendLine(CreateTableTypesScript(tables));
        allScript.AppendLine(SyncSchemaScript());
        // after SyncSchema: a view is bound to the columns that exist when it is created
        allScript.AppendLine(CreateRefViewsScript(tables));
        /* After SyncSchema, because a column added to the shape of a set is written by this merge;
         * before the foreign keys, because 'alter table add constraint foreign key' validates the
         * rows that are already there - a document on a code the set does not carry yet would
         * fail the deploy instead of being corrected by it.
         */
        allScript.AppendLine(CreateRowsScript(tables));
        allScript.AppendLine(CreateAutonumProcedureScript(tables));
        allScript.AppendLine(SystemUserScript());
        allScript.AppendLine(rolesScript);
        // after the roles: a2security.Grants keys its Role to a2security.Roles
        allScript.AppendLine(grantsScript);
        // after the tables: a boundary table keys its value to the catalog
        allScript.AppendLine(boundaryScript);
        allScript.AppendLine(CreateForeignKeysScript(tables));
        allScript.AppendLine(CreateChecksScript(tables));
        allScript.AppendLine(CreateIndexesScript(tables));

        // Materialize first, execute second - and execute exactly the same text.
        var script = allScript.ToString();
        await WriteDeployDatabaseFileAsync(script);
        return (script, seedHash);
    }

    /* The counters of one numbering hold the companies of every document drawing from it, and two
     * catalogs number their rows each from its own sequence: company 1 of one and company 1 of the
     * other would count in one row. Asked here because only the deploy sees every endpoint at once.
     */
    internal static void CheckOneCompanyCatalog(IEnumerable<TableMetadata> tables)
    {
        var targets = tables
            .SelectMany(t => t.AllColumns(c => c.Type == ColumnType.Company).Select(c => (t.Path, c.Name, c.Target)))
            .GroupBy(x => x.Target)
            .ToList();
        if (targets.Count <= 1)
            return;
        var uses = targets.Select(g => $"{g.Key}: {String.Join(", ", g.Select(x => $"{x.Path} [{x.Name}]"))}");
        throw new InvalidOperationException($"""
            Columns of type 'company' point at {targets.Count} catalogs. An application keeps its companies in one:
              {String.Join($"{Environment.NewLine}  ", uses)}
            """);
    }

    private Task WriteDeployDatabaseFileAsync(String allScript)
    {
        var dbPath = DatabaseFilePath;
        var dbDir = Path.GetDirectoryName(dbPath);
        if (String.IsNullOrWhiteSpace(dbDir))
            throw new InvalidOperationException($"Invalid path '{dbPath}'");
        Directory.CreateDirectory(dbDir);
        return File.WriteAllTextAsync(dbPath, allScript, Encoding.UTF8);
    }

    /* The system user: who wrote a row no person wrote - the default of every stamp. Before the
     * foreign keys, which validate the rows already there.
     *
     * Here and not in the platform script, for its order. The stamps' keys need a2security.Users to
     * exist, so by now that script has run and seeded its administrator - under 'the table is
     * empty', a guard a row inserted any earlier would have silently turned off. ViewUsers already
     * leaves Id 0 out, so it is never a login.
     */
    private static String SystemUserScript() => """
        -- SYSTEM USER
        if not exists(select * from a2security.Users where Id = 0)
            insert into a2security.Users(Id, UserName, SecurityStamp) values (0, N'System', N'');
        go

        """;

    /* app.json 'roles' into a2security.Roles - the rows only: the table is the platform script's, as
     * Users is. Shaped as the operations merge: a role dropped from the map keeps its row (UserRoles
     * holds it) and becomes void, put back it is restored with its assignments. Admin and Everyone
     * are the platform's and the merge never voids them. No 'roles' in app.json - nothing declared, the table is
     * left alone; an empty map voids every role.
     * Nothing of the application points at a role, so the place in the script is free.
     */
    /* app.json 'boundary': a table per dimension for the users' values (BoundaryDimension). Created and
     * never dropped: a dimension taken out of the list keeps its rows, and put back finds them, as a
     * voided role keeps its assignments. Written here and not as a TableMetadata: no endpoint, no
     * surrogate Id - the key is the pair, as in UserRoles.
     */
    internal static String CreateBoundaryScript(IReadOnlyList<BoundaryDimension> boundary)
    {
        if (boundary.Count == 0)
            return String.Empty;
        var sb = new StringBuilder();
        sb.AppendLine("-- BOUNDARY");
        foreach (var d in boundary)
            sb.AppendLine($"""
            if not exists(select * from INFORMATION_SCHEMA.TABLES where TABLE_SCHEMA = N'{d.Catalog.SqlSchema}' and TABLE_NAME = N'{d.Table}')
            create table {d.SqlTableName}
            (
                UserId bigint not null
                    constraint FK_{d.Table}_UserId_Users foreign key references a2security.Users(Id),
                [{d.Column}] platformid not null
                    constraint FK_{d.Table}_{d.Column}_{d.Catalog.Table} foreign key references {d.Catalog.SqlTableName}(Id),
                constraint PK_{d.Table} primary key (UserId, [{d.Column}])
            );
            go
            """);
        return sb.ToString();
    }

    internal static String CreateRolesScript(IReadOnlyList<AppRole>? roles)
    {

        if (roles == null)
            return String.Empty;

        var insert = InsertValues("@Roles([Id], [Name], [Memo])",
            roles.Select(r => $"\t({Str(r.Id)}, {Str(r.Name)}, {Str(r.Memo)})"));

        return $"""
            -- ROLES
            {CliDatabaseCreator.SQL_DIVIDER}
            begin
                set nocount on;
                declare @Roles table([Id] nvarchar(64), [Name] nvarchar(255), [Memo] nvarchar(255));

            {insert}    merge a2security.Roles as t
                using @Roles as s
                on t.[Id] = s.[Id]
                when matched then update set
                    t.[Name] = s.[Name],
                    t.[Memo] = s.[Memo],
                    t.[Void] = 0
                when not matched then insert ([Id], [Name], [Memo]) values
                    (s.[Id], s.[Name], s.[Memo])
                when not matched by source and t.[Id] not in ({String.Join(", ", AppRoles.Predefined.Select(Str))}) then update set
                    t.[Void] = 1;
            end
            go

            """;
    }

    /* 'grants' of every endpoint into a2security.Grants - the rows only, the table is the platform
     * script's. Unlike the roles, nothing points at a grant: the table is derived and equals the files,
     * so it is merged whole whether or not anything is declared, and a grant gone from the files is
     * deleted. Written whether 'useGrants' is on or off: only the gate reads the switch, so turning it
     * on needs no deploy.
     * The free bits (CanFlag*) have no verb and keep their default 0.
     */
    internal static String CreateGrantsScript(IEnumerable<(String Endpoint, EndpointGrant Grant)> grants)
    {
        static String Bit(EndpointGrant grant, PermissionFlag flag) => grant.Flags.HasFlag(flag) ? "1" : "0";

        // the hash is taken from the text, so the order must not depend on how the files are enumerated
        var rows = grants
            .OrderBy(g => g.Endpoint, StringComparer.Ordinal)
            .ThenBy(g => g.Grant.Role, StringComparer.Ordinal)
            .Select(g => $"\t({Str(g.Endpoint)}, {Str(g.Grant.Role)}, {Bit(g.Grant, PermissionFlag.CanView)}, " +
                $"{Bit(g.Grant, PermissionFlag.CanCreate)}, {Bit(g.Grant, PermissionFlag.CanEdit)}, {Bit(g.Grant, PermissionFlag.CanDelete)}, " +
                $"{Bit(g.Grant, PermissionFlag.CanPost)}, {Bit(g.Grant, PermissionFlag.CanUnpost)})");
        var insert = InsertValues("@Grants([Endpoint], [Role], [CanView], [CanCreate], [CanEdit], [CanDelete], [CanPost], [CanUnpost])", rows);

        return $"""
            -- GRANTS
            {CliDatabaseCreator.SQL_DIVIDER}
            begin
                set nocount on;
                declare @Grants table([Endpoint] nvarchar(128), [Role] nvarchar(64), [CanView] bit, [CanCreate] bit,
                    [CanEdit] bit, [CanDelete] bit, [CanPost] bit, [CanUnpost] bit);

            {insert}    merge a2security.Grants as t
                using @Grants as s
                on t.[Endpoint] = s.[Endpoint] and t.[Role] = s.[Role]
                when matched then update set
                    t.[CanView] = s.[CanView],
                    t.[CanCreate] = s.[CanCreate],
                    t.[CanEdit] = s.[CanEdit],
                    t.[CanDelete] = s.[CanDelete],
                    t.[CanPost] = s.[CanPost],
                    t.[CanUnpost] = s.[CanUnpost]
                when not matched then insert ([Endpoint], [Role], [CanView], [CanCreate], [CanEdit], [CanDelete], [CanPost], [CanUnpost]) values
                    (s.[Endpoint], s.[Role], s.[CanView], s.[CanCreate], s.[CanEdit], s.[CanDelete], s.[CanPost], s.[CanUnpost])
                when not matched by source then delete;
            end
            go

            """;
    }

    /* What a reference to a document reads (TableMetadata.RefSourceName): the row, plus where it
     * opens. One view per document table, not a union over them - ids are per table. A view and not
     * an expression in the resolve, so every reader - the map, a mart, a hand-written procedure, BI -
     * gets the address from one place. The icon is the same kind of answer: how a reference to the
     * document draws, stored as the platform's icon name the way a colour is stored as a class.
     *
     * The address is the document's own, not its storage's: several documents share one table and
     * the row's operation says whose it is. A table with no operation column is one document, and
     * its address is its own. The text depends on the columns only through 'a.*', and those reach
     * the hash, so a changed table is rebound on the deploy that changes it.
     */
    internal static String CreateRefViewsScript(IEnumerable<TableMetadata> tables)
    {
        var registry = TableMetadataDefaults.OperationsTable();
        var sb = new StringBuilder();
        var icon = $"[{Constants.FieldNames.Icon}] = case when a.[{Constants.FieldNames.Done}] = 1 then N'success-outline-green' else N'warning-outline-yellow' end";
        foreach (var table in tables.Where(t => t.IsDocument))
        {
            var url = $"[{Constants.FieldNames.Url}]";
            var operation = table.Columns.FirstOrDefault(c => c.IsOperation);
            sb.AppendLine(operation == null
                ? $"""
                create or alter view {table.RefSourceName} as
                select a.*, {url} = N'{table.Path}/edit', {icon}
                from {table.SqlTableName} a;
                go

                """
                : $"""
                create or alter view {table.RefSourceName} as
                select a.*, {url} = o.[{Constants.FieldNames.Path}] + N'/edit', {icon}
                from {table.SqlTableName} a
                    left join {registry.SqlTableName} o on o.[{Constants.FieldNames.Id}] = a.[{operation.Name}];
                go

                """);
        }
        return sb.Length == 0 ? String.Empty : $"""
            -- REFERENCE VIEWS
            {CliDatabaseCreator.SQL_DIVIDER}
            {sb}
            """;
    }

    private static String SyncSchemaScript()
    {
        return $"""
        -- SYNC DATABASE SCHEMA
        exec a2meta.[SyncSchema]
        go

        """;
    }

    private String CreateSchemasScript(IEnumerable<TableMetadata> tables)
    {
        var schemas = tables.GroupBy(t => t.SqlSchema).Select(g => g.Key).ToList();
        var sb = new StringBuilder();
        sb.AppendLine("-- SCHEMAS");
        sb.AppendLine(CliDatabaseCreator.SQL_DIVIDER);
        foreach (var s in schemas)
            sb.AppendLine($"""
            if not exists(select * from INFORMATION_SCHEMA.SCHEMATA where SCHEMA_NAME=N'{s}')
            	exec sp_executesql N'create schema {s} authorization dbo';
            go
            """);
        sb.AppendLine();
        foreach (var s in schemas)
            sb.AppendLine($"grant select, insert, update, execute on schema::{s} to public;");
        sb.AppendLine("go");
        return sb.ToString();
    }

    /* Every table the deploy touches: the ones declared in files, and the satellites the platform
     * adds to them - tag entries, autonum counters, the rows of a collection. Four steps walk this
     * (tables, seed, foreign keys, indexes) and they used to walk it four times, agreeing only
     * because someone kept them equal.
     *
     * The master travels with the table because a foreign key needs it and nothing else does - a
     * master column carries no target of its own, so this walk is the only place that knows what
     * it points at. Cheaper to hand it out here than to have a second walk repeat the same three
     * rules to find out what hangs under what.
     *
     * The tags catalog is nobody's satellite - one table for the whole application - so it comes
     * once, after the walk, and only if anything is tagged.
     */
    private static IEnumerable<(TableMetadata Table, TableMetadata? Master)> DeployTables(IEnumerable<TableMetadata> tables)
    {
        foreach (var table in tables)
        {
            yield return (table, null);
            if (table.HasTags)
                yield return (TableMetadataDefaults.CreateTagEntriesTable(table), table);
            // no master: the link runs the other way, from the owner's Folder (CreateForeignKeys)
            if (table.HasFolders)
                yield return (TableMetadataDefaults.CreateFoldersTable(table), null);
            if (table.Kind == TableKind.Autonum)
                yield return (TableMetadataDefaults.CreateAutonumValuesTable(table), table);
            foreach (var d in table.AllDetails())
                yield return (d.Table, d.Master);
        }
        if (tables.Any(t => t.HasTags))
            yield return (TableMetadataDefaults.TagsTable(), null);
    }

    private String CreateTablesScript(IEnumerable<TableMetadata> tables, AppPlatformId platformId)
    {
        var strBuilder = new StringBuilder();
        strBuilder.AppendLine("-- TABLES");
        foreach (var (table, _) in DeployTables(tables))
        {
            strBuilder.AppendLine(_dbCreator.CreateTable(table, platformId));
            strBuilder.AppendLine("go");
        }
        return strBuilder.ToString();
    }

    /* The rows a file declares with its table (TableMetadata.Rows) - a set's values, the numberings,
     * a chart's seed, the operation codes - merged by key, one statement per table. Not part of the
     * metadata seed even though it is declaration: the seed runs first, before the tables exist, and
     * it answers 'what is the schema'. What makes a changed row reach the database at all is the
     * fingerprint the seed carries for the table (TableMetadata.Xtra) - without it the hash would
     * match and this script would never run.
     *
     * ONE writer for every kind, and the arms are read off the BASELINE, never off the kind:
     * - a row of the file writes every column the deploy may write - not a stamp, not rv, not a
     *   computed one. The baseline's as the row names them or their empty (EmptyLiteral), IsSystem
     *   as 1: the row comes from the file and is written by the deploy alone. The author's only where
     *   the row names them, each travelling with a '$'-bit saying so - an author column the file did
     *   not speak about is left as it is;
     * - a row that LEFT the file is withdrawn, never erased: records point at it, deleting would fail
     *   on the foreign key wherever it is used and lose the name of the code wherever it is not. Void
     *   where the baseline has one ('no longer choosable' is exactly what Void says - dropping a value
     *   and writing 'void': true mean the same thing); handed to the user where it has IsSystem too
     *   (a chart's account stays for the postings holding it, closed for choosing; put back, the same
     *   merge restores it); kept where it has neither - a numbering's counters outlive it and the
     *   documents carry the numbers it issued, so that registry only grows;
     * - a row with IsSystem = 0 is the user's and the withdrawal never touches it.
     * Emitted for a declared seed file even when it is empty: emptying the file is the last arm for
     * every row. A set always has rows - its 'All' row is the platform's (SetRows).
     *
     * The column list is the TABLE's, not a list written here: a set of states carries two columns an
     * enum does not, and a merge spelled out by hand would write the rows and leave those two null -
     * silently, since they are nullable.
     */
    // internal, not private: the script IS the artifact (see the header), and nothing else can read it
    internal static String CreateRowsScript(IEnumerable<TableMetadata> tables)
    {
        var sb = new StringBuilder();
        foreach (var t in tables.Where(t => t.Rows.Count > 0 || t.Seed != null))
        {
            static Boolean Writable(TableColumn c) => !c.IsStamp && !c.HasSqlAs && c.Type != ColumnType.RowVersion;
            var baseline = t.DefaultColumns.Where(Writable).ToList();
            var authored = t.Columns.Where(c => Writable(c) && t.Rows.Any(r => r.Values.ContainsKey(c.Name))).ToList();
            var hasVoid = baseline.Any(c => c.Type == ColumnType.Void);
            var hasSystem = baseline.Any(c => c.Type == ColumnType.IsSystem);

            String Value(SeedRow row, TableColumn c) =>
                c.IsKey ? c.SqlLiteral(row.Id)
                : c.Type == ColumnType.IsSystem ? "1"
                : row.Values.GetValueOrDefault(c.Name) is String v ? c.SqlLiteral(v) : c.EmptyLiteral();

            var declared = baseline.Select(c => $"[{c.Name}] {c.SqlDataType()}")
                .Concat(authored.Select(c => $"[{c.Name}] {c.SqlDataType()}, [${c.Name}] bit"));
            var names = baseline.Select(c => $"[{c.Name}]")
                .Concat(authored.SelectMany(c => new[] { $"[{c.Name}]", $"[${c.Name}]" }));
            var rows = t.Rows.Select(r => $"\t({String.Join(", ",
                baseline.Select(c => Value(r, c))
                    .Concat(authored.SelectMany(c => new[] { Value(r, c), r.Values.ContainsKey(c.Name) ? "1" : "0" })))})");
            var updated = baseline.Where(c => !c.IsKey).Select(c => $"t.[{c.Name}] = s.[{c.Name}]")
                .Concat(authored.Select(c => $"t.[{c.Name}] = case when s.[${c.Name}] = 1 then s.[{c.Name}] else t.[{c.Name}] end"));
            var inserted = baseline.Concat(authored).Select(c => $"[{c.Name}]");
            var sources = baseline.Concat(authored).Select(c => $"s.[{c.Name}]");

            var insert = InsertValues($"@{t.Model}({String.Join(", ", names)})", rows);
            var left = hasVoid && hasSystem ? $"""

                when not matched by source and t.[{Constants.FieldNames.IsSystem}] = 1 then update set
                    t.[{Constants.FieldNames.IsSystem}] = 0,
                    t.[{Constants.FieldNames.Void}] = 1
            """
                : hasVoid ? $"""

                when not matched by source then update set
                    t.[{Constants.FieldNames.Void}] = 1
            """
                : String.Empty;

            sb.AppendLine($"""
            -- ROWS {t.SqlTableName}
            {CliDatabaseCreator.SQL_DIVIDER}
            begin
                set nocount on;
                declare @{t.Model} table({String.Join(", ", declared)});

            {insert}    merge {t.SqlTableName} as t
                using @{t.Model} as s
                on t.[{t.KeyColumn.Name}] = s.[{t.KeyColumn.Name}]
                when matched then update set
                    {String.Join($",{Environment.NewLine}        ", updated)}
                when not matched then insert ({String.Join(", ", inserted)}) values
                    ({String.Join(", ", sources)}){left};
            end
            go
            """);
        }
        return sb.ToString();
    }

    /* The one place a number is issued. A procedure and not inline SQL in every save: the pattern
     * is substituted in a dozen statements, and repeated per numbered endpoint it would be a dozen
     * chances for two of them to differ.
     *
     * Two ports, @Autonum and @Date, and a number out - the document's own date, because a number
     * belongs to the period the document is IN, not to the moment it was typed. A document with a
     * company adds two more: the company, which splits the counter, and its prefix, read by the
     * caller - the caller knows the catalog its company column points at, so the procedure stays
     * one for every numbering.
     *
     * No transaction of its own: the save calls it last inside its own, so the counter's lock is
     * held from here to the save's commit, and a rollback returns the number. See CLAUDE.md,
     * "Autonums".
     */
    internal static String CreateAutonumProcedureScript(IEnumerable<TableMetadata> tables)
    {
        var registry = tables.FirstOrDefault(t => t.Kind == TableKind.Autonum);
        if (registry == null)
            return String.Empty;
        var values = TableMetadataDefaults.CreateAutonumValuesTable(registry);

        // '$$' so that a single brace is content: the body is full of '{yyyy}' and two of them are
        // scanned for at run time, where doubling them would be a bug that only shows in output
        return $$"""
        -- AUTONUM
        {{CliDatabaseCreator.SQL_DIVIDER}}
        create or alter procedure {{TableMetadataDefaults.AutonumProcedureName()}}
        @Autonum {{registry.KeyColumn.SqlDataType()}},
        @Date date,
        @Company {{ColumnType.PlatformId.ToSqlDbTypeInfo().SqlFullName}} = null,
        @Prefix {{ColumnType.Prefix.ToSqlDbTypeInfo().SqlFullName}} = null,
        @Number nvarchar(64) output
        as
        begin
            set nocount on;
            set transaction isolation level read committed;

            declare @pattern nvarchar(255), @y int, @q int, @m int;

            select @pattern = [Pattern],
                @y = case when [Period] <> N'{{AutonumPeriod.None}}' then year(@Date) else 0 end,
                @q = case when [Period] = N'{{AutonumPeriod.Quarter}}' then datepart(quarter, @Date) else 0 end,
                @m = case when [Period] = N'{{AutonumPeriod.Month}}' then month(@Date) else 0 end
            from {{registry.SqlTableName}} where [Id] = @Autonum;

            /* Not a 'UI:' message: nothing here is the user's to fix, and the load refuses a
             * numbering that is not declared (CheckAutonumDeclaredAsync), so what is left to reach
             * this is a database behind its own metadata. That reader needs the key and the table,
             * which is exactly what a localized string cannot carry.
             */
            if @pattern is null
            begin
                declare @msg nvarchar(255) = concat(N'Autonum ''', @Autonum, N''' is not found in {{registry.SqlTableName}}. Redeploy the database');
                throw 60000, @msg, 0;
            end

            /* One statement, and 'holdlock' is what makes it one: update-then-insert lets two
             * callers both find no row for a period that has just begun and both insert one - a
             * counter split in two, and from then on every number issued twice. The lock is taken
             * over the table's unique index, so it is on that one key and not on a range of them.
             *
             * The company is compared so that null meets null: a document with no company counts in
             * the row whose company is empty, and the unique index already treats two nulls as one key.
             */
            declare @rtable table(number int);
            merge into {{values.SqlTableName}} with (holdlock) as t
            using (select @Autonum, @Company, @y, @q, @m) as s([Autonum], [Company], [Year], [Quart], [Month])
                on t.[Autonum] = s.[Autonum]
                    and (t.[Company] = s.[Company] or t.[Company] is null and s.[Company] is null)
                    and t.[Year] = s.[Year] and t.[Quart] = s.[Quart] and t.[Month] = s.[Month]
            when matched then update set t.[CurrentNumber] = t.[CurrentNumber] + 1
            when not matched then insert ([Autonum], [Company], [Year], [Quart], [Month], [CurrentNumber])
                values (s.[Autonum], s.[Company], s.[Year], s.[Quart], s.[Month], 1)
            output inserted.[CurrentNumber] into @rtable(number);

            declare @n int;
            select @n = number from @rtable;

            set @Number = replace(@pattern, N'{yyyy}', format(@Date, N'yyyy'));
            set @Number = replace(@Number, N'{yy}', format(@Date, N'yy'));
            set @Number = replace(@Number, N'{mm}', format(@Date, N'MM'));
            set @Number = replace(@Number, N'{qq}', format(datepart(quarter, @Date), N'00'));

            -- the counter's own token carries its width: '{nnnnn}' is five digits, zero padded
            declare @p0 int, @p1 int;
            set @p0 = charindex(N'{n', @Number);
            set @p1 = charindex(N'n}', @Number);
            set @Number = stuff(@Number, @p0, @p1 - @p0 + 2, format(@n, replicate(N'0', @p1 - @p0)));

            -- last: a prefix is the user's text, and one holding '{n' must not be taken for the counter.
            -- isnull, because replace() with a null gives null and the number would silently not be written
            set @Number = replace(@Number, N'{p}', isnull(@Prefix, N''));
        end
        go

        """;
    }

    private static String CreateChecksScript(IEnumerable<TableMetadata> tables)
    {
        var scripts = DeployTables(tables).Select(t => CliDatabaseCreator.CreateChecks(t.Table))
            .Where(s => !String.IsNullOrWhiteSpace(s))
            .ToList();
        if (scripts.Count == 0)
            return String.Empty;
        return $"-- CHECKS\n{String.Concat(scripts.Select(s => $"{s}\ngo\n"))}";
    }

    // Last, so a unique index meets the rows already in the table

    private static String CreateIndexesScript(IEnumerable<TableMetadata> tables)
    {
        var scripts = DeployTables(tables).Select(t => CliDatabaseCreator.CreateIndexes(t.Table))
            .Where(s => !String.IsNullOrWhiteSpace(s))
            .ToList();
        if (scripts.Count == 0)
            return String.Empty;

        var sb = new StringBuilder();
        sb.AppendLine("-- INDEXES");
        foreach (var script in scripts)
        {
            sb.AppendLine(script);
            sb.AppendLine("go");
        }
        return sb.ToString();
    }

    // the tables a save sends rows of: each gets a table type
    private static IEnumerable<TableMetadata> TypedTables(IEnumerable<TableMetadata> tables)
    {
        foreach (var table in tables.Where(t => !t.IsWrittenByPost && !t.IsTags && !t.IsTagEntries))
        {
            yield return table;
            foreach (var d in table.AllDetails())
                yield return d.Table;
        }
        if (tables.Any(t => t.HasTags))
            yield return TableMetadataDefaults.TagsTable();
    }

    /* A table type is positional: a save fills it by column order, not by name. The seed does not
     * carry that order, so two fields swapped in the file keep the hash, the deploy is skipped, and the
     * old type swaps their values without a word. The types join the hash themselves, ordered by the
     * table: the walk goes in file-system order, and that order is not a change.
     */
    internal static String TableTypesFingerprint(IEnumerable<TableMetadata> tables) =>
        String.Concat(TypedTables(tables).OrderBy(t => t.SqlTableName, StringComparer.Ordinal).Select(CliDatabaseCreator.CreateTableType));

    private static String CreateTableTypesScript(IEnumerable<TableMetadata> tables)
    {
        var strBuilder = new StringBuilder();
        strBuilder.AppendLine("-- TABLE TYPES");
        strBuilder.AppendLine(CliDatabaseCreator.CreateIdTableType());
        strBuilder.AppendLine("go");
        strBuilder.AppendLine(CliDatabaseCreator.CreateUserRoleTableType());
        strBuilder.AppendLine("go");
        strBuilder.AppendLine(CliDatabaseCreator.CreateUserBoundaryTableType());
        strBuilder.AppendLine("go");
        foreach (var table in TypedTables(tables))
        {
            strBuilder.AppendLine(CliDatabaseCreator.CreateTableType(table));
            strBuilder.AppendLine("go");
        }
        return strBuilder.ToString();
    }

    internal static String CreateForeignKeysScript(IEnumerable<TableMetadata> tables)
    {
        var strBuilder = new StringBuilder();
        strBuilder.AppendLine("-- FOREIGN KEYS");
        // the master -> the tagged table for tag entries, the header for a detail: the walk hands
        // it out, which is the only reason it carries one.
        foreach (var (table, master) in DeployTables(tables))
        {
            var fc = CliDatabaseCreator.CreateForeignKeys(table, master);
            if (!String.IsNullOrWhiteSpace(fc))
            {
                strBuilder.AppendLine(fc);
                strBuilder.AppendLine("go");
            }
        }
        return strBuilder.ToString();
    }

    /* The seed is the canonical representation of the schema, not just another chunk of
     * the script: the rest of the file (tables, types, foreign keys) is derived from the
     * same declaration. That is why the hash is taken from it - if it matches, there is
     * nothing to deploy and nothing to rebuild.
     * The invariant to keep: everything the deployment learns to do (indexes, CHECK
     * constraints, computed columns) must also make it into the seed. Otherwise the
     * change is there while the hash stays the same.
     *
     * And that is why the hash is NOT taken from the whole generated script, however
     * tempting that looks as a way to keep the invariant automatically. The hash has to be
     * a function of the DECLARATION: over the script it would answer 'did the generator's
     * output change' instead, so a reformatting in a platform release would re-run a full
     * deploy on every customer database - and the tables' DDL depends on the base the
     * database runs on, so one declaration would even hash differently on two of them.
     * A new fact reaches the hash by being written into the seed - see the 'xtra'
     * fingerprint of a table, which is what carries the declared values of a set.
     */

    private static readonly Version assVersion = Assembly.GetExecutingAssembly().GetName().Version ?? new();

    // the package's <Version>, the form a2v10_metadata.sql stamps into a2meta.SysParams
    internal static readonly String PlatformVersion = $"{assVersion.Major}.{assVersion.Minor}.{assVersion.Build}";

    internal static async Task<String?> GenerateMetadataSeedAsync(IEnumerable<TableMetadata> tables)
    {
        if (!tables.Any())
            return null;
        var sqlTables = new List<String>();
        var sqlColumns = new List<String>();

        static String Num(Int32? val) =>
            val?.ToString() ?? "null";

        static String ColumnRow(TableMetadata table, TableColumn col)
        {
            /* A self link and a folder link have no RefTable - one points at this table, the other at
             * the owner's folders; so does its foreign key (CreateForeignKeys)
             */
            var refTable = col.Type == ColumnType.Parent ? table
                : col.Type == ColumnType.Folder ? TableMetadataDefaults.CreateFoldersTable(table)
                : col.IsRef ? col.RefTable?.Storage : null;
            // one descriptor, four facets - this row is exactly where they must agree
            var ti = col.ToSqlDbTypeInfo();
            return $"\t({Str(table.SqlSchema)}, {Str(table.Table)}, {Str(col.Name)}, {Str(ti.SqlName)}, " +
                $"{Num(ti.Length)}, {Num(ti.Precision)}, {Num(ti.Scale)}, " +
                $"{(col.DeployNullable() ? 1 : 0)}, {Str(refTable?.SqlSchema)}, {Str(refTable?.Table)}, " +
                $"{Str(col.DeployDefault())}, {Str(col.SqlAs)})";
        }

        /* The master is the one the foreign keys are built from - same walk, so the seed cannot
         * disagree with the DDL. Written only where a link column exists: the walk hands a master
         * to the autonum counters too, and those are keyed by a code with no link at all.
         */
        void AddTable(TableMetadata t, TableMetadata? master)
        {
            var m = String.IsNullOrEmpty(t.MasterField) ? null : master;
            sqlTables.Add($"\t({Str(t.SqlSchema)}, {Str(t.Table)}, {Str(t.Xtra())}, " +
                $"{Str(m?.SqlSchema)}, {Str(m?.Table)}, {Str(m == null ? null : t.MasterField)})");
            foreach (var col in t.AllColumns())
                sqlColumns.Add(ColumnRow(t, col));
        }

        foreach (var (t, master) in DeployTables(tables))
            AddTable(t, master);

        // the hash is taken from the text, so the order must not depend on how the
        // file system happens to be enumerated
        sqlTables.Sort(StringComparer.Ordinal);
        sqlColumns.Sort(StringComparer.Ordinal);

        var sqlScript = $"""
        /* METADATA SEED. Version: {PlatformVersion} */
        begin
            set nocount on;
            declare @tables table([schema] sysname, [table] sysname, [xtra] nvarchar(64),
                [master_schema] nvarchar(128), [master_table] nvarchar(128),
                [master_column] nvarchar(128));
            declare @columns table([schema] sysname, [table] sysname, [column] sysname, [datatype] sysname,
                [length] int, [precision] tinyint, [scale] tinyint, [nullable] bit,
                [ref_schema] nvarchar(128), [ref_table] nvarchar(128), [default] nvarchar(128), [sql_as] nvarchar(max));

        {InsertValues("@tables([schema], [table], [xtra], [master_schema], [master_table], [master_column])", sqlTables)}
        {InsertValues("@columns([schema], [table], [column], [datatype], [length], [precision], [scale], [nullable], [ref_schema], [ref_table], [default], [sql_as])", sqlColumns)}

            -- merge tables
            merge a2meta.Tables as t
            using @tables as s
            on t.[schema] = s.[schema] and t.[table] = s.[table]
            when matched then update set
                t.[xtra] = s.[xtra],
                t.[master_schema] = s.[master_schema],
                t.[master_table] = s.[master_table],
                t.[master_column] = s.[master_column]
            when not matched then insert([schema], [table], [xtra],
                [master_schema], [master_table], [master_column]) values
               (s.[schema], s.[table], s.[xtra],
                s.[master_schema], s.[master_table], s.[master_column])
            when not matched by source then delete;

            -- merge columns
            merge a2meta.Columns as t
            using @columns as s
            on t.[schema] = s.[schema] and t.[table] = s.[table] and t.[column] = s.[column]
            when matched then update set
                t.[datatype] = s.[datatype],
                t.[length] = s.[length],
                t.[precision] = s.[precision],
                t.[scale] = s.[scale],
                t.[nullable] = s.[nullable],
                t.[ref_schema] = s.[ref_schema],
                t.[ref_table] = s.[ref_table],
                t.[default] = s.[default],
                t.[sql_as] = s.[sql_as]
            when not matched then insert
                ([schema], [table], [column], [datatype],
                 [length], [precision], [scale], [nullable], [ref_schema], [ref_table], [default], [sql_as]) values
                (s.[schema], s.[table], s.[column], s.[datatype],
                 s.[length], s.[precision], s.[scale], s.[nullable], s.[ref_schema], s.[ref_table], s.[default], s.[sql_as])
            when not matched by source then delete;
        end
        go
        """;

        return sqlScript;
    }

    /* 'go' alone on its line, in any case and with any line ending - as SSMS reads it. The generated
     * file has CRLF, but app.sql and full.sql carry scripts written by hand, and those come with LF too.
     * The line break before 'go' stays in the batch above it, so the count of lines below holds.
     */
    private static readonly Regex _goLine = new(@"^[ \t]*go[ \t]*\r?$", RegexOptions.Multiline | RegexOptions.IgnoreCase);

    // 'file' is where allScript lies on disk: the coordinates of a failure are lines in it
    public async Task DeployDatabaseAsync(String? dataSource, String file, String allScript)
    {
        if (String.IsNullOrWhiteSpace(allScript))
            return;
        var scripts = _goLine.Split(allScript);

        using var dbConn = await _dbContext.GetDbConnectionAsync(dataSource);
        using var cmd = dbConn.CreateCommand() as SqlCommand
            ?? throw new InvalidOperationException("Invalid Database provider");

        Int32 lineFrom = 1;
        Int32 lineTo = 1;
        try
        {
            foreach (var line in scripts)
            {
                lineTo = lineFrom + line.Count(c => c == '\n');
                cmd.CommandText = line;
                await cmd.ExecuteNonQueryAsync();
                lineFrom = lineTo; // the 'go' line: the break that ends it opens the next batch
            }
        }
        catch (Exception ex)
        {
            throw new DeployScriptException(ex, file, lineFrom, lineTo);
        }
    }
}
