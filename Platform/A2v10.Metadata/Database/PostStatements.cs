// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;

namespace A2v10.Metadata;

/* What posting and unposting DO, as the body of a statement - the inserts and deletes the platform
 * maps, or the procedures that replace them. The frame around it (the transaction, the Done lock)
 * is the same either way and lives in SqlBuilderPost, which is why this hands out bodies and not a
 * script: the two spellings differ in the body alone.
 *
 * Built at load (ResolvePostAsync) so a wrong 'post' fails there and not under the button. Rebuilt
 * per invocation rather than kept: the endpoint is never mutated after publication.
 */
internal sealed class PostStatements
{
    private readonly NormalEndpointMetadata _endpoint;
    private readonly TableMetadata _table;

    internal PostStatements(NormalEndpointMetadata endpoint)
    {
        _endpoint = endpoint;
        _table = endpoint.Storage;
        var posts = endpoint.Declaration.Posts().ToList();
        if (posts.Count == 0)
            throw new InvalidOperationException($"Post: {endpoint.Path} declares no 'post'");

        /* Whoever writes the rows: the dialog filters by provenance, and so does an unpost that was
         * not declared. A journal without it takes rows nothing can find again.
         */
        foreach (var journal in posts.SelectMany(p => p.Post).SelectMany(p => p.Targets))
            WriterColumn(journal, _table);

        if (posts is [(null, var own)])
        {
            var (post, unPost, moniker) = Bodies(own);
            (Post, UnPost) = moniker ? (DeclareMoniker + post, DeclareMoniker + unPost) : (post, unPost);
            // the code is the document's operation, any of its own - or its name, without an operation column
            if (moniker)
                MonikerKeys = OperationColumn == null ? [MonikerKey(_endpoint.Name)] : [.. _endpoint.DocumentOperations().Select(MonikerKey)];
            return;
        }

        /* One body per operation, chosen by the code the document carries when it is posted. The
         * switch costs the server nothing: the code is read at the moment of posting, and a posted
         * document is read-only, so the unpost meets the same code the post did.
         */
        var bodies = posts.Select(p => (p.Operation!.Id, Bodies: Bodies(p.Post))).ToList();
        // a variable is declared once per batch, whichever branch reads it
        var declare = bodies.Any(b => b.Bodies.Moniker) ? DeclareMoniker : String.Empty;
        Post = declare + Dispatch(bodies.Select(b => (b.Id, b.Bodies.Post)));
        UnPost = declare + Dispatch(bodies.Select(b => (b.Id, b.Bodies.UnPost)));
        // a body runs for the code it is chosen by, so that code is the one its moniker carries
        MonikerKeys = [.. bodies.Where(b => b.Bodies.Moniker).Select(b => MonikerKey(b.Id))];
    }

    /* The keys the names of this writer's monikers are spelled with, one per code it can carry -
     * what the dictionary has to translate, since no screen shows them before a document is posted.
     */
    internal IReadOnlyList<String> MonikerKeys { get; } = [];

    private const String MonikerParam = "@Moniker";
    private const String DeclareMoniker = $"declare {MonikerParam} bigint;\n";

    /* CheckPost has run: a 'sql' entry is the only entry, so the first one answers for the list.
     * Moniker - the writer writes one into a journal of the list at least (WriterColumn): the post
     * writes its row first and hands it on, a procedure's unpost finds it.
     */
    private (String Post, String UnPost, Boolean Moniker) Bodies(List<PostMetadata> post)
    {
        var sql = post[0].Sql;
        var moniker = post.SelectMany(p => p.Targets).Any(j => WriterColumn(j, _table).Type == ColumnType.Moniker);
        var postBody = sql != null
            ? Exec(sql.Post, moniker)
            : String.Join("\n\n", post.Select(p => p.IsLedger ? InsertIntoLedger(p) : InsertIntoJournal(p)));
        var unPostBody = sql?.UnPost != null
            ? Exec(sql.UnPost, moniker)
            : String.Join("\n", post.SelectMany(p => p.Targets).DistinctBy(j => j.SqlTableName)
                .Select(j => $"delete from {j.SqlTableName} where {DocumentFilter(j, _table, String.Empty)};"));
        return (moniker ? $"{MergeMoniker()}\n\n{postBody}" : postBody,
            moniker && sql?.UnPost != null ? $"{FindMoniker()}\n{unPostBody}" : unPostBody,
            moniker);
    }

