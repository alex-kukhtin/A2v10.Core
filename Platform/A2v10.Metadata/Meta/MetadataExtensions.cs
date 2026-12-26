// Copyright © 2025-2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

using A2v10.Infrastructure;
using A2v10.Services;

namespace A2v10.Metadata;

internal static class TableColumnPredicates
{
    // what the record shows of itself
    static Boolean IsShownColumn(TableColumn col)
        => col.Type != ColumnType.RowVersion && col.Type != ColumnType.Void && col.Type != ColumnType.IsSystem
            && !col.IsStamp;
    // a list has no place for a picture: an Image rides with the card alone (SqlBuilderPlain.BlobMap)
    internal static Boolean IsIndexColumn(TableColumn col)
        => IsShownColumn(col) && col.Type != ColumnType.Image;
    // what the record shows, less the two the card does not edit: the key, and the posting flag the buttons drive
    internal static Boolean IsEditColumn(TableColumn col)
        => IsShownColumn(col) && col.Type != ColumnType.Id && col.Type != ColumnType.Done;
    /* What the client sends: the table type and the DataTable filling it are built from this one
     * answer, since their column order must match. A stamp is written by the statement itself, a
     * computed column by nobody.
     */
    internal static Boolean IsSentColumn(TableColumn col)
        => !col.IsStamp && !col.HasSqlAs;
}

internal static class ColumnTypePredicates
{
    /* A number: aligned right, a number column, ordered before the rest of a row. Asked as one word
     * so a new domain cannot land in some of these sites and miss the others.
     */
    internal static Boolean IsNumber(this ColumnType column) =>
        column.IsCurrency() || column is ColumnType.Qty or ColumnType.Percent or ColumnType.Factor
            or ColumnType.Integer or ColumnType.Decimal or ColumnType.Float;

    /* The fork inside numbers: money shows at least two decimals, any other number as many as it
     * has. A price is money and a quantity is not - what adds up is another question (IsAdditive).
     */
    internal static Boolean IsCurrency(this ColumnType column) =>
        column is ColumnType.Amount or ColumnType.Price or ColumnType.Money;
}

// an owner column of the target, and the field that holds its value - Level steps out of the scope of the reference
internal record OwnerLink(TableColumn Owner, TableColumn Field, Int32 Level);

internal static class MetadataExtensions
{
    /* The folders the platform reads a metadata.json from, and the kind of table each one's file
     * declares - null for 'report', which reads another endpoint's shape. Data and not a switch, so
     * the check and a message listing what it accepts are one source: two spellings of this once
     * drifted on 'report'. 'tag' and 'operation' are absent - served in code, no file to read.
     */
    internal static readonly IReadOnlyDictionary<String, TableKind?> FolderKinds = new Dictionary<String, TableKind?>()
    {
        [Constants.SchemaNames.Catalog] = TableKind.Catalog,
        [Constants.SchemaNames.Document] = TableKind.Document,
        [Constants.SchemaNames.Journal] = TableKind.Journal,
        [Constants.SchemaNames.Ledger] = TableKind.Ledger,
        [Constants.SchemaNames.Enum] = TableKind.Enum,
        [Constants.SchemaNames.State] = TableKind.State,
        [Constants.SchemaNames.AccPlan] = TableKind.AccPlan,
        [Constants.SchemaNames.Autonum] = TableKind.Autonum,
        [Constants.SchemaNames.Profile] = TableKind.Profile,
        [Constants.SchemaNames.Report] = null
    };

    internal static TableKind? ToTableKind(this String folder) => FolderKinds.GetValueOrDefault(folder);

    internal static Boolean IsFolderKind(this String folder) => FolderKinds.ContainsKey(folder);

    internal static String ToSqlSchema(this String folder)
    {
        return folder switch
        {
            Constants.SchemaNames.Catalog => "cat",
            Constants.SchemaNames.Document => "doc",
            Constants.SchemaNames.Journal => "jrn",
            Constants.SchemaNames.Report => "rep",
            Constants.SchemaNames.Enum => "enm",
            /* Not shortened, and that is the rule rather than an exception: the names above
             * abbreviate long words, and 'state' is already short - 'sta' would cost the reader of
             * generated SQL a decoding and buy nothing. Written out all the same: a folder falling
             * through to '_' is indistinguishable from a schema name an author wrote in the file,
             * so only a line here says this was decided.
             */
            Constants.SchemaNames.State => "state",
            Constants.SchemaNames.AccPlan => "acc",
            Constants.SchemaNames.Ledger => "led",
            Constants.SchemaNames.Profile => "usr",
            _ => folder
        };
    }

