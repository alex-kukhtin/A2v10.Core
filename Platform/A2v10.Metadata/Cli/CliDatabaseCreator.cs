// Copyright © 2025 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Linq;
using System.Collections.Generic;
using System.Data;

namespace A2v10.Metadata.Cli;

public class CliDatabaseCreator()
{
    public const String SQL_DIVIDER = "------------------------------------------------";
    private static readonly String NL = Environment.NewLine;
    private static readonly String INDENT = "       ";
    internal String CreateTable(TableMetadata table, AppPlatformId platformId)
    {
        // a sequence cannot yield a GUID: on that base the key comes from newsequentialid() instead
        var isGuid = platformId.ClrType == typeof(Guid);
        // the sequence is the default of an Id column and nothing else: a code key (enum, accplan) has none
        var needSequence = !isGuid && table.AllColumns().Any(c => c.Type == ColumnType.Id);

        String createField(TableColumn column)
        {
            const String NOT_NULL = " not null";

            if (column.HasSqlAs)
                return $"[{column.Name}] {column.SqlAsDefinition()}";

            var constraint = String.Empty;
            if (column.Type == ColumnType.Id)
                constraint = $"{NL}{INDENT}constraint DF_{table.Table}_{column.Name} default({(isGuid ? "newsequentialid()" : $"next value for {table.SqlSequenceName}")})";
            else if (column.DeployDefault() is String dflt)
                constraint = $"{NL}{INDENT}constraint DF_{table.Table}_{column.Name} default({dflt})";

            // nullability comes from DeployNullable - the same source the seed uses
            var nullable = column.DeployNullable() ? null : NOT_NULL;
            return $"[{column.Name}] {column.SqlDataType()}{nullable}{constraint}";
        }

        String createSequence()
        {
            if (!needSequence)
                return String.Empty;
            return $"""
            if not exists(select * from INFORMATION_SCHEMA.SEQUENCES where SEQUENCE_SCHEMA = N'{table.SqlSchema}' and SEQUENCE_NAME = N'SQ_{table.Table}')
            	create sequence {table.SqlSequenceName} as {platformId.SqlTypeName} start with 1000 increment by 1;
            """;
        }

        var fields = table.AllColumns().Select(createField);

        return $"""
        {SQL_DIVIDER}
        {createSequence()}

        if not exists(select * from INFORMATION_SCHEMA.TABLES where TABLE_SCHEMA=N'{table.SqlSchema}' and TABLE_NAME=N'{table.Table}')
        create table {table.SqlTableName}
        (
            {String.Join($",{NL}    ", fields)},
            constraint PK_{table.Table} primary key (Id)
        );
        """;
    }

    // generic, so it is not gated on the trait that happens to be its first consumer
    public static String CreateIdTableType() => $"""
        {SQL_DIVIDER}
        drop type if exists {Constants.SqlNames.IdTableType};
        create type {Constants.SqlNames.IdTableType} as table
        (
            [{Constants.FieldNames.Id}] platformid
        );
        """;

    /* A row per role the card offers. The deploy's and not the platform script's: the boundary's type
     * beside it is on platformid, which the platform script does not know - the screen's types live together.
     */
    public static String CreateUserRoleTableType() => $"""
        {SQL_DIVIDER}
        drop type if exists {Constants.SqlNames.UserRoleTableType};
        create type {Constants.SqlNames.UserRoleTableType} as table
        (
            [{Constants.FieldNames.Id}] nvarchar(64),
            [Checked] bit
        );
        """;

    // a row per value the card offers, of every dimension at once - Boundary is the dimension's Path
    public static String CreateUserBoundaryTableType() => $"""
        {SQL_DIVIDER}
        drop type if exists {Constants.SqlNames.UserBoundaryTableType};
        create type {Constants.SqlNames.UserBoundaryTableType} as table
        (
            [Boundary] nvarchar(255),
            [{Constants.FieldNames.Id}] platformid,
            [Checked] bit
        );
        """;

    public static String CreateTableType(TableMetadata table)
    {
        static String createField(TableColumn column)
        {
            return $"[{column.Name}] {column.SqlDataType(true)}";
        }

        var fields = table.AllColumns(TableColumnPredicates.IsSentColumn).Select(createField)
            .Concat(table.LinkColumns.Select(name => $"[{name}] uniqueidentifier"));

        return $"""
        {SQL_DIVIDER}
        drop type if exists {table.SqlTableTypeName};
        create type {table.SqlTableTypeName} as table
        (
            {String.Join($",{NL}    ", fields)}
        );
        """;
    }

