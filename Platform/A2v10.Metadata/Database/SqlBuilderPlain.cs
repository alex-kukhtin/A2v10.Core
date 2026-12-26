// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Data;
using System.Dynamic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using A2v10.Data.Core.Extensions;
using A2v10.Data.Core.Extensions.Dynamic;
using A2v10.Data.Interfaces;

namespace A2v10.Metadata;

/* Where the load reads a record and its rows: each table by name, the record by its id - or, at birth
 * on basis, table variables of the same shape, filled from the source, and the empty key the new
 * record carries (SqlBuilder.BuildBirthSqlTextAsync). Everything that reads rows - the recordsets, the
 * map - asks this, so a born record is loaded by the same text as a stored one.
 */
internal sealed record LoadRows(Func<TableMetadata, String> From, String Key)
{
    internal static readonly LoadRows Stored = new(t => t.SqlTableName, "@Id");
}

internal partial class SqlBuilder
{

    Boolean IsNewModel()
    {
        var id = _descr.PlatformUrl.Id;
        if (String.IsNullOrWhiteSpace(id) || id == "new")
            return true;
        return false;
    }

    /* The initial values a new record takes from the url that opened it (InitialSource.Query). The
     * value arrives from the browser, so it never enters the SQL as text: a string parameter named
     * after the FIELD - a column name, already an identifier; the declared value is only the key it
     * is looked up by. Cast in SQL to the column's type with try_cast, so a value that does not parse
     * leaves the field empty, as an absent one does. Declared once, before the map, and read by both
     * the map (RefMapBuilder.GenerateInitialRefs) and the defaults.
     */
    IReadOnlyList<(String Key, String Param)> QueryInitials() =>
        IsNewModel()
            ? [.. Endpoint.AllInitials().Where(x => x.Value.Source == InitialSource.Query).Select(x => (x.Key, x.Value.Value))]
            : [];

    TableColumn QueryColumn(String key) =>
        Table.AllColumns().FirstOrDefault(c => c.Name == key)
            ?? throw new InvalidOperationException($"initialValues: '{key}' is not a column of {Table.SqlTableName}");

    /* An expression the file writes (InitialSource.Sql) takes the same road: declared as @Init<field>,
     * typed by the field and not by the expression, read by the map and the defaults alike - so a
     * reference resolves into its object whichever source gave its key.
     */
    IReadOnlyList<(String Key, String Expression)> SqlInitials() =>
        IsNewModel()
            ? [.. Endpoint.AllInitials().Where(x => x.Value.Source == InitialSource.Sql).Select(x => (x.Key, x.Value.Value))]
            : [];

    String? InitialVariablesSql()
    {
        var query = QueryInitials().Select(q =>
        {
            var column = QueryColumn(q.Key);
            // CAST takes system types only: an identifier is cast to the base the database reported
            var castTo = column.ToSqlDbTypeInfo().SqlName == "platformid" ? _descr.PlatformId.SqlTypeName : column.SqlDataType();
            return $"declare @Init{q.Key} {column.SqlDataType()} = try_cast(@Query{q.Key} as {castTo});";
        });
        var sql = SqlInitials().Select(s => $"declare @Init{s.Key} {QueryColumn(s.Key).SqlDataType()} = ({s.Expression});");
        var lines = query.Concat(sql).ToList();
        return lines.Count == 0 ? null : String.Join(Environment.NewLine, lines);
    }

    // the query keeps the name as the url spelled it, and a client may lower it
    String? QueryValue(String name)
    {
        var query = _descr.PlatformUrl.Query;
        return (query?.Get<Object>(name) ?? query?.Get<Object>(name.ToLowerInvariant()))?.ToString();
    }

    // '?Op=' carries the name the file uses; the column holds the code (MetadataExtensions.StartOperation)
    String? QueryInitialValue(String key, String param) =>
        QueryColumn(key).IsOperation ? Endpoint.StartOperation(QueryValue(param)) : QueryValue(param);

    /* The blobs the record's Image columns point at, under the type their RefIds name, with the token
     * the client reads by and posts back on Save (BlobService.CheckReferencesAsync). Root columns only:
     * an Image in a row set is refused at load.
     */
    String? BlobMap(LoadRows rows)
    {
        var images = Table.Columns.Where(c => c.Type == ColumnType.Image).Select(c => $"a.[{c.Name}]").ToList();
        if (images.Count == 0)
            return null;
        return $"""
            -- blobs
            select [!{Constants.Blobs.TypeName}!Map] = null, [Id!!Id] = b.Id, b.[Name], b.Mime, [Token!!Token] = b.AccessToken
            from {Constants.Blobs.Table} b inner join {rows.From(Table)} a on b.Id in ({String.Join(", ", images)})
            where a.Id = {rows.Key};
            """;
    }