    /* The address is the endpoint's, not the table's: several endpoints share one table. The one
     * place the url of an action is composed; 'query' is what follows '?', as the print page is
     * asked for its blank ('Form=…').
     */
    public static IPlatformUrl PlatformUrl(this NormalEndpointMetadata endpoint, String action, String? query = null)
    {
        var kind = action == "index" || action == "edit" && endpoint.EditIsPage ? "_page" : "_dialog";
        var url = $"{kind}{endpoint.Path}/{action}/".ToLowerInvariant();
        return new PlatformUrl(query == null ? url : $"{url}?{query}");
    }

    internal static IEnumerable<TableColumn> AllColumns(this TableMetadata table, Func<TableColumn, Boolean>? predicate = null) =>
        table.DefaultColumns.Concat(table.Columns).Where(predicate ?? (_ => true));

    /* Everything about a table that the seed cannot say in columns, as one fingerprint. The deploy
     * hash is taken from the seed - so what is not in the seed cannot start a deployment, and a
     * declaration that changed would silently never reach the database. A hash and not the content
     * itself: the seed answers 'has this changed', and the content is deployed by the script that
     * owns it.
     *
     * Its filler is Rows - whatever a file declared with the table, whichever grammar wrote it. A
     * table holding none has none, and no kind is asked for them - what a table declares is what it
     * has. A row that does not name a column and one naming it null are different rows to the merge,
     * so the text tells them apart.
     *
     * One filler is not rows, and it is asked of the kind: a document table carries the members of its reference view
     * (Constants.FieldNames.RefViewMembers). The view is generated, not declared, so its text is
     * invisible to the seed (CLAUDE.md, "Seed": the seed-blind class); the list is the part that changes. On the document and
     * not on the operations registry: a document with its own table has a view and no operations,
     * and an application of only such documents deploys no registry at all.
     */
    internal static String? Xtra(this TableMetadata table)
    {
        static String Line(SeedRow row) =>
            $"{row.Id}|{String.Join('|', row.Values.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => kv.Value == null ? $"{kv.Key}~" : $"{kv.Key}={kv.Value}"))}";

        var lines = table.Rows.Select(Line)
            .Concat(table.IsDocument ? [String.Join('|', Constants.FieldNames.RefViewMembers)] : [])
            .ToList();
        if (lines.Count == 0)
            return null;
        var text = String.Join('\n', lines);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }

    /* The names the transactions dialog calls one journal by - its array, its row type, the value
     * its tab switches on and the key its caption is localized under. All four are the journal's
     * own NAME, and they are one function because a drift between them is a tab that matches no
     * case.
     *
     * The name is the folder the journal is declared in - the second segment of its address, which
     * is what the platform's grammar calls a thing and what TableMetadata.SetDefaults itself
     * PascalCases into the default Model. Neither of the two stored spellings answers this:
     * 'Model' is a shape and several journals may share one ('Transaction' would name two different
     * arrays, of two different column sets, in one model); 'Table' is where the rows are stored,
     * which renames only through a migration and reads as 'jrn.StockJournal', not as the journal.
     *
     * Unique because a folder is: PostJournals is distinct by table, and one schema has one 'stock'.
     */
    /* The words the user calls a thing by, as the screens show them - and domain_info hands the model
     * the same words, so a key spelled once cannot name one thing on the screen and another to the
     * model. A document's operation by its code ('waybillin', 'receipt.supplier'): the page header,
     * the create and the basis menus. A record by the model: the title of a catalog's dialog.
     */
    internal static String OperationLabel(String code) => $"@[{TableMetadataDefaults.OperationModel}.{code}]";
    /* The short word of the same code, for the name a moniker carries ('ПН' beside 'Прибуткова накладна'):
     * a key of its own and no fallback, so a missing one shows as itself and is seen. Composed in SQL by
     * the post (PostStatements.MonikerName), which is why this is a prefix and not a key.
     */
    internal const String OperationShortPrefix = "OpShort";
    // the list of a document: the pair of OperationLabel, the many beside the one
    internal static String DocumentsLabel(String document) => $"@[Documents.{document}]";
    internal static String RecordLabel(this TableMetadata table) => $"@[{table.Model}]";
    // a report by its folder: the page, the sheet's title, the exported file. 'Reports.' - 'Report.' holds the platform's own keys (Report.Run)
    internal static String ReportLabel(String report) => $"@[Reports.{report}]";

    internal static String TransName(this TableMetadata journal) =>
        journal.Path.Split('/')[^1].KebabToPascal();
    internal static String TransTypeName(this TableMetadata journal) => $"T{journal.TransName()}";

