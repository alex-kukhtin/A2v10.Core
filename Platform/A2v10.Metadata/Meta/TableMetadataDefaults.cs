// Copyright © 2025-2026 Oleksandr Kukhtin. All rights reserved.

using System;

namespace A2v10.Metadata;

internal static class TableMetadataDefaults
{
    /* doc.[Operations] - the same table the report grouping left-joins to, and the shape behind
     * the /operation endpoint. Defaults are applied here because nothing else applies them any
     * more: the table used to reach SetDefaults through BuildStorage, and a system endpoint never
     * goes that way. 'Path' and 'Label' are what that call leaves behind, and both are read later.
     */
    // the stem of the registry's names, read without building the table (MetadataExtensions.OperationLabel)
    public const String OperationModel = "Operation";

    public static TableMetadata OperationsTable()
    {
        var table = new TableMetadata()
        {
            Schema = Constants.SchemaNames.Document,
            Model = OperationModel,
            Table = "Operations"
        };
        table.SetDefaults(TableKind.Operation, Constants.SchemaNames.Operation, String.Empty);
        return table;
    }

    /* The logins, the shape behind /user: a2security.Users, so the foreign key and the seed name the
     * table by the general rule. Not ours to widen and not deployed - nothing walks a target into the
     * deploy. Read through a view of our own (RefSourceName), every row of it: blocked, dismissed and
     * the system user 0 too, or last year's document opens with an empty reference and a stamp draws
     * nothing. Whom one may pick now is the browse's filter.
     */
    public const String UsersRefSourceName = "a2meta.[Users$Ref]";

    public static TableMetadata UsersTable()
    {
        var table = new TableMetadata()
        {
            Schema = "a2security",
            Model = "User",
            Table = "Users"
        };
        table.SetDefaults(TableKind.User, Constants.SchemaNames.User, String.Empty);
        return table;
    }

    /* The writers of journal rows that are not the target of a Document column: a2app.Monikers, a row per
     * (ObjectType, ObjectId) - the writer's storage path and record - written by the post (PostStatements).
     * Deployed by the platform script, so the foreign key names the table by the general rule; a reference
     * reads the table itself. No address of its own: nothing picks a moniker (MonikersTarget).
     */
    public const String MonikersSqlTable = "a2app.Monikers";
    // where the writer opens and the Id of its record - the moniker's own Id is a key of a2app and opens nothing
    public const String MonikerObjectUrl = "ObjectUrl";
    public const String MonikerObjectId = "ObjectId";
    // what a reference to a moniker carries beyond its key and name: the link (ControlsXaml.MonikerHyperlink)
    public static readonly String[] MonikerLinkMembers = [MonikerObjectUrl, MonikerObjectId];

    public static TableMetadata MonikersTable()
    {
        var table = new TableMetadata()
        {
            Schema = "a2app",
            Model = "Moniker",
            Table = "Monikers"
        };
        table.SetDefaults(TableKind.Moniker, "moniker", String.Empty);
        return table;
    }

    /* The three names of the numbering registry, in one place: SetDefaults gives them to the file,
     * the deploy writes the procedure with them and the save writes the call. Two files apart, so a
     * literal in each is a drift waiting for a rename.
     */
    public const String AutonumModel = "Autonum";
    public const String AutonumTable = "Autonums";

    // the profile: one table, read by every 'source: profile' and written by the profile page
    public const String ProfileModel = "Profile";
    public const String ProfileTable = "Profile";
    public static String ProfileSqlTable => $"{Constants.SchemaNames.Profile.ToSqlSchema()}.[{ProfileTable}]";

    public static String AutonumProcedureName() =>
        $"{Constants.SchemaNames.Document.ToSqlSchema()}.[{AutonumModel}.NextValue]";