    internal String BuildLoadPlainSqlText() =>
        BuildLoadPlainSqlText(LoadRows.Stored, birth: null,
            IsNewModel() ? GateSql(Gate.Create) : GateSql(Gate.View) + RecordCheck("@Id"));

    /* 'birth' fills the table variables 'rows' reads (BirthPrelude), so it runs before everything that reads the rows.
     * 'head' - the gate and the record check - is empty inside a save: the text is its tail there, and the
     * save's own are at its head.
     */
    String BuildLoadPlainSqlText(LoadRows rows, String? birth, String head)
    {
        var allColumns = Table.AllColumns().ToList();
        // var refs = allColumns.AllRefs().ToList();

        IEnumerable<String> plainSqlFields(String alias)
        {
            static Boolean includeColumn(TableColumn col)
                => col.Type != ColumnType.Void;
            return Table.AllColumns(includeColumn).Select(col => col.SqlModelColumnName(alias));
        }

        // the slots an object carries for its collections, the record's and a row's alike
        static IEnumerable<String> collectionSlots(TableMetadata master) =>
            master.Details.Values.SelectMany(d => d.RowSets()).Select(rs => $"[{rs.Collection}!{rs.Type}!Array] = null");

        /* The record's own tags, and the list it may pick from. The same pair the index emits and
         * under the same names: '{Model}.Tags' is what the editor binds to, the root 'Tags' is its
         * candidates.
         */
        String tagsRecordsets() => $"""
            -- tags
            select [!{TableMetadataDefaults.TagsTypeName()}!Array] = null, [Id!!Id] = t.Id,
                [Name!!Name] = t.[Name], t.[Color], t.[Memo],
                [!{Table.TypeName}.{Constants.FieldNames.Tags}!ParentId] = e.[{Table.Model}]
            from {TableMetadataDefaults.TagEntriesTableName(Table.Model)} e
                inner join {TableMetadataDefaults.TagsTableName()} t on t.[Id] = e.[Tag]
            where e.[{Table.Model}] = @Id and t.[For] = N'{Table.Model}';

            select [{Constants.FieldNames.Tags}!{TableMetadataDefaults.TagsTypeName()}!Array] = null,
                [Id!!Id] = t.Id, [Name!!Name] = t.[Name], t.[Color], t.[Memo]
            from {TableMetadataDefaults.TagsTableName()} t where t.[For] = N'{Table.Model}'
            order by t.[Id];
            """;

        String? generateDefaults()
        {
            if (!IsNewModel())
                return null;
            // everything a new record of THIS address starts on, declared and derived alike
            var initValues = Endpoint.AllInitials();
            if (initValues.Count == 0)
                return null;

            /* A value, whoever decided it - the file, the endpoint's own operation, the set's
             * initial state. A reference is written by its KEY and comes back as an object, so it
             * is emitted as a RefId and resolved through the map; the map is filled for it by
             * RefMapBuilder.GenerateInitialRefs, from the same list and the same value
             * (SqlInitialValue), and without that the control opens empty. AllColumns: a fixed field
             * may be one the kind adds (Done, IsSystem), not only a declared one.
             */
            String getDefault(String key, InitialMetadata initial)
            {
                var column = QueryColumn(key);
                var member = column.IsRef ? $"[{Table.Model}.{key}!{column.RefTableCheck.Storage.RefTypeName}!RefId]"
                    : initial is { Source: InitialSource.Context, Value: Constants.ContextValues.Today } ? $"[{Table.Model}.{key}!!Utc]"
                    : $"[{Table.Model}.{key}]";
                return $"{member} = {column.SqlInitialValue(initial)}";
            }

            var sb = new StringBuilder("select [!$Defaults!] = null, ");

            sb.AppendJoin(", ", initValues.Select(p => getDefault(p.Key, p.Value)));
            sb.AppendLine(";");
            return sb.ToString();
        }

        var sb = new StringBuilder($"""
            -- load for {Table.Model}

            set nocount on;
            set transaction isolation level read uncommitted;
            {head}

            """);
        sb.AppendLine();

        if (birth != null)
        {
            sb.AppendLine(birth);
            sb.AppendLine();
        }

        /* STEP 1: main recordset. 'MainObject', not 'Object': the record this page edits. The reader
         * fills TRoot.MainObject and IDataModel.MainElement by it, the client gets '$main'.
         */
        sb.AppendLine("-- main recordset");

        sb.Append($"""
            select [{Table.Model}!{Table.TypeName}!MainObject] = null, {String.Join(", ", plainSqlFields("a"))}
            """);
        // slots the object carries beyond its own columns: one per collection, and the tags array
        List<String> arraySlots = [.. collectionSlots(Table)];
        if (Table.HasTags)
            arraySlots.Add(
                $"[{Constants.FieldNames.Tags}!{TableMetadataDefaults.TagsTypeName()}!Array] = null");

        if (arraySlots.Count > 0)
        {
            sb.AppendLine(",");
            sb.Append("  ");
            sb.AppendJoin(", ", arraySlots);
            sb.AppendLine();
        }
        else
        {
            sb.AppendLine();
        }
        sb.AppendLine($"from {rows.From(Table)} a where a.Id = {rows.Key};");


        /* The rows of one collection under one type of its master, and right after them what is inside
         * them: the reader puts a row into an object it has already read. 'ofMaster' says which rows are
         * the master's; below the first level it carries the kind of the row they lie in, so a collection
         * inside a row with kinds arrives once per kind.
         */
        void writeRows(TableMetadata dt, String masterType, String ofMaster, Int32 depth)
        {
            // a name per level: the predicate of an inner one nests the outer
            var a = depth == 0 ? "d" : $"d{depth}";

            static Boolean includeDetailsColumn(TableColumn col)
                => col.Type != ColumnType.RowKind && col.Type != ColumnType.Id;

            List<String> fields = [.. dt.Columns.Where(includeDetailsColumn).Select(col => col.SqlModelColumnName(a)),
                .. collectionSlots(dt)];

            /* One recordset per kind, each with its own type and its own collection in the
             * envelope. The discriminator never leaves the server: a row's kind is the
             * collection it arrives in, which is why the filter sits here and RowKind is
             * not among the columns sent (includeDetailsColumn).
             *
             * A collection without kinds is the same shape with a single pass - so the two
             * cases differ in the list, not in the emitting code below.
             */
            foreach (var (kind, collection, type) in dt.RowSets())
            {
                var filter = kind == null ? String.Empty : $" and {a}.[{dt.RowKindField}] = N'{kind}'";
                var own = $"from {rows.From(dt)} {a} where {a}.[{dt.MasterField}] {ofMaster}{filter}";
                sb.AppendLine($"""
                select [!{type}!Array] = null, [Id!!Id] = {a}.Id, [RowNo!!RowNumber] = {a}.RowNo,
                """);
                if (fields.Count > 0)
                {
                    sb.Append($"  {String.Join(", ", fields)}");
                    sb.AppendLine(",");
                }
                sb.AppendLine($"""
                  [!{masterType}.{collection}!ParentId] = {a}.[{dt.MasterField}]
                {own}
                order by {a}.RowNo;
                """);
                foreach (var inner in dt.Details.Values)
                    writeRows(inner, type, $"in (select {a}.Id {own})", depth + 1);
            }
        }

        if (Table.Details.Count > 0)
        {
            // STEP 2: DETAILS
            sb.AppendLine();
            foreach (var d in Table.Details.Values)
                writeRows(d, Table.TypeName, $"= {rows.Key}", 0);
        }


        if (Table.HasTags)
        {
            sb.AppendLine();
            sb.AppendLine(tagsRecordsets());
        }

        // before the map: it reads these for the references among them
        if (InitialVariablesSql() is { } initialVariables)
        {
            sb.AppendLine();
            sb.AppendLine(initialVariables);
        }

        var refMap = new RefMapBuilder(Endpoint, isPlain: true, hasDefaults: IsNewModel(), rows);

        // STEP 3: map recordsets

        refMap.WriteRefMap(sb);

        if (BlobMap(rows) is { } blobMap)
        {
            sb.AppendLine();
            sb.AppendLine(blobMap);
        }

        // without the 'All' row: a record picks a value, and 'all of them' is not one
        foreach (var en in ReferencedSets(withDetails: true))
        {
            sb.AppendLine();
            sb.AppendLine(ValuesRecordset(en, withAll: false));
        }

        /* The operations a document switches between ride with the record, as a set's values do: the
         * living ones of THIS document, in the order its file lists them. A document on an operation
         * that has since become void still shows its name - that comes through the map.
         */
        if (Endpoint.Declaration.OperationDeclarations.Count > 0)
        {
            var registry = Table.AllColumns().First(c => c.IsOperation).RefTableCheck.Storage;
            sb.AppendLine();
            sb.AppendLine($"""
                -- operations of the document
                select [{registry.CollectionName}!{registry.TypeName}!Array] = null,
                    [Id!!Id] = e.[{Constants.FieldNames.Id}], [Name!!Name] = e.[{Constants.FieldNames.Name}]
                from {registry.SqlTableName} e
                where e.[{Constants.FieldNames.Document}] = N'{Endpoint.Name}' and e.[{Constants.FieldNames.Void}] = 0
                order by e.[{Constants.FieldNames.Order}];
                """);
        }

        var defs = generateDefaults();
        if (defs != null) {
            sb.AppendLine();
            sb.AppendLine(defs);
        }

        // STEP 5: system recorset
        var readOnly = ReadOnlyFlag("a");
        if (readOnly != null)
        {
            sb.AppendLine();
            sb.AppendLine("-- system recordset");
            sb.Append($"""
                select [!$System!] = null, [!!ReadOnly] = {readOnly}
                from {Table.SqlTableName} a where a.Id = @Id;
                """);
        }
        return sb.ToString();
    }