    /* A code the endpoint does not declare is refused rather than posted as nothing: it is a document
     * whose operation was removed from 'operations' after it was saved, and an empty posting would
     * mark it Done with no movements.
     */
    private String Dispatch(IEnumerable<(String Id, String Body)> bodies)
    {
        var column = _table.AllColumns().First(c => c.IsOperation);
        var branches = String.Join("\nelse ", bodies.Select(b => $"""
            if @OperationId = {column.SqlLiteral(b.Id)}
            begin
            {b.Body}
            end
            """));
        /* Not a 'UI:' message, as SqlDbGenerator's autonum is not: a document of another endpoint is refused
         * earlier (RecordCheck), so what reaches 'else' is an operation with no body here - the metadata's
         * gap, nothing the user can fix. Its reader needs the address, which a dictionary key cannot carry.
         */
        return $"""
            declare @OperationId {column.SqlDataType()} = (select [{column.Name}] from {_table.SqlTableName} where [{Constants.FieldNames.Id}] = @Id);
            {branches}
            else
                throw 60000, N'The operation of the document is not one of {_endpoint.Path}', 0;
            """;
    }

    // both run inside the platform's transaction, after the Done flag has been claimed
    internal String Post { get; }
    internal String UnPost { get; }

    /* The ports, and all of them. Anything else a procedure needs it reads from the document it was
     * handed - a parameter added here is a fact the procedure would take without declaring it.
     * @Moniker is passed where the writer writes one (Bodies): the key of the rows it writes, which the
     * procedure could find only by the storage path - a literal in hand-written SQL.
     *
     * The name goes in as written: nothing validates it (see CLAUDE.md), and quoting it here would
     * add a second spelling rule for something the database already answers.
     */
    private static String Exec(String procedure, Boolean moniker) =>
        $"exec {procedure} @Id = @Id, @UserId = @UserId{(moniker ? $", {MonikerParam} = {MonikerParam}" : String.Empty)};";

    /* Who wrote a row, as the journal keys it. The writer whose table is the target of the journal's
     * Document column writes Document - a key of that table; any other writer writes Moniker - its row of
     * a2app.Monikers, one key over every table. By the table and not the address: documents sharing a
     * table share its keys. The one rule the post, the unpost and the dialog read; the column it needs
     * missing is refused at the writer's load (the constructor asks every journal).
     */
    internal static TableColumn WriterColumn(TableMetadata journal, TableMetadata writer)
    {
        var document = journal.AllColumns().FirstOrDefault(c => c.Type == ColumnType.Document);
        if (document != null && document.RefTableCheck.Storage.SqlTableName == writer.SqlTableName)
            return document;
        return journal.AllColumns().FirstOrDefault(c => c.Type == ColumnType.Moniker)
            ?? throw new InvalidOperationException(document == null
                ? $"{writer.Path} posts into {journal.Path}, which has no field of type 'document' or 'moniker' - nothing would say who wrote the rows"
                : $"{writer.Path} posts into {journal.Path}, and its table is not the target of [{document.Name}] ('{document.Target}') - a writer of a table of its own is keyed by a field of type 'moniker', which {journal.Path} does not declare");
    }

    // what the writer puts into a provenance key of the journal: its Id, its moniker, or nothing - the other one's
    private String? WriterValue(TableMetadata journal, TableColumn column) =>
        WriterColumn(journal, _table).Type != column.Type ? null
        : column.Type == ColumnType.Document ? $"d.[{Constants.FieldNames.Id}]"
        : MonikerParam;

    /* The storage, not the endpoint that posted: the endpoint is a behaviour-layer name that renames
     * freely, a storage path only through a migration. One function because the merge writes it, the
     * filter compares it and the delete of the writer finds its row by it.
     */
    internal static String ObjectType(TableMetadata writer) => $"N'{writer.Path}'";