    internal static IEnumerable<RefDescriptor> AllRefs(this IEnumerable<TableColumn> columns) =>
        columns.Where(c => c.IsRef).Select((c, ix) => new RefDescriptor(ix + 1, c, (c.RefTable
            ?? throw new InvalidOperationException($"RefTable for {c.Name} is null")).Storage));

    /* Whose candidates a reference picks among: every owner column of its target - Owner, and
     * Company, the same behaviour with a fixed target - paired with the field HERE that holds that
     * owner. The one answer for the three readers: the picker's query (XamlBuilder, ScriptBuilder),
     * the fetch it types into (SqlBuilder.FetchAsync) and the check on save (SqlBuilder.OwnerCheck).
     *
     * Found where the reference sits, then outwards - the row it is inside of, the header
     * (TableMetadata.ScopesAt): a contract in a row is picked by the agent of the document. The nearest
     * scope with such a field ends the search, an empty field too. Company by TYPE, as everywhere - a
     * second reference to the company catalog is not the company of the record. Owner by TARGET, compared
     * as the table and not the address, so a reference to a second address over the same catalog still
     * holds the owner.
     * No field is no filter; two are a guess, and refused.
     *
     * Unless the rule 'owner' of the scope names the field (declared, the bake's OwnerDescriptor): it
     * holds the owner column of its own target, and the guess is not made. Named for a reference whose
     * target has no owner it could hold, the rule says nothing true and is refused. Company is never
     * named - found by type, it is never a guess.
     *
     * Asked where the SQL and the screen are written, not in the bake: the owner columns are the
     * far half of the reference, linked after publication.
     */
    internal static IReadOnlyList<OwnerLink> OwnerLinks(this TableColumn reference, IReadOnlyList<TableMetadata> scopes,
        IReadOnlyDictionary<String, OwnerDescriptor> declared)
    {
        if (!reference.IsRef || reference.RefTable is not { } target)
            return [];
        var named = declared.GetValueOrDefault(reference.Name);
        Boolean holds(TableColumn owner) => named != null && owner.Type == ColumnType.Owner
            && ReferenceEquals(named.Field.RefTable?.Storage, owner.RefTableCheck.Storage);
        // before the search: a rule that holds nothing is the author's error, not the guess it was written to end
        if (named != null && !target.Storage.OwnerColumns().Any(holds))
            throw new InvalidOperationException(
                $"{scopes[0].SqlTableName}: owner: '{reference.Name}' -> '{named.Field.Name}', and no owner of the records [{reference.Name}] picks among is of the target of [{named.Field.Name}]");
        List<OwnerLink> links = [];
        foreach (var owner in target.Storage.OwnerColumns())
        {
            for (var level = 0; level < scopes.Count; level++)
            {
                // a named field is a column of one of these scopes: the bake found it there (DeclarationBake.BuildOwners)
                var field = holds(owner)
                    ? scopes[level].AllColumns().FirstOrDefault(c => ReferenceEquals(c, named!.Field))
                    : OwnerField(reference, owner, scopes[level]);
                if (field == null)
                    continue;
                links.Add(new OwnerLink(owner, field, level));
                break;
            }
        }
        return links;
    }

    /* The columns that make a record subordinate, so that the owner filters who picks it: Owner, and
     * Company - an owner with a fixed target. A catalog only: a document is subordinate to nothing, and
     * its Company is the enterprise of its books (the counter, '{p}', the posting), no owner. Owner on
     * any other kind is refused at load (DatabaseMetadataProvider.CheckOwnerColumn).
     */
    internal static IEnumerable<TableColumn> OwnerColumns(this TableMetadata table) =>
        table.Kind == TableKind.Catalog ? table.AllColumns(c => c.Type is ColumnType.Owner or ColumnType.Company) : [];

    static TableColumn? OwnerField(TableColumn reference, TableColumn owner, TableMetadata table)
    {
        var found = table.AllColumns(c => !ReferenceEquals(c, reference) && (owner.Type == ColumnType.Company
            ? c.Type == ColumnType.Company
            : c.IsRef && ReferenceEquals(c.RefTable?.Storage, owner.RefTableCheck.Storage))).ToList();
        return found.Count <= 1 ? found.FirstOrDefault() : throw new InvalidOperationException(
            $"{table.SqlTableName}: [{reference.Name}] picks among records owned by [{owner.Name}], and {String.Join(", ", found.Select(c => $"[{c.Name}]"))} could hold it - which one is a guess. Name it in the rules of the scope of [{reference.Name}]: \"owner\": {{ \"{reference.Name}\": \"{found[0].Name}\" }}");
    }

    // the picker's query: a property of the record, '$' so it never travels back on save
    internal static String OwnersName(this TableColumn reference) => $"${reference.Name}Owners";