    // What makes a record read-only: a posted document, a row the deploy writes (IsSystem - editing it is forbidden whole, see CLAUDE.md, "Chart of accounts")
    String? ReadOnlyFlag(String alias) => Table.IsDocument ? $"{alias}.[{Constants.FieldNames.Done}]"
        : Table.AllColumns().Any(c => c.Type == ColumnType.IsSystem) ? $"{alias}.[{Constants.FieldNames.IsSystem}]"
        : null;

    // the refusal of a write over that flag - a save and a delete say the same
    String ReadOnlyError => SqlExtensions.UserError(Table.IsDocument ? "Error.Document.AlreadyApplied" : "Error.Element.IsSystem");

    public async Task<IDataModel> LoadPlainModelAsync()
    {
        var basedOn = BasedOnQueryValue();
        var sqlQuery = basedOn == null ? BuildLoadPlainSqlText() : await BuildBirthSqlTextAsync();
        var basisId = basedOn == null ? null : PlatformId.ParseId(basedOn)
            ?? throw new InvalidOperationException($"{Endpoint.Path}: '?{Constants.FieldNames.BasedOnQuery}={basedOn}' is not an id");

        // a document listing no operations declares no query initial for the column, so nothing else would read '?Op=' to refuse it
        if (IsNewModel() && Endpoint.Declaration.OperationDeclarations.Count == 0)
            Endpoint.StartOperation(QueryValue(Constants.FieldNames.OperationQuery));

        return await _dbContext.LoadModelSqlAsync(DataSource, sqlQuery, dbprms =>
        {
            AddDefaultParameters(dbprms);
            dbprms.AddString("@Id", _descr.PlatformUrl.Id);
            foreach (var (key, param) in QueryInitials())
                dbprms.AddString($"@Query{key}", QueryInitialValue(key, param));
            if (basisId != null)
                dbprms.AddTyped("@BasedOn", PlatformId.SqlDbType, basisId);
        });
    }