    public static String CreateForeignKeys(TableMetadata table, TableMetadata? master = null)
    {
        //const String check = "nocheck"; // TODO: ????

        /* One shape for every foreign key here - only the name and the target differ. The
         * truncation used to sit on the last branch alone, so a long name was a SQL error on
         * the other three; it belongs to the shape, not to one case.
         */
        String Constraint(String name, TableColumn column, String targetTableName, Boolean cascade = false)
        {
            if (name.Length > 128)
                name = name[0..127];
            return $"""
            if not exists(select * from INFORMATION_SCHEMA.CONSTRAINT_COLUMN_USAGE where TABLE_SCHEMA = N'{table.SqlSchema}' and TABLE_NAME = N'{table.Table}' and CONSTRAINT_NAME = N'{name}')
                alter table {table.SqlTableName} add
                    constraint {name} foreign key ([{column.Name}]) references {targetTableName}([Id]){(cascade ? " on delete cascade" : "")};
            """;
            //alter table {table.SqlTableName} {check} constraint {name};
        }

        String createReference(TableColumn column)
        {
            if (column.Type == ColumnType.Master)
            {
                /* The target is not on the column: it is the table this one hangs under, and only
                 * the deploy walk knows it (SqlDbGenerator.DeployTables). A master column reaching
                 * here without it means the walk yielded this table as a top-level one.
                 */
                if (master == null)
                    throw new InvalidOperationException($"The master table for {table.SqlTableName} is null");
                /* A row takes what is inside it: the save deletes the rows the card no longer has. A record
                 * is never deleted, only voided, so nothing cascades from it.
                 */
                return Constraint($"FK_{table.Table}_{column.Name}_{master.Table}", column, master.SqlTableName,
                    cascade: master.Kind == TableKind.Details);
            }
            else if (column.Type == ColumnType.Parent)
            {
                // a self link: the target is this very table, and a default column carries no RefTable
                return Constraint($"FK_{table.Table}_{column.Name}_{table.Table}", column, table.SqlTableName);
            }
            else if (column.Type == ColumnType.Folder)
            {
                // the owner's folders: built on the fly (CreateFoldersTable), never resolved, so no RefTable
                var folders = TableMetadataDefaults.CreateFoldersTable(table);
                return Constraint($"FK_{table.Table}_{column.Name}_{folders.Table}", column, folders.SqlTableName);
            }
            else if (column.Type == ColumnType.Operation)
            {
                var ops = TableMetadataDefaults.OperationsTable();
                return Constraint($"FK_{table.Table}_{column.Name}_{ops.Table}", column, ops.SqlTableName);
            }
            else if (table.IsTagEntries)
            {
                /* The tags catalog is platform-owned and sits at a fixed address - the same case
                 * as Operations above, and for the same reason there is nothing to resolve: a
                 * tag entries table is built on the fly (CreateTagEntriesTable) and never goes
                 * through reference linking, so its RefTable is null.
                 */
                var tags = TableMetadataDefaults.TagsTable();
                return Constraint($"FK_{table.Table}_{column.Name}_{tags.Table}", column, tags.SqlTableName);
            }
            var refStorage = column.RefTableCheck.Storage;
            return Constraint($"FK_{table.Table}_{column.Name}_{refStorage.Table}", column, refStorage.SqlTableName);
        }
        var refs = table.AllColumns().Where(c => c.IsRef || c.Type is ColumnType.Parent or ColumnType.Folder)
            .Select(rc => createReference(rc));
        // a login is not an endpoint: the target is fixed, as Operations is above
        var stamps = table.AllColumns(c => c.Type is ColumnType.StampUser or ColumnType.StampUserNull)
            .Select(c => Constraint($"FK_{table.Table}_{c.Name}_Users", c, "a2security.Users"));
        // nor is a blob: the FK is what keeps a future collector possible (design/blobs.md)
        var images = table.AllColumns(c => c.Type == ColumnType.Image)
            .Select(c => Constraint($"FK_{table.Table}_{c.Name}_Blobs", c, Constants.Blobs.Table));
        var res = String.Join(Environment.NewLine, refs.Concat(stamps).Concat(images));
        if (String.IsNullOrEmpty(res.Trim()))
            return String.Empty;
        return $"""
            {SQL_DIVIDER}
            {res}
            """;
    }