    /* What a NEW record of this endpoint starts on, with every far half resolved: what the file
     * declared (its initialValues and its fixed fields, already merged by the bake), the operation
     * an endpoint over a shared document storage IS, and the initial state of every state column.
     *
     * Not folded into the bake, and the line is the one the inherit rules are already cut along:
     * the bake runs before the reference graph is linked, and the last two are the FAR half - a
     * code the SET declares, a row of a registry. Asked here instead, where the SQL is written and
     * the graph is complete.
     *
     * One answer for the two readers that need it - the defaults recordset, which sends the values,
     * and the map, which resolves the references among them into objects. They were two lists kept
     * equal by hand, and the operation appeared in both under two different spellings; a third
     * source would have made it six places.
     */
    internal static IReadOnlyDictionary<String, InitialMetadata> AllInitials(this NormalEndpointMetadata endpoint)
    {
        var initials = new Dictionary<String, InitialMetadata>(endpoint.Declaration.Initials);

        /* The column is found BY TYPE. The name was spelled 'Operation' literally in both readers,
         * so a document that called the column anything else got a map insert into a column that is
         * not there and a default for a property the model does not carry.
         *
         * One implicit operation is a literal like any other. A list is chosen by the url that
         * opens the new document ('?Op=', by the name the file uses) and falls back to the first -
         * the query value is turned into the code by StartOperation, where it is read.
         */
        var operations = endpoint.DocumentOperations();
        if (operations.Count > 0)
        {
            var column = endpoint.Storage.AllColumns().First(c => c.IsOperation);
            initials[column.Name] = endpoint.Declaration.OperationDeclarations.Count > 0
                ? new InitialMetadata(InitialSource.Query, Constants.FieldNames.OperationQuery)
                : new InitialMetadata(InitialSource.Literal, operations[0]);
        }

        // the set says where its cycle begins; the endpoint may not say it again (DeclarationBake)
        foreach (var column in endpoint.Storage.AllColumns(c => c.Type == ColumnType.State))
        {
            var set = column.RefTableCheck.Storage;
            var initial = set.Values.FirstOrDefault(v => !v.Void && v.Role == StateRole.Initial)
                ?? throw new InvalidOperationException(
                    $"{set.Path}: no living state has the role '{StateRole.Initial}'");
            initials[column.Name] = new InitialMetadata(InitialSource.Literal, initial.Id);
        }

        // the folder the list has selected: the url that opens creation carries it (XamlBuilder.ButtonCreate)
        if (endpoint.Storage.HasFolders)
            initials.TryAdd(Constants.FieldNames.Folder,
                new InitialMetadata(InitialSource.Query, Constants.FieldNames.Folder));
        return initials;
    }

    /* The codes of this document's operations, as the registry and every row carry them. A document
     * listing 'operations' has one per name, '<document>.<name>'. A document over a storage declared
     * elsewhere that lists none is ONE operation, implicit, and its code is the endpoint name - not a
     * slice of a path. Anything else has none: the storage itself (/document, an empty name) is every
     * document, and answering '' for it filtered its list down to nothing.
     */
    internal static IReadOnlyList<String> DocumentOperations(this NormalEndpointMetadata endpoint) =>
        endpoint.Declaration.OperationDeclarations.Count > 0
            ? [.. endpoint.Declaration.OperationDeclarations.Select(o => o.Id)]
            : !endpoint.Declaration.HasOwnShape && endpoint.Storage.IsDocument && endpoint.Storage.Columns.Any(c => c.IsOperation)
                ? [endpoint.Name]
                : [];

    /* The code a new document starts on, from the name '?Op=' carries: that operation, or the first
     * when none is named. A name that is not one of this document's is refused rather than left
     * empty, as an unparsable query value would be: an address naming another document's operation
     * is a link that is wrong, and an empty operation is a document nothing can post. A document
     * listing none refuses any name for the same reason - the address names a choice the document
     * does not offer - and answers null, since its code is not the url's to give.
     */
    internal static String? StartOperation(this NormalEndpointMetadata endpoint, String? name)
    {
        var operations = endpoint.Declaration.OperationDeclarations;
        if (operations.Count == 0)
            return String.IsNullOrEmpty(name) ? null : throw new InvalidOperationException(
                $"{endpoint.Path}: '?{Constants.FieldNames.OperationQuery}={name}' names an operation, and this document lists none. Drop the parameter.");
        if (String.IsNullOrEmpty(name))
            return operations[0].Id;
        return operations.FirstOrDefault(o => o.Name == name)?.Id
            ?? throw new InvalidOperationException(
                $"{endpoint.Path}: '?{Constants.FieldNames.OperationQuery}={name}' is not an operation of this document. Its operations: {String.Join(", ", operations.Select(o => o.Name))}");
    }
}