    /* A reference to an owned record, held against the owner its picker filtered by
     * (MetadataExtensions.OwnerLinks): a record owned by someone else is refused, one owned by nobody
     * is everyone's and passes (SqlExtensions.OwnerMatch). An empty field checks nothing, as it filtered
     * nothing. Over what was SENT and before the merge: the picker is the browser's half, this is the
     * half that is not. A row set at a time: the rule 'owner' of a kind can name another field than
     * its neighbour's (a debit row by the debtor, a credit row by the creditor).
     */
    internal static String OwnerCheck(TableMetadata table, DeclarationMetadata declaration)
    {
        var sb = new StringBuilder();

        /* 'holders' - what the rows of each level between the source and the record were sent as, the nearest
         * first: a row inside a row knows its holder by the GUID both were sent with.
         */
        void check(String source, IReadOnlyList<TableMetadata> scopes, IReadOnlyList<String> holders, IReadOnlyDictionary<String, OwnerDescriptor> declared)
        {
            var record = scopes.Count - 1;
            String alias(Int32 level) => level == 0 ? "s" : level == record ? "h" : $"p{level}";

            foreach (var reference in scopes[0].AllColumns())
            {
                var links = reference.OwnerLinks(scopes, declared);
                if (links.Count == 0)
                    continue;
                var mismatch = links.Select(l =>
                {
                    var value = $"{alias(l.Level)}.[{l.Field.Name}]";
                    return $"{value} is not null and not {SqlExtensions.OwnerMatch($"r.[{l.Owner.Name}]", value)}";
                });
                var reach = links.Select(l => l.Level).Where(l => l != record).DefaultIfEmpty(0).Max();
                var joins = String.Concat(Enumerable.Range(1, reach).Select(l =>
                    $" inner join {holders[l - 1]} {alias(l)} on {alias(l)}.[{Constants.FieldNames.Guid}] = {alias(l - 1)}.[{Constants.FieldNames.ParentGuid}]"));
                if (record > 0 && links.Any(l => l.Level == record))
                    joins += $" cross join @{table.Model} h";
                sb.AppendLine($"""
                if exists(select 1 from {source} s{joins}
                    inner join {reference.RefTableCheck.Storage.SqlTableName} r on r.[Id] = s.[{reference.Name}]
                    where {String.Join(" or ", mismatch.Select(m => $"({m})"))})
                    {SqlExtensions.UserError("Error.Owner")}
                """);
            }
        }

        // a level as it was sent: one parameter per kind of a collection of the record (SentDetails)
        static String sentAs(DetailsNode node) =>
            node.Table.IsNested ? node.NestedParam
            : node.Table.Kinds.Count == 0 ? $"@{node.Path}"
            : $"({String.Join(" union all ", node.Table.RowSets().Select(rs => $"select * from @{rs.Collection}"))})";

        check($"@{table.Model}", [table], [], declaration.Owners);
        var nodes = table.AllDetails().ToDictionary(n => n.Path);
        foreach (var node in nodes.Values)
        {
            List<String> holders = [];
            for (var at = node.Path.LastIndexOf('.'); at > 0; at = node.Path.LastIndexOf('.', at - 1))
                holders.Add(sentAs(nodes[node.Path[..at]]));
            foreach (var rowSet in declaration.DetailsAt(node.Path).RowSets)
                check(node.Table.IsNested ? node.NestedParam : $"@{rowSet.Collection}", table.ScopesAt(node.Path), holders, rowSet.Owners);
        }
        return sb.ToString();
    }