    /* A journal row is written by one writer, keyed one way (PostStatements.WriterColumn): with both keys in
     * the table, exactly one of them is set - two would be a row the unpost of either deletes, none a row no
     * unpost finds. The database says it, so a procedure's insert is held to it as the platform's is.
     */
    public static String CreateChecks(TableMetadata table)
    {
        var document = table.AllColumns().FirstOrDefault(c => c.Type == ColumnType.Document);
        var moniker = table.AllColumns().FirstOrDefault(c => c.Type == ColumnType.Moniker);
        if (document == null || moniker == null)
            return String.Empty;
        var name = $"CK_{table.Table}_Writer";
        return $"""
            {SQL_DIVIDER}
            if not exists(select * from INFORMATION_SCHEMA.CHECK_CONSTRAINTS where CONSTRAINT_SCHEMA = N'{table.SqlSchema}' and CONSTRAINT_NAME = N'{name}')
                alter table {table.SqlTableName} add
                    constraint {name} check ([{document.Name}] is null and [{moniker.Name}] is not null or [{document.Name}] is not null and [{moniker.Name}] is null);
            """;
    }

    /* Created after the table and its rows, so a unique index meets the data that is already there:
     * duplicates fail the deploy loudly instead of being carried forward under a promise the
     * database does not keep. The primary key is not an index of this list.
     *
     * Nothing is dropped. The name is composed from the columns, so a key the platform changes creates
     * a new index and leaves the old one standing - and an old UNIQUE one refuses rows the new key
     * allows (the counters gained Company: the old key kept one row per numbering and period, and the
     * second company's counter failed on it). That is the one index that fails at work, so it is the
     * one refused: on a table where the platform keeps a key unique, a unique index whose key holds no
     * such key stops the deploy and names it; a person drops it. A non-unique index never refuses a
     * row, and a table where the platform keeps no key is the author's - neither is asked.
     */
    public static String CreateIndexes(TableMetadata table)
    {
        if (table.Indexes.Count == 0)
            return String.Empty;

        String createIndex(TableIndex index)
        {
            var name = index.Name(table);
            var columns = String.Join(", ", index.Columns.Select(c => $"[{c}]"));
            return $"""
            if not exists(select * from sys.indexes where object_id = object_id(N'{table.SqlTableName}') and name = N'{name}')
                create {(index.Unique ? "unique " : "")}index {name} on {table.SqlTableName} ({columns});
            """;
        }

        return $"""
        {SQL_DIVIDER}
        {RefuseNarrowUnique(table)}
        {String.Join(NL, table.Indexes.Select(createIndex))}
        """;
    }

    // see CreateIndexes: a unique index that holds none of the keys the platform keeps unique
    static String RefuseNarrowUnique(TableMetadata table)
    {
        var keys = table.Indexes.Where(i => i.Unique).ToList();
        if (keys.Count == 0)
            return String.Empty;
        var rows = String.Join(", ", keys.SelectMany((k, ix) => k.Columns.Select(c => $"({ix}, N'{c}')")));
        var spelled = String.Join(" or ", keys.Select(k => $"({String.Join(", ", k.Columns)})"));
        return $"""
            declare @keys table([Key] int, [Column] sysname);
            insert into @keys values {rows};
            declare @narrow sysname = (select top(1) i.[name] from sys.indexes i
                where i.[object_id] = object_id(N'{table.SqlTableName}') and i.is_unique = 1 and i.is_primary_key = 0
                    and not exists(select * from (select distinct [Key] from @keys) k
                        where not exists(select * from @keys c where c.[Key] = k.[Key] and c.[Column] not in (
                            select col_name(ic.[object_id], ic.column_id) from sys.index_columns ic
                            where ic.[object_id] = i.[object_id] and ic.index_id = i.index_id and ic.is_included_column = 0))));
            if @narrow is not null
            begin
                declare @msg nvarchar(2048) = N'{table.SqlTableName}: unique index [' + @narrow + N'] holds none of the keys the platform keeps unique {spelled} and refuses rows the platform writes. Drop it by hand: drop index [' + @narrow + N'] on {table.SqlTableName};';
                throw 60000, @msg, 1;
            end
            """;
    }
}