    /* The writer's rows: by its Id, or by its moniker - found by (storage, Id), as the merge wrote it. A
     * writer that never posted has no moniker, and '= null' finds nothing, as it should.
     *
     * The prefix goes on EVERY term: '@map' selects from a bare table, the recordset from an
     * aliased one.
     */
    internal static String DocumentFilter(TableMetadata journal, TableMetadata writer, String prefix)
    {
        var column = WriterColumn(journal, writer);
        return column.Type == ColumnType.Document
            ? $"{prefix}[{column.Name}] = @Id"
            : $"{prefix}[{column.Name}] = (select m.[{Constants.FieldNames.Id}] from {TableMetadataDefaults.MonikersSqlTable} m where m.[ObjectType] = {ObjectType(writer)} and m.[ObjectId] = @Id)";
    }

    /* The writer's row of a2app.Monikers, before anything reads @Moniker. The address and the name are
     * written on every post - a writer renumbered or redated since shows as it is now; the Id stays, so the
     * rows of a repost are keyed as the old ones were. The unpost leaves the row: the delete of the writer
     * removes it (SqlBuilderDbRemove).
     */
    private String MergeMoniker() => $"""
        merge {TableMetadataDefaults.MonikersSqlTable} as t
        using (select [ObjectType] = {ObjectType(_table)}, [ObjectId] = d.[{Constants.FieldNames.Id}],
                [ObjectUrl] = N'{_endpoint.Path}/edit', [DisplayName] = {MonikerName()}
            from {_table.SqlTableName} d where d.[{Constants.FieldNames.Id}] = @Id) as s
        on t.[ObjectType] = s.[ObjectType] and t.[ObjectId] = s.[ObjectId]
        when matched then update set t.[ObjectUrl] = s.[ObjectUrl], t.[DisplayName] = s.[DisplayName]
        when not matched then insert ([ObjectType], [ObjectId], [ObjectUrl], [DisplayName])
            values (s.[ObjectType], s.[ObjectId], s.[ObjectUrl], s.[DisplayName]);
        {FindMoniker()}
        """;

    private String FindMoniker() =>
        $"select {MonikerParam} = [{Constants.FieldNames.Id}] from {TableMetadataDefaults.MonikersSqlTable} where [ObjectType] = {ObjectType(_table)} and [ObjectId] = @Id;";

    /* The name a link to the writer shows: '@[OpShort.<code>] @[NSign] <number> @[BySign] @[Date:<ISO>]',
     * localized where it is read - the date in the reader's culture (BaseLocalizer). The code is the operation
     * the writer carries, its endpoint's name without one; the number is its presentation, '@[NoNo]' when empty.
     */
    private String MonikerName()
    {
        var code = OperationColumn is { } op ? $"d.[{op.Name}]" : $"N'{_endpoint.Name}'";
        var number = String.IsNullOrEmpty(_table.Presentation) ? "null" : $"cast(d.[{_table.Presentation}] as nvarchar(255))";
        // the code spliced into the one spelling of the key: the SQL closes the literal around it
        return $"N'{MonikerKey($"' + {code} + N'")} @[NSign] ' + isnull({number}, N'@[NoNo]') + N' @[BySign] @[Date:' + convert(nchar(10), d.[{Constants.FieldNames.Date}], 23) + N']'";
    }

    // one spelling for both readers: the SQL above composes it from the column, MonikerKeys from the codes
    private static String MonikerKey(String code) => $"@[{MetadataExtensions.OperationShortPrefix}.{code}]";

    private TableColumn? OperationColumn => _table.AllColumns().FirstOrDefault(c => c.IsOperation);

    /* The company of a movement is the company of its document - one for the whole posting, both legs
     * of a ledger included: a debit in one company and a credit in another balance neither. So the
     * platform fills it, found by type like the provenance, and a block naming it is refused - two
     * spellings of one value could disagree. A journal with the column over a document without one has
     * nothing to fill it from; the other way round is a journal that does not split by company.
     */
    internal static String CompanyValue(TableMetadata document, TableMetadata journal, TableColumn column, String head, PostMetadata p)
    {
        static Boolean Names(PostLegMetadata? leg, String name) =>
            leg != null && (leg.Const.ContainsKey(name) || leg.Document.ContainsKey(name) || leg.Row.ContainsKey(name));
        if (p.Document.ContainsKey(column.Name) || p.Row.ContainsKey(column.Name)
            || Names(p.Dt, column.Name) || Names(p.Ct, column.Name))
            throw new InvalidOperationException(
                $"{head}: [{column.Name}] is the company, which the platform takes from the document - it is not written in 'post'");
        var source = document.AllColumns().FirstOrDefault(c => c.Type == ColumnType.Company)
            ?? throw new InvalidOperationException(
                $"{head}: {journal.Path} splits by company ([{column.Name}]), and {document.Path} declares no column of type 'company' to take it from");
        if (!DomainMatch(source, column))
            throw new InvalidOperationException(
                $"{head}: {DomainDiff("document", source, column)}");
        return $"d.[{source.Name}]";
    }