    // the record the save sends is the one row of the table-valued parameter named after the model
    String SentId => $"(select [{Constants.FieldNames.Id}] from @{Table.Model})";

    internal Gate SaveGate() => Gate.Save(Table.SqlTableName, SentId);

    /* What was sent keeps an operation of this document: a foreign one would move the row into
     * another document, or create one of it under this document's gate.
     */
    internal String SentOperationCheck() => OwnOperations("s") is { } own
        ? $"""
        if exists(select 1 from @{Table.Model} s where not ({own}))
            {SqlExtensions.UserError("UIError.AccessDenied")}
        """
        : String.Empty;

    /* The rows of every collection, merged into their tables. Matched by Id AND by the master: an id is per
     * table, so without the master a row id of another document would update that document's row through
     * this one's gate. Unmatched, it is inserted as a new row of this document; the foreign row is untouched.
     */
    internal String MergeDetailsSql()
    {
        if (Table.Details.Count == 0)
            return String.Empty;
        var sb = new StringBuilder("-- merge details");
        sb.AppendLine();
        // the collections that hold others -> the variable their Ids are in
        var maps = new Dictionary<TableMetadata, String>(ReferenceEqualityComparer.Instance);

        /* One table, N table-valued parameters - one per kind, since that is how the model
         * splits. The kind itself is never sent: it is a literal here, so a row cannot
         * arrive claiming a kind other than the collection it came in, and it is excluded
         * from 'update set' (IsRowFieldUpdated) so an existing row never changes kind.
         *
         * The delete pass is limited to the DECLARED kinds. Without that, a row whose kind
         * was removed from the metadata - and which therefore arrives in no parameter -
         * matches nothing in the source and is deleted on the next save of the document.
         * Bounded this way it is only orphaned, and an orphan can still be recovered.
         *
         * A collection inside a row hangs under Ids that exist only once its master is merged, so the
         * merge of the master hands them over by the GUID each row was sent with (DetailsNode.IdMap). It
         * fires for a deleted row too, with nothing in either column: so both are nullable, and what was
         * inside that row went with it by the cascade.
         */
        String mergeDetails(DetailsNode node)
        {
            var table = node.Table;
            List<TableColumn> updateFields = [.. table.AllColumns(c => c.IsRowFieldUpdated())];
            var kindField = table.Kinds.Count > 0 ? table.RowKindField : null;

            var with = String.Empty;
            var source = $"@{table.DetailsKey}";
            var master = "@Id";
            var ofMaster = "= @Id";
            if (kindField != null)
            {
                with = $"""
				with ST as (
				    {String.Join("\nunion all\n", table.Kinds.Keys.Select(k => $"select [$Kind] = N'{k}', * from @{table.KindCollectionName(k)}"))}
				)

				""";
                source = "ST";
            }
            else if (table.IsNested)
            {
                var ids = maps[node.Master];
                source = $"(select [$Master] = m.[Id], r.* from {node.NestedParam} r inner join {ids} m on m.[{Constants.FieldNames.Guid}] = r.[{Constants.FieldNames.ParentGuid}])";
                master = "s.[$Master]";
                ofMaster = $"in (select [Id] from {ids})";
            }

            var declare = String.Empty;
            var output = String.Empty;
            if (table.Details.Count > 0)
            {
                maps.Add(table, node.IdMap);
                declare = $"declare {node.IdMap} table([Id] {table.KeyColumn.SqlDataType()} null, [{Constants.FieldNames.Guid}] uniqueidentifier null);{Environment.NewLine}";
                output = $"{Environment.NewLine}output inserted.[Id], s.[{Constants.FieldNames.Guid}] into {node.IdMap}([Id], [{Constants.FieldNames.Guid}])";
            }

            List<String> insertFields = [$"[{table.MasterField}]", .. updateFields.Select(f => $"[{f.Name}]")];
            List<String> insertValues = [master, .. updateFields.Select(f => f.SentValue("s"))];
            var declaredOnly = String.Empty;
            if (kindField != null)
            {
                insertFields.Insert(1, $"[{kindField}]");
                insertValues.Insert(1, "s.[$Kind]");
                declaredOnly = $" and t.[{kindField}] in ({String.Join(", ", table.Kinds.Keys.Select(k => $"N'{k}'"))})";
            }

            return $"""
				{declare}{with}merge {table.SqlTableName} as t
				using {source} as s
				on t.[Id] = s.[Id] and t.[{table.MasterField}] = {master}
				when matched then update set
				    {String.Join(',', updateFields.Select(f => $"t.[{f.Name}] = {f.SentValue("s")}"))}
				when not matched then insert
				    ({String.Join(',', insertFields)}) values
				    ({String.Join(',', insertValues)})
				when not matched by source and t.[{table.MasterField}] {ofMaster}{declaredOnly} then delete{output};
				""";
        }

        // a master before what is inside it: the walk goes in that order
        foreach (var node in Table.AllDetails())
        {
            sb.AppendLine(mergeDetails(node));
            sb.AppendLine();
        }
        return sb.ToString();
    }