    /* The counters of that registry - one row per numbering and period. Parameterized like the tag
     * entries and for the same reason: it is built for DDL and never resolved as an endpoint,
     * because nothing addresses a counter.
     */
    public static TableMetadata CreateAutonumValuesTable(TableMetadata table)
    {
        var values = new TableMetadata()
        {
            Kind = TableKind.AutonumValues,
            Schema = table.Schema,
            Model = $"{table.Model}Value",
            Table = $"{table.Model}$Values",
            /* The key that matters here, since the primary key is on the surrogate Id. It is what
             * makes 'merge with (holdlock)' in the issuing procedure lock one key instead of a
             * range, and what turns a counter split by a race into a failed insert.
             */
            Indexes = [new TableIndex(true, [
                Constants.FieldNames.Autonum, Constants.FieldNames.Company, Constants.FieldNames.Year,
                Constants.FieldNames.Quart, Constants.FieldNames.Month])]
        };
        // never reaches SetDefaults, so the baseline is built here
        values.Construct();
        return values;
    }

    /* Not a registry entry either, and for a different reason than the tag entries below: /tag is
     * served by TagEndpointMetadata, which never builds a storage, so nothing would ever ask the
     * registry for it. The table itself is alive - the deploy and SqlBuilderTags take it directly.
     */
    public static TableMetadata TagsTable()
    {
        var table = new TableMetadata()
        {
            Schema = Constants.SchemaNames.Catalog,
            Model = "Tag",
            Table = "$Tags"
        };
        // same call its sibling makes: nothing reads Path or Label here yet, and two factories
        // differing without a reason is how the next reader learns the wrong rule
        table.SetDefaults(TableKind.Tags, Constants.SchemaNames.Tag, String.Empty);
        return table;
    }

    /* The tags catalog as the generated SQL names it, and the type its rows arrive under. Read off
     * the table itself - built once for every tagged query that asks - so the spelling is
     * SqlTableName's and cannot drift from it.
     */
    private static readonly Lazy<TableMetadata> _tags = new(TagsTable);
    public static String TagsTableName() => _tags.Value.SqlTableName;
    public static String TagsTypeName() => _tags.Value.TypeName;

    /* The tag entries table by the owner's MODEL alone, for the one caller that has the name and
     * not the table - the tags dialog, which is handed 'For' and nothing else. It can be built
     * from the model because the schema is not the owner's: see CreateTagEntriesTable.
     */
    public static String TagEntriesTableName(String forModel) =>
        $"{Constants.SchemaNames.Catalog.ToSqlSchema()}.[{forModel}$TagEntries]";

    /* Not a registry entry: there is one of these per tagged table, so it is parameterized and
     * has no address of its own.
     *
     * The schema is CATALOG and not the master's, whoever the master is - tag entries of a document
     * still land in 'cat'. Every reader has to take the name from here for that reason; spelling
     * it as '{master.SqlSchema}.[{Model}$TagEntries]' is right for a catalog by accident and wrong
     * for everyone else.
     */
    public static TableMetadata CreateTagEntriesTable(TableMetadata table)
    {
        var entries = new TableMetadata()
        {
            Kind = TableKind.TagEntries,
            Schema = Constants.SchemaNames.Catalog,
            Model = $"{table.Model}TagEntry",
            Table = $"{table.Model}$TagEntries",
            // the same rule a details row follows: the link back is named for what it points at
            MasterField = table.Model
        };
        // never reaches SetDefaults, so the baseline is built here
        entries.Construct();
        return entries;
    }

    /* The folders of one catalog - a place of its elements, not a value: a reference to the catalog
     * cannot land on a folder, which is what a table of their own buys over a flag in the catalog.
     * Not a registry entry and no address: every gesture on a folder is an action of the owner, so
     * the table is built for DDL and the owner's column points at it directly, as the tag entries do.
     * The schema is the owner's - the trait is a catalog's.
     */
    public static TableMetadata CreateFoldersTable(TableMetadata table)
    {
        var folders = new TableMetadata();
        folders.SetFolderDefaults(table);
        return folders;
    }
}