    // domain = semantic type (+ target for references); SQL storage type is not compared
    internal static Boolean DomainMatch(TableColumn source, TableColumn target) =>
        source.Type == target.Type && (!target.IsRef || source.Target == target.Target);

    // names the half that disagrees: 'does not match' alone sends the reader to two files
    private static String DomainDiff(String side, TableColumn source, TableColumn target) =>
        source.Type != target.Type
            ? $"{side}.[{source.Name}] is {source.Type}, journal.[{target.Name}] is {target.Type}"
            : $"{side}.[{source.Name}] targets '{source.Target}', journal.[{target.Name}] targets '{target.Target}'";

    /* No 'dir' writes 0 - neither in nor out, and indistinguishable from a declared value. Asked
     * of the JOURNAL: without the column both legs ride in the sign of the measure.
     */
    private void CheckDirection(PostMetadata p, TableMetadata journal)
    {
        if (p.Dir != PostDirection.None)
            return;
        if (!journal.AllColumns().Any(c => c.Type == ColumnType.Direction))
            return;
        throw new InvalidOperationException(
            $"Post {_endpoint.Path} -> {journal.Path}: the journal has a Direction column, so 'dir' is required ('in' or 'out')");
    }

    /* A row whose every measure is zero records nothing: a VAT leg of a receipt from a non-payer, a row
     * of no amount and no quantity. Not written - asked of the measures together, so a free good (sum 0,
     * quantity 10) still moves. A table of no measures at all is written as it is.
     */
    private static String NonZero(IReadOnlyList<String> measures, String keyword) =>
        measures.Count == 0 ? String.Empty : $" {keyword} ({String.Join(" or ", measures)})";

    // the journal's leg and the ledger's posting alike: what adds up is negated, the side is kept (CLAUDE.md, "Storno")
    private static String Signed(PostMetadata p, TableColumn col, String expr) =>
        p.Storno && col.IsAdditive ? $"-{expr}" : expr;

    // one collection and some of its kinds - naming two is not writable, see PostEachMetadata
    private (TableMetadata Table, String OnClause) FindDetailsTable(PostEachMetadata each)
    {
        var dt = _table.FindDetails(each.Details);
        dt.CheckKinds(each.Kinds);
        if (each.Kinds.Count == 0)
            return (dt, String.Empty);
        var kinds = String.Join(", ", each.Kinds.Select(k => $"N'{k}'"));
        return (dt, $" and r.[{dt.RowKindField}] in ({kinds})");
    }