    // the text of the save, built without the database
    internal String SaveSqlText()
    {
        /* Read 'with (updlock)' inside the save's transaction: the lock is held to the commit, so a
         * second save of the same record waits here and then sees the new rv. Read plainly, both
         * passed the check and the second overwrote the first.
         */
        String CheckRowVersion()
        {
            if (Table.AllColumns(c => c.Type == ColumnType.RowVersion).Any())
            {
                var elemName = Table.IsDocument ? "Document" : "Element";
                return $"""
                    if exists(select * from @{Table.Model} t inner join {Table.SqlTableName} c with (updlock) on c.Id = t.Id
                        where t.rv is not null and t.rv <> c.rv)
                    {SqlExtensions.UserError($"Error.{elemName}.RowVersion")}
                """;
            }
            return String.Empty;
        }

        /* The flag of the load closes the form, and only a form obeys it: a caller with no screen would
         * rewrite a posted document under the journals it wrote. In the transaction, as rv: post takes
         * the same row, so a save waits here and sees the flag.
         */
        String CheckReadOnly()
        {
            if (ReadOnlyFlag("c") is not { } flag)
                return String.Empty;
            return $"""
                if exists(select * from @{Table.Model} t inner join {Table.SqlTableName} c with (updlock) on c.Id = t.Id where {flag} = 1)
                {ReadOnlyError}
            """;
        }

        /* Tags are not a detail: no fields of their own, no RowNo, nothing to update - a row either
         * is in the set or is not. So the merge has no 'when matched' arm, and what is deleted is
         * bounded by the master exactly as the details merges bound theirs.
         *
         * The parameter is the platform's, so it lives under '$' (CLAUDE.md, "Names"): the record's
         * own TVP and its collections' are named after the model and the collection keys, and an
         * author's 'Tags' collection would have declared @Tags a second time.
         */
        String MergeTags()
        {
            if (!Table.HasTags)
                return String.Empty;
            return $"""
            -- merge tags
            merge {TableMetadataDefaults.TagEntriesTableName(Table.Model)} as t
            using {TagsParam} as s
            on t.[{Table.Model}] = @Id and t.[Tag] = s.[Id]
            when not matched then insert ([{Table.Model}], [Tag]) values (@Id, s.[Id])
            when not matched by source and t.[{Table.Model}] = @Id then delete;
            """;
        }

        /* Where a numbering is declared, the merge is asked for two more things about the row it
         * wrote: whether it inserted one, and what stood in the number column afterwards. Both
         * answers are about what LANDED - reading the parameter again would answer what was sent,
         * which is a different question and takes its own scan to ask.
         *
         * The pair is checked at load (DatabaseMetadataProvider.CheckAutonumColumn), so First()
         * here cannot come up empty.
         */
        var autonumColumn = String.IsNullOrEmpty(Endpoint.Declaration.Autonum)
            ? null
            : Table.AllColumns().First(c => c.Type == ColumnType.Autonum);
        // a catalog numbered by a code has no date of its own; a document always has one
        var autonumDate = autonumColumn == null
            ? null
            : Table.AllColumns().FirstOrDefault(c => c.Type == ColumnType.Date);
        // the company splits the counter; at most one, checked at load (CheckOnePerTable)
        var autonumCompany = autonumColumn == null
            ? null
            : Table.AllColumns().FirstOrDefault(c => c.Type == ColumnType.Company);

        List<(String Declared, String Output, String Into)> extras = [];
        if (autonumColumn != null)
        {
            if (autonumCompany == null)
                extras.Add(("[act] nvarchar(10)", "$action", "[act]"));
            extras.Add(("[num] nvarchar(64)", $"inserted.[{autonumColumn.Name}]", "[num]"));
            if (autonumDate != null)
                extras.Add(("[dt] date", $"inserted.[{autonumDate.Name}]", "[dt]"));
            if (autonumCompany != null)
            {
                var type = autonumCompany.SqlDataType();
                extras.Add(($"[comp] {type}", $"inserted.[{autonumCompany.Name}]", "[comp]"));
                extras.Add(($"[oldcomp] {type}", $"deleted.[{autonumCompany.Name}]", "[oldcomp]"));
            }
        }
        var rtableExtra = String.Concat(extras.Select(e => $", {e.Declared}"));
        var outputExtra = String.Concat(extras.Select(e => $", {e.Output}"));
        var outputIntoExtra = String.Concat(extras.Select(e => $", {e.Into}"));

        /* Issued after the merge, not inside it: there the insert list and its values are one
         * string, and wrapping one column in isnull() would have to break them apart for every
         * table.
         *
         * One condition, and both halves of it are load bearing. Only over an empty column, because
         * the user may write a number himself and correcting one is his right. And only on an
         * event - not 'whenever it is empty', which would number a document dated 2023 out of the
         * 2023 counter today: a row of authentic-looking last-year numbers, ordered by who opened
         * what. The price is that turning numbering on leaves old documents unnumbered and nothing
         * says so; that is a migration, where the order can be chosen. See ISSUES 3.8.
         *
         * The event is the moment the record first has all of the counter's key. Without a company
         * that is the insert. With one it is the save where the company goes from empty to filled -
         * the insert with a company among them, since 'deleted' is empty there: a draft saved with
         * no company would otherwise draw from the counter of no company, and repeat a number of the
         * company it is given later.
         */
        String Autonum()
        {
            if (autonumColumn == null)
                return String.Empty;
            var date = autonumDate != null ? "(select top(1) [dt] from @rtable)" : "getdate()";
            var issued = autonumCompany == null
                ? "[act] = N'INSERT'"
                : "[comp] is not null and [oldcomp] is null";
            List<String> declares = [$"declare @AutonumNo nvarchar(64), @AutonumDate date = {date};"];
            List<String> args = [$"@Autonum = N'{Endpoint.Declaration.Autonum}'", "@Date = @AutonumDate"];
            if (autonumCompany != null)
            {
                declares.Add($"declare @AutonumCompany {autonumCompany.SqlDataType()} = (select top(1) [comp] from @rtable);");
                args.Add("@Company = @AutonumCompany");
                // one prefix column or none is an answer; two is a guess, refused at load where '{p}' is written
                var catalog = autonumCompany.RefTableCheck.Storage;
                var prefixes = catalog.AllColumns(c => c.Type == ColumnType.Prefix).Take(2).ToList();
                if (prefixes.Count == 1)
                {
                    declares.Add($"declare @AutonumPrefix {prefixes[0].SqlDataType()} = (select [{prefixes[0].Name}] from {catalog.SqlTableName} where [Id] = @AutonumCompany);");
                    args.Add("@Prefix = @AutonumPrefix");
                }
            }
            args.Add("@Number = @AutonumNo output");
            return $"""
            -- autonum
            if exists(select 1 from @rtable where {issued} and isnull([num], N'') = N'')
            begin
                {String.Join($"{Environment.NewLine}    ", declares)}
                exec {TableMetadataDefaults.AutonumProcedureName()} {String.Join(", ", args)};
                update {Table.SqlTableName} set [{autonumColumn.Name}] = @AutonumNo where [Id] = @Id;
            end;

            """;
        }

        String buildSqlUpdateText()
        {
            // the key of THIS table: platformid for most, an account code for a chart of accounts
            var keyType = Table.KeyColumn.SqlDataType();

            var updatedFields = Table.AllColumns(c => Endpoint.IsHeaderSaved(c))
                .Select(c => $"t.[{c.Name}] = {c.SentValue("s")}");
            var inserted = Table.AllColumns(c => c.IsFieldInserted()).ToList();
            var insertedFields = inserted.Select(c => $"[{c.Name}]").ToList();
            List<String> insertedValues = [.. inserted.Select(c => c.SentValue("s"))];
            /* A new record is created and modified by the same hand, so both stamps are written on
             * insert: left to its default, the modification stamp would name the system user.
             */
            if (Table.HasStamps)
            {
                insertedFields.AddRange([$"[{Constants.FieldNames.UserCreated}]", $"[{Constants.FieldNames.UtcDateCreated}]",
                    $"[{Constants.FieldNames.UserModified}]", $"[{Constants.FieldNames.UtcDateModified}]"]);
                insertedValues.AddRange(["@UserId", "getutcdate()", "@UserId", "getutcdate()"]);
            }

            var sb = new StringBuilder($"""
            set nocount on;
            set transaction isolation level read committed;
            set xact_abort on;
            {GateSql(SaveGate())}{RecordCheck(SentId)}

            declare @rtable table(Id {keyType}{rtableExtra});
            declare @Id {keyType};

            begin tran;

            """);
            /* One transaction from the row-version check to the number; 'xact_abort' rolls all of it
             * back on any error. Without it every statement committed alone, and a row that failed
             * left the header written and the number spent. See CLAUDE.md, "Autonums".
             */
            // STEP:1 - check row version
            sb.AppendLine(CheckRowVersion());
            sb.AppendLine(CheckReadOnly());
            sb.AppendLine(OwnerCheck(Table, Endpoint.Declaration));
            sb.AppendLine(SentOperationCheck());

            // STEP:2 - merge main
            sb.AppendLine($"""
            -- merge main table
            merge {Table.SqlTableName} as t
            using @{Table.Model} as s
            on t.[Id] = s.[Id]
            when matched then update set
              {String.Join(",\n", updatedFields)}{ModifiedStamp("t.")}
            when not matched then insert
              ({String.Join(',', insertedFields)}) values
              ({String.Join(',', insertedValues)})
            output inserted.[Id]{outputExtra} into @rtable([Id]{outputIntoExtra});

            select @Id = [Id] from @rtable;

            """);

            // STEP:3 update details

            sb.AppendLine(MergeDetailsSql());

            sb.AppendLine(MergeTags());

            // STEP:3a - the number, last: the counter's lock is held from here to the commit only
            sb.AppendLine(Autonum());

            sb.AppendLine("commit tran;");

            // STEP:4 return select

            sb.AppendLine(BuildLoadPlainSqlText(LoadRows.Stored, birth: null, head: String.Empty));

            return sb.ToString();
        }

        return buildSqlUpdateText();
    }