    private IEnumerable<(String Source, String Target)> CreateMapping(PostMetadata p, TableMetadata? detailsTable)
    {
        var journal = p.TargetTableCheck;
        var headerColumns = _table.AllColumns().ToList();
        var rowColumns = detailsTable?.AllColumns().ToList();

        List<(String Source, String Target)> result = [];

        foreach (var col in journal.AllColumns())
        {
            var name = col.Name;

            // nobody writes it, so it is not mapped - and a mapping that names it is a target that cannot be
            if (col.HasSqlAs)
            {
                if (p.Document.ContainsKey(name) || p.Row.ContainsKey(name))
                    throw new InvalidOperationException(
                        $"Post {_endpoint.Path} -> {journal.Path}: [{name}] has 'sqlAs' - its value is the database's, nothing is posted into it");
                continue;
            }

            /* The baseline date, by NAME as the ledger takes it: an author's date column is of the
             * same type, and dispatching on it wrote the document's date into every one of them.
             */
            if (name == Constants.FieldNames.Date)
            {
                result.Add(($"d.[{Constants.FieldNames.Date}]", name));
                continue;
            }

            // who wrote the row is the platform's to say, by type; a block naming it is a second spelling free to disagree
            if (col.IsProvenance && (p.Document.ContainsKey(name) || p.Row.ContainsKey(name)))
                throw new InvalidOperationException(
                    $"Post {_endpoint.Path} -> {journal.Path}: [{name}] is {col.Type}, which the platform fills from the document - it is not written in 'post'");

            // baseline journal columns filled by the platform, found by type
            switch (col.Type)
            {
                case ColumnType.Id:                             // identity
                    continue;
                case ColumnType.Operation:                      // the document's own; a document without operations posts none
                    result.Add((headerColumns.FirstOrDefault(c => c.IsOperation) is { } op ? $"d.[{op.Name}]" : "null", name));
                    continue;
                case ColumnType.Direction:                      // leg sign from 'dir'; storno never flips it
                    result.Add((p.InOutInt.ToString(), name));
                    continue;
                case ColumnType.Document:
                case ColumnType.Moniker:                        // the writer's key; the other one stays empty
                    if (WriterValue(journal, col) is { } writer)
                        result.Add((writer, name));
                    continue;
                case ColumnType.Row:                            // detail-row provenance; null when header-only
                    result.Add((detailsTable != null ? $"r.[{Constants.FieldNames.Id}]" : "null", name));
                    continue;
                case ColumnType.Company:
                    result.Add((CompanyValue(_table, journal, col, $"Post {_endpoint.Path} -> {journal.Path}", p), name));
                    continue;
            }

            // 1. explicit overrides
            if (p.Document.TryGetValue(name, out var docField))
            {
                var src = headerColumns.FirstOrDefault(c => c.Name == docField)
                    ?? throw new InvalidOperationException(
                        $"Post {_endpoint.Path} -> {journal.Path}: document field '{docField}' for [{name}] not found in {_table.Path}");
                if (!DomainMatch(src, col))
                    throw new InvalidOperationException(
                        $"Post {_endpoint.Path} -> {journal.Path}: document field '{docField}' does not match journal column [{name}] ({DomainDiff("document", src, col)})");
                result.Add((Signed(p, col, $"d.[{docField}]"), name));
                continue;
            }
            if (p.Row.TryGetValue(name, out var rowField))
            {
                if (rowColumns == null)
                    throw new InvalidOperationException(
                        $"Post {_endpoint.Path} -> {journal.Path}: row mapping for [{name}] requires 'each'");
                var src = rowColumns.FirstOrDefault(c => c.Name == rowField)
                    ?? throw new InvalidOperationException(
                        $"Post {_endpoint.Path} -> {journal.Path}: row field '{rowField}' for [{name}] not found in the rows of {_table.Path}");
                if (!DomainMatch(src, col))
                    throw new InvalidOperationException(
                        $"Post {_endpoint.Path} -> {journal.Path}: row field '{rowField}' does not match journal column [{name}] ({DomainDiff("row", src, col)})");
                result.Add((Signed(p, col, $"r.[{rowField}]"), name));
                continue;
            }

            /* 2. auto-mapping by name + domain. The ROW wins: under 'each' the header's value is
             * the document total written onto every line. Refused as ambiguous before, and the
             * refusal was reachable only here - without 'each' there are no row columns to collide
             * with, so it asked the author to disambiguate in the one case that has an answer.
             */
            var inRow = rowColumns?.FirstOrDefault(c => c.Name == name);
            var inHeader = headerColumns.FirstOrDefault(c => c.Name == name);

            var (side, alias, taken) = inRow != null ? ("row", "r", inRow)
                : inHeader != null ? ("document", "d", inHeader)
                : throw new InvalidOperationException(
                    $"Post {_endpoint.Path} -> {journal.Path}: cannot resolve journal column [{name}] in {_table.Path} or its rows");

            // of the column actually taken, not of both: the one not chosen is not being written
            if (!DomainMatch(taken, col))
                throw new InvalidOperationException(
                    $"Post {_endpoint.Path} -> {journal.Path}: [{name}] exists in {(inRow != null ? $"the rows of {_table.Path}" : _table.Path)} but the domain differs ({DomainDiff(side, taken, col)}); map it explicitly in '{side}'");

            result.Add((Signed(p, col, $"{alias}.[{name}]"), name));
        }
        return result;
    }

    // the rows a posting iterates: none without 'each', one join with it
    private (TableMetadata? Table, String Join) EachJoin(PostMetadata p)
    {
        if (p.Each == null)
            return (null, String.Empty);
        var (dt, onClause) = FindDetailsTable(p.Each);
        return (dt, $"inner join {dt.SqlTableName} r on r.[{dt.MasterField}] = d.[{Constants.FieldNames.Id}]{onClause}");
    }

    private String InsertIntoJournal(PostMetadata p)
    {
        var journal = p.TargetTableCheck;
        CheckDirection(p, journal);

        var (detailsTable, join) = EachJoin(p);

        var map = CreateMapping(p, detailsTable).ToList();
        if (map.Count == 0)
            throw new InvalidOperationException($"Post {_endpoint.Path} -> {journal.Path}: mapping is empty");

        var columns = journal.AllColumns().ToDictionary(c => c.Name);
        var measures = map.Where(m => columns[m.Target].IsAdditive).Select(m => $"isnull({m.Source}, 0) <> 0").ToList();

        return $"""
            insert into {journal.SqlTableName} ({String.Join(", ", map.Select(m => $"[{m.Target}]"))})
            select {String.Join(", ", map.Select(m => m.Source))}
            from {_table.SqlTableName} d
            {join}
            where d.[{Constants.FieldNames.Id}] = @Id{NonZero(measures, "and")};
            """;
    }