    /* The rows of every collection as the parameters MergeDetailsSql reads: one per row set of the record,
     * and one per collection inside a row, whatever kind the row is of - its rows know their master by GUID.
     * An empty one is sent as well: the text names it.
     */
    internal List<(String Name, String TypeName, DataTable Table)> SentDetails(ExpandoObject? item)
    {
        List<(String Name, String TypeName, DataTable Table)> sent = [];

        void Collect(DetailsNode node, IReadOnlyList<SentRow> masters)
        {
            var table = node.Table;
            var builder = new DataTableBuilder(table, PlatformId, AllowEmptyStrings);
            List<SentRow> all = [];
            /* The parameter is named after the collection it carries, not after the kind:
             * 'Stock' declared in both Rows and Links is legal and would give two @Stock
             * in one batch. The table type is one either way - one table, one shape.
             */
            foreach (var (_, collection, _) in table.RowSets())
            {
                List<SentRow> rows = [.. masters.SelectMany(m => (m.Row.Get<List<Object>>(collection) ?? [])
                    .OfType<ExpandoObject>().Select(r => new SentRow(r, Guid.NewGuid(), m.Guid)))];
                sent.Add((table.IsNested ? node.NestedParam : $"@{collection}", table.SqlTableTypeName, builder.BuildDataTable(rows)));
                all.AddRange(rows);
            }
            foreach (var (key, inner) in table.Details)
                Collect(new DetailsNode($"{node.Path}.{key}", inner, table), all);
        }

        foreach (var (key, details) in Table.Details)
            Collect(new DetailsNode(key, details, Table), item == null ? [] : [new SentRow(item, Guid.Empty, Guid.Empty)]);
        return sent;
    }

    public async Task<ExpandoObject> SavePlainModelAsync(ExpandoObject data, ExpandoObject savePrms)
    {
        var sqlText = SaveSqlText();

        var item = data.Get<ExpandoObject>(Table.Model);
        var tableBuilder = new DataTableBuilder(Table, PlatformId, AllowEmptyStrings);
        var dtable = tableBuilder.BuildDataTable(item);

        var detailsTables = SentDetails(item);

        var dm = await _dbContext.LoadModelSqlAsync(DataSource, sqlText, dbprms =>
        {
            AddDefaultParameters(dbprms);
            dbprms.AddStructured($"@{Table.Model}", Table.SqlTableTypeName, dtable);
            foreach (var (name, typeName, table) in detailsTables)
                dbprms.AddStructured(name, typeName, table);
            if (Table.HasTags)
                dbprms.AddStructured(TagsParam, Constants.SqlNames.IdTableType,
                    DataTableBuilder.BuildIdTable(item?.Get<List<Object>>(Constants.FieldNames.Tags), PlatformId));
            // the load after the save reads them too (BuildLoadPlainSqlText); a save has no url to take them from
            foreach (var (key, _) in QueryInitials())
                dbprms.AddString($"@Query{key}", null);
        });

        return dm.Root;
    }
}