    /* A posting into a ledger: one declaration, two rows. The CTE reads the document once and carries
     * both legs side by side - [Dt$X] and [Ct$X], '$' because the platform composes these names and an
     * author name cannot hold one. The insert selects it twice, the second time mirrored: Acc and
     * CorrAcc swap, the analytics of the other leg are taken, the sum is the same - so debit equals
     * credit by construction and nothing checks it. An empty leg writes no row: nothing is mirrored,
     * and whether the books add up is then a fact of the data (concepts/ledger). 'storno' signs the values
     * in the CTE, before the mirror reads them: both legs take one negated sum, and debit still equals credit.
     *
     * Nothing is mapped by name: a name does not know its leg and would fill both rows. The legs name
     * Acc, Currency and CurSum and the author's columns; the provenance is found by type, the rest of
     * the baseline is the platform's.
     *
     * CurSum is the leg's Sum in its Currency, and goes where Sum goes: it is read from where 'sum' is
     * (the row under 'each', the header otherwise) and summed when the leg collapses. Read from the
     * header under 'each', it would be repeated per row and summed N times.
     */
    private String InsertIntoLedger(PostMetadata p)
    {
        var ledger = p.TargetTableCheck;
        var head = $"Post {_endpoint.Path} -> {ledger.Path}";
        var (detailsTable, join) = EachJoin(p);
        var headerColumns = _table.AllColumns().ToList();
        var rowColumns = detailsTable?.AllColumns().ToList();

        TableColumn Source(String block, String field, String name)
        {
            var columns = block == "row"
                ? rowColumns ?? throw new InvalidOperationException($"{head}: 'row' for [{name}] requires 'each'")
                : headerColumns;
            return columns.FirstOrDefault(c => c.Name == field)
                ?? throw new InvalidOperationException(
                    $"{head}: {block} field '{field}' for [{name}] not found in {(block == "row" ? $"the rows of {_table.Path}" : _table.Path)}");
        }

        String Expr(String block, String field, TableColumn col)
        {
            if (block == "const")
            {
                try
                {
                    return col.SqlLiteral(field);
                }
                catch (InvalidOperationException ex)
                {
                    throw new InvalidOperationException($"{head}: const [{col.Name}] - {ex.Message}", ex);
                }
            }
            var src = Source(block, field, col.Name);
            if (!DomainMatch(src, col))
                throw new InvalidOperationException(
                    $"{head}: {block} field '{field}' does not match ledger column [{col.Name}] ({DomainDiff(block, src, col)})");
            return $"{(block == "row" ? "r" : "d")}.[{field}]";
        }

        // what a leg may name: its account, its currency and the author's own columns - not the provenance
        TableColumn LegColumn(String leg, String name)
        {
            var col = ledger.AllColumns().FirstOrDefault(c => c.Name == name)
                ?? throw new InvalidOperationException($"{head}: '{leg}' names [{name}], which is not a column of the ledger");
            if (col.HasSqlAs)
                throw new InvalidOperationException($"{head}: '{leg}' names [{name}], which has 'sqlAs' - nothing is posted into it");
            // the author's column, by instance: a record's Equals would walk RefTable, which the load writes late
            var legal = name is Constants.FieldNames.Acc or Constants.FieldNames.Currency or Constants.FieldNames.CurSum
                || ledger.Columns.Any(c => ReferenceEquals(c, col)) && !col.IsProvenance;
            return legal ? col
                : throw new InvalidOperationException($"{head}: '{leg}' names [{name}], which the platform fills");
        }

        var sumBlock = detailsTable != null ? "row" : "document";

        Dictionary<String, String> Leg(String leg, PostLegMetadata blocks)
        {
            var map = new Dictionary<String, String>();
            foreach (var (block, entries) in new[] { ("const", blocks.Const), ("document", blocks.Document), ("row", blocks.Row) })
                foreach (var (name, field) in entries)
                {
                    var col = LegColumn(leg, name);
                    if (name == Constants.FieldNames.CurSum && block != sumBlock)
                        throw new InvalidOperationException(
                            $"{head}: '{leg}' names [{name}] in '{block}' - it is the leg's sum in its currency, read from where 'sum' is: '{sumBlock}'");
                    if (!map.TryAdd(name, Signed(p, col, Expr(block, field, col))))
                        throw new InvalidOperationException($"{head}: '{leg}' names [{name}] in two blocks");
                }
            if (!blocks.IsEmpty && !map.ContainsKey(Constants.FieldNames.Acc))
                throw new InvalidOperationException($"{head}: '{leg}' declares no [{Constants.FieldNames.Acc}] - one account per leg, in any block");
            // a sum in an unknown currency; a currency without a sum is legal - the leg of a revaluation
            if (map.ContainsKey(Constants.FieldNames.CurSum) && !map.ContainsKey(Constants.FieldNames.Currency))
                throw new InvalidOperationException(
                    $"{head}: '{leg}' names [{Constants.FieldNames.CurSum}] and no [{Constants.FieldNames.Currency}] - a sum in a currency nobody named");
            return map;
        }

        // before the legs: a leg naming the company is told why, not only that the platform fills it
        var company = ledger.Columns.FirstOrDefault(c => c.Type == ColumnType.Company) is { } companyColumn
            ? (companyColumn.Name, CompanyValue(_table, ledger, companyColumn, head, p))
            : default((String Name, String Source)?);

        var dt = Leg("dt", p.Dt!);
        var ct = Leg("ct", p.Ct!);

        // the sum is of the rows under 'each', of the header otherwise - one per posting either way
        var sumCol = ledger.AllColumns().First(c => c.Name == Constants.FieldNames.Sum);
        var sum = Signed(p, sumCol, Expr(sumBlock, p.Sum!, sumCol));

        // one value for both legs: the date, the company and the document's provenance
        List<(String Target, String Source)> common = [(Constants.FieldNames.Date, $"d.[{Constants.FieldNames.Date}]")];
        if (company is var (companyName, companySource))
            common.Add((companyName, companySource));
        foreach (var col in ledger.Columns)
        {
            String? source = col.Type switch
            {
                ColumnType.Document or ColumnType.Moniker => WriterValue(ledger, col),
                // a document without operations posts none
                ColumnType.Operation => headerColumns.FirstOrDefault(c => c.IsOperation) is { } op ? $"d.[{op.Name}]" : "null",
                _ => null
            };
            if (source != null)
                common.Add((col.Name, source));
        }

        /* The row is the provenance of a LEG, not of the posting: a leg that takes nothing from the row
         * but its sums is the header's, carries no row and collapses - its rows differ in nothing but
         * the sums, so they group into one. A leg that reads the row stays one per row. Everything a
         * collapsed leg holds besides Sum and CurSum is a constant or a header value, so grouping by it
         * is exact; the sum of both legs is still read from the same rows, and debit equals credit as before.
         */
        var rowColumn = ledger.Columns.FirstOrDefault(c => c.Type == ColumnType.Row);
        Boolean ReadsRow(PostLegMetadata leg) => detailsTable != null && leg.Row.Keys.Any(k => k != Constants.FieldNames.CurSum);
        static Boolean Summed(TableColumn col) => col.Name == Constants.FieldNames.CurSum;

        /* The columns either leg names besides Acc - Currency, CurSum and the author's - in the ledger's
         * order. The other leg has nothing for the column and writes its empty: null for an analytic,
         * the zero for a measure - a Qty is NOT NULL and would refuse null (TableColumn.HasZero).
         */
        var analytics = ledger.AllColumns()
            .Where(c => c.Name != Constants.FieldNames.Acc && (dt.ContainsKey(c.Name) || ct.ContainsKey(c.Name))).ToList();

        String Both(TableColumn col) =>
            $"[Dt${col.Name}] = {dt.GetValueOrDefault(col.Name, col.EmptyLiteral())}, [Ct${col.Name}] = {ct.GetValueOrDefault(col.Name, col.EmptyLiteral())}";

        var cte = common.Select(c => $"[{c.Target}] = {c.Source}")
            .Concat(rowColumn != null && detailsTable != null ? [$"[{rowColumn.Name}] = r.[{Constants.FieldNames.Id}]"] : [])
            .Append($"[{Constants.FieldNames.Sum}] = {sum}")
            .Append(Both(ledger.AllColumns().First(c => c.Name == Constants.FieldNames.Acc)))
            .Concat(analytics.Select(Both));

        var targets = common.Select(c => c.Target)
            .Concat(rowColumn != null ? [rowColumn.Name] : [])
            .Concat([Constants.FieldNames.InOut, Constants.FieldNames.Acc, Constants.FieldNames.CorrAcc, Constants.FieldNames.Sum])
            .Concat(analytics.Select(c => c.Name));

        // one leg: every column but the sums is the key it collapses by
        String Select(String inOut, String self, String other, PostLegMetadata leg)
        {
            var keys = common.Select(c => $"[{c.Target}]")
                .Concat(rowColumn != null && ReadsRow(leg) ? [$"[{rowColumn.Name}]"] : [])
                .Concat([$"[{self}${Constants.FieldNames.Acc}]", $"[{other}${Constants.FieldNames.Acc}]"])
                .Concat(analytics.Where(c => !Summed(c)).Select(c => $"[{self}${c.Name}]"))
                .ToList();
            var row = rowColumn == null ? [] : ReadsRow(leg) ? new[] { $"[{rowColumn.Name}]" } : ["null"];
            var fields = common.Select(c => $"[{c.Target}]")
                .Concat(row)
                .Concat([inOut, $"[{self}${Constants.FieldNames.Acc}]", $"[{other}${Constants.FieldNames.Acc}]", $"sum([{Constants.FieldNames.Sum}])"])
                .Concat(analytics.Select(c => Summed(c) ? $"sum([{self}${c.Name}])" : $"[{self}${c.Name}]"));
            String[] measures = [$"isnull(sum([{Constants.FieldNames.Sum}]), 0) <> 0",
                .. analytics.Where(c => c.IsAdditive).Select(c => Summed(c) ? $"isnull(sum([{self}${c.Name}]), 0) <> 0" : $"isnull([{self}${c.Name}], 0) <> 0")];
            return $"select {String.Join(", ", fields)} from P group by {String.Join(", ", keys)}{NonZero(measures, "having")}";
        }

        var selects = new[] { (InOut: "1", Self: "Dt", Other: "Ct", Leg: p.Dt!), (InOut: "-1", Self: "Ct", Other: "Dt", Leg: p.Ct!) }
            .Where(l => !l.Leg.IsEmpty)
            .Select(l => Select(l.InOut, l.Self, l.Other, l.Leg));

        return $"""
            with P as (
                select {String.Join(",\n        ", cte)}
                from {_table.SqlTableName} d
                {join}
                where d.[{Constants.FieldNames.Id}] = @Id
            )
            insert into {ledger.SqlTableName} ({String.Join(", ", targets.Select(t => $"[{t}]"))})
            {String.Join("\nunion all\n", selects)};
            """;
    }
}
