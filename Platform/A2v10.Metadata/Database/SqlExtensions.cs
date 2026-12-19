// Copyright © 2025-2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Linq;

using A2v10.Data.Core.Extensions;

namespace A2v10.Metadata;

/* SQL-side facets of a domain, and nothing else. Every field here is invariant to the
 * identifier base the application runs on: 'platformid' is spelled the same whether it
 * sits on bigint or on uniqueidentifier, and SQL Server itself carries the alias name
 * through INFORMATION_SCHEMA.COLUMNS.DOMAIN_NAME. Anything that DOES depend on that base
 * lives in AppPlatformId - keeping it out of here is what makes this record answerable
 * without knowing which database we are on.
 */
internal sealed record SqlDbTypeInfo(String SqlName, Int32? Length = null, Int32? Precision = null, Int32? Scale = null)
{
    // Not stored: it follows from the name plus the facet the type carries, and a stored
    // copy would be free to drift from it. Which facet is present decides the spelling -
    // there is no second enum to disagree with.
    public String SqlFullName =>
        Length.HasValue ? (Length == -1 ? $"{SqlName}(max)" : $"{SqlName}({Length})")
        : Precision.HasValue ? $"{SqlName}({Precision}, {Scale})"
        : SqlName;
}

/* The base the platform identifier rests on. Chosen once per database and never changed
 * afterwards, so it is resolved once per data source and passed down - never re-derived,
 * and never defaulted: a wrong guess here would not fail, it would quietly write the
 * wrong value into a live database.
 * It is read from the database itself (the base of the 'platformid' alias), so it is a
 * fact rather than a declaration. app.json declares it only for a database that does not
 * hold the type yet - the first deploy creates it from there - and a declaration that
 * disagrees with the database afterwards fails the load. The vocabulary is the SQL type name,
 * the same one SqlDbTypeInfo.SqlName speaks, so no third enum stands in between.
 */
public sealed record AppPlatformId(Type ClrType)
{
    public static AppPlatformId FromSqlName(String sqlName) => sqlName switch
    {
        "bigint" => new(typeof(Int64)),
        "int" => new(typeof(Int32)),
        "uniqueidentifier" => new(typeof(Guid)),
        _ => throw new InvalidOperationException($"AppPlatformId. Unsupported 'platformid' base type '{sqlName}'")
    };

    public String SqlTypeName => ClrType switch
    {
        Type t when t == typeof(Int64) => "bigint",
        Type t when t == typeof(Int32) => "int",
        Type t when t == typeof(Guid) => "uniqueidentifier",
        _ => throw new InvalidOperationException($"AppPlatformId. Unsupported CLR type '{ClrType}'")
    };

    // the third projection of the same three, for a parameter that must be declared, not inferred
    public SqlDbType SqlDbType => ClrType switch
    {
        Type t when t == typeof(Int64) => SqlDbType.BigInt,
        Type t when t == typeof(Int32) => SqlDbType.Int,
        Type t when t == typeof(Guid) => SqlDbType.UniqueIdentifier,
        _ => throw new InvalidOperationException($"AppPlatformId. Unsupported CLR type '{ClrType}'")
    };

    /* An id as it arrives from a query string. Unparseable is null and not an error: the caller is
     * a filter, and 'this is not an id' means the filter is not set - the same answer an absent
     * key gives. A malformed id that threw here would take the whole page down instead.
     */
    public Object? ParseId(String? value)
    {
        if (String.IsNullOrEmpty(value))
            return null;
        return ClrType switch
        {
            Type t when t == typeof(Int64) => Int64.TryParse(value, out var i64) ? i64 : null,
            Type t when t == typeof(Int32) => Int32.TryParse(value, out var i32) ? i32 : null,
            Type t when t == typeof(Guid) => Guid.TryParse(value, out var g) ? g : null,
            _ => throw new InvalidOperationException($"AppPlatformId. Unsupported CLR type '{ClrType}'")
        };
    }

    /* Two values of the domain the platform reserves, for the folder tree: All, the view of the whole
     * catalog, and Root, the place that holds what lies in no folder. Named by role and spelled per
     * base - under an integer they collapse to cheap literals, a guid spells them apart. Never the key
     * of a row: a sequence starts at 1000, and newsequentialid() does not yield a repdigit. Digits
     * only, so a guid compares as text whatever case the browser sends it in. SQL casts either from a
     * string to SqlTypeName - never to 'platformid': CAST takes system types only.
     */
    public String All => ClrType == typeof(Guid) ? "11111111-1111-1111-1111-111111111111" : "0";
    public String Root => ClrType == typeof(Guid) ? "22222222-2222-2222-2222-222222222222" : "-2";

    /* The key a record under birth carries until it is saved: non-null, so its rows can hang under it
     * in the loaded model, and empty, so the client and the save take it for new (IsEmpty).
     */
    public String Empty => ClrType == typeof(Guid) ? "00000000-0000-0000-0000-000000000000" : "0";

    /* An identifier that references nothing. Recognised by shape rather than compared
     * against one stored empty value: what arrives here has been through an ExpandoObject
     * and is loosely typed - the same integer id turns up as Int32 or Int64 depending on
     * how it was parsed - so an Equals against a boxed value would answer false for
     * exactly the case being asked about, and the empty reference would be written as a
     * real foreign key. The arms that cannot occur on a given base are simply never hit.
     */
    public static Boolean IsEmpty(Object? value) => value switch
    {
        null => true,
        Int64 i64 => i64 == 0,
        Int32 i32 => i32 == 0,
        Guid g => g == Guid.Empty,
        // a uniqueidentifier travels from the browser as a string
        String s => s.Length == 0,
        _ => false
    };
}

internal static class SqlExtensions
{
    /* The one form of a refusal the user reads: 60000, 'UI:' and a key of the dictionary (metadata.*.txt).
     * Written by hand, the form was taken from the neighbouring lines, and two spread: 600000 and a key
     * without 'UI:'. A refusal nobody but the developer can act on (the database behind its metadata)
     * stays text naming what to fix - SqlDbGenerator's autonum, PostStatements' operation.
     * Held by SqlErrorConventionTests.
     */
    internal static String UserError(String key) => $"throw 60000, N'UI:@[{key}]', 0;";

    // the same refusal with what was found beside the key: THROW takes a variable, not an expression
    internal static String UserError(String key, String detailSql) => $"""
        begin
            declare @userError nvarchar(2048) = N'UI:@[{key}] ' + {detailSql};
            throw 60000, @userError, 0;
        end
        """;

    /* A parameter named after an author's column - a filter, a role, an owner - carries '$', the sigil
     * of the generated side. The platform's own parameters (@Order, @From, @Offset, @Fragment, ...) and
     * the author's names are two namespaces in one batch: a reference column called 'Order' declared
     * '@Order' a second time. A column name cannot hold '$' (CheckNames), so the two cannot meet.
     */
    public static String ColumnParam(String name) => $"@${name}";

    /* The value a new record starts on, as SQL: one spelling for the defaults recordset and for the
     * map (RefMapBuilder.GenerateInitialRefs), which read it for the same key and spelled it apart. A
     * variable for what the load computes first (SqlBuilder.InitialVariablesSql, the profile's call),
     * the request's login for 'currentUser'.
     */
    internal static String SqlInitialValue(this TableColumn column, InitialMetadata initial) => initial.Source switch
    {
        InitialSource.Literal => column.SqlLiteral(initial.Value),
        InitialSource.Query or InitialSource.Sql or InitialSource.Profile => $"@Init{column.Name}",
        InitialSource.Context => initial.Value switch
        {
            Constants.ContextValues.Today => "a2meta.fn_getUtcDate()",
            Constants.ContextValues.CurrentUser => "@UserId",
            var value => throw new InvalidOperationException($"Invalid initial context value '{value}'")
        },
        var source => throw new InvalidOperationException($"Invalid initial source {source}")
    };

    /* The user's profile slots into declared variables - one statement, written here for every reader:
     * the birth of a record (RefMapBuilder) and the start of a report's filter. A user who never saved the
     * profile has no row, and the variables stay as declared: null.
     */
    internal static String ProfileReadSql(IEnumerable<(String Variable, String Slot)> slots) =>
        $"select {String.Join(", ", slots.Select(s => $"{s.Variable} = [{s.Slot}]"))} from {TableMetadataDefaults.ProfileSqlTable} where [{Constants.FieldNames.Id}] = @UserId;";

    /* A reference as it arrives from the browser, a parameter of the type of its column - the key it
     * points at (ToSqlDbTypeInfo): platformid in the base, a login's bigint, a code as a string. Empty
     * or unparseable is null, 'not picked', as ParseId says. The list filter and the report filter
     * typed it each by its own branches, and both took a login for a platformid.
     */
    internal static DbParameterCollection AddReference(this DbParameterCollection dbprms, String name,
        ColumnType type, AppPlatformId platformId, String? value)
        => type.ToSqlDbTypeInfo().SqlName switch
        {
            "platformid" => dbprms.AddTyped(name, platformId.SqlDbType, platformId.ParseId(value)),
            "bigint" => dbprms.AddBigInt(name, Int64.TryParse(value, out var id) ? id : null),
            "nvarchar" => dbprms.AddString(name, String.IsNullOrEmpty(value) ? null : value),
            var sqlName => throw new InvalidOperationException($"AddReference. '{type}' ({sqlName}) is not a reference key")
        };

    /* A candidate whose owner is the given one - or none: an owner left empty is everyone's (a store of
     * every company). The picker's two roads and the save read this one predicate; the save refuses its
     * negation (SqlBuilder.OwnerCheck).
     */
    internal static String OwnerMatch(String owner, String value) => $"({owner} = {value} or {owner} is null)";

    // -1 (max) travels through untouched: it is the catalog's own notation, and
    // SqlFullName renders it.
    private static Int32 ToColumnLength(this Int32? length) => length ?? 255;

    /* THE single dispatch over ColumnType. Every SQL-side facet of a domain comes from
     * here, and everything below is a one-liner over it - so disagreeing with it is not
     * possible any more. The facets the author may set arrive as arguments: that is all
     * the switch ever needed from a column. 'key' is the one facet the platform sets: the key a
     * self link points at.
     */
    public static SqlDbTypeInfo ToSqlDbTypeInfo(this ColumnType columnType,
        Int32? length = null, Int32? precision = null, Int32? scale = null, ColumnType key = ColumnType.Id)
        => columnType switch
        {
            // id + references: every one of them is platformid, the FK carries the meaning.
            // The base it rests on is deliberately absent - see AppPlatformId.
            ColumnType.Id or ColumnType.Ref or ColumnType.Master or
                ColumnType.Folder or ColumnType.Row or ColumnType.Company or ColumnType.Owner or
                ColumnType.BasedOn or ColumnType.Document or ColumnType.PlatformId
                    => new SqlDbTypeInfo("platformid"),
            // a self link is spelled as the key of its own table
            ColumnType.Parent => key is ColumnType.Id or ColumnType.NaturalKey
                ? key.ToSqlDbTypeInfo()
                : throw new InvalidOperationException($"SqlDbTypeInfo. '{key}' is not a key"),
            // a code the declaration writes - an account, an enum value, an operation; one length for every such key
            ColumnType.NaturalKey => new SqlDbTypeInfo("nvarchar", 64),
            // a reference to a code is spelled as the key it points at, so the FK cannot disagree with it
            ColumnType.Account or ColumnType.Enum or ColumnType.State or ColumnType.Operation
                => ColumnType.NaturalKey.ToSqlDbTypeInfo(),
            // a login: a2security.Users is keyed bigint whatever base the application rests on
            ColumnType.UserKey or ColumnType.User or ColumnType.StampUser or ColumnType.StampUserNull
                    => new SqlDbTypeInfo("bigint"),
            // a blob: a2blob.Blobs is keyed bigint, as the login is
            ColumnType.Image => new SqlDbTypeInfo("bigint"),
            // a moniker: a2app.Monikers is keyed bigint, one sequence over every writer
            ColumnType.MonikerKey or ColumnType.Moniker => new SqlDbTypeInfo("bigint"),
            // bit
            ColumnType.IsSystem or ColumnType.Void or ColumnType.Done or ColumnType.Boolean
                    => new SqlDbTypeInfo("bit"),
            // integers
            ColumnType.Direction => new SqlDbTypeInfo("smallint"),
            ColumnType.RowNumber or ColumnType.Integer => new SqlDbTypeInfo("int"),
            ColumnType.BigInt => new SqlDbTypeInfo("bigint"),
            // rowversion: INFORMATION_SCHEMA reports 'timestamp', so that is the facet.
            // The DDL spelling ('rowversion') and the TVP one ('varbinary(8)') belong to
            // the caller - see ToSqlDataType(toTableType).
            ColumnType.RowVersion => new SqlDbTypeInfo("timestamp"),
            // date
            ColumnType.Date => new SqlDbTypeInfo("date"),
            ColumnType.DateTime or ColumnType.StampDate or ColumnType.StampDateNull
                => new SqlDbTypeInfo("datetime"),
            // strings whose length the author may set
            ColumnType.String => new SqlDbTypeInfo("nvarchar", length.ToColumnLength()),
            ColumnType.NChar => new SqlDbTypeInfo("nchar", length.ToColumnLength()),
            // strings whose length the domain fixes
            ColumnType.Name or ColumnType.Memo => new SqlDbTypeInfo("nvarchar", 255),
            // discriminators - one length for all of them
            ColumnType.RowKind or ColumnType.Autonum
                    => new SqlDbTypeInfo("nvarchar", 64),
            ColumnType.Color => new SqlDbTypeInfo("nvarchar", 32),
            ColumnType.Prefix => new SqlDbTypeInfo("nvarchar", 16),
            // numbers with business semantics: precision is 19 throughout, only scale varies
            ColumnType.Amount => new SqlDbTypeInfo("decimal", null, 19, 4),
            ColumnType.Price or ColumnType.Qty or
                ColumnType.Percent => new SqlDbTypeInfo("decimal", null, 19, 6),
            ColumnType.Factor => new SqlDbTypeInfo("decimal", null, 19, 8),
            // numbers without: the author sets the precision himself
            ColumnType.Decimal => new SqlDbTypeInfo("decimal", null, precision ?? 19, scale ?? 4),
            ColumnType.Money => new SqlDbTypeInfo("money"),
            ColumnType.Float => new SqlDbTypeInfo("float"),
            // binary
            ColumnType.Stream or ColumnType.VarBinary => new SqlDbTypeInfo("varbinary", -1),
            ColumnType.Uniqueidentifier => new SqlDbTypeInfo("uniqueidentifier"),
            _ => throw new InvalidOperationException($"SqlDbTypeInfo. Invalid type '{columnType}'")
        };

    public static SqlDbTypeInfo ToSqlDbTypeInfo(this TableColumn column)
        => column.Type.ToSqlDbTypeInfo(column.Length, column.Precision, column.Scale, column.KeyType);

    /* The physical length - what INFORMATION_SCHEMA.COLUMNS is expected to return, straight off the
     * type descriptor; the seed reads precision and scale off the same descriptor itself.
     */
    public static Int32? DeployLength(this TableColumn column)
        => column.ToSqlDbTypeInfo().Length;

    /* A ready-made SQL default expression, for CreateTable and for an add column - where
     * 'add column [Qty] decimal(19,6) not null' would fail without it. Takes NO part in comparison.
     * There is no Id default here and there cannot be: a sequence only ever sits on the
     * primary key, and that appears together with the table, never via add column.
     * A stamp defaults to the system user (Id 0) and the moment of writing: a row no person
     * wrote - a seed, a filled table meeting a new column.
     * A computed column has none whatever its domain: its value is the expression's, NULL included.
     */
    public static String? DeployDefault(this TableColumn column)
        => column.HasSqlAs ? null : column.Type switch
        {
            ColumnType.StampUser => "0",
            ColumnType.StampDate => "getutcdate()",
            _ => column.HasZero ? "0" : null
        };

    // the expression parenthesized: a cast takes one expression, and the author's may be 'a + b'
    public static String SqlAsDefinition(this TableColumn column)
        => $"as cast(({column.SqlAs}) as {column.SqlDataType()})";

    // what a statement writes into a column it names but has nothing for (see TableColumn.HasZero)
    public static String EmptyLiteral(this TableColumn column)
        => column.HasZero ? "0" : "null";

    /* A column of the sent row, as a save writes it. The merge names every column, so the default never
     * fires: a key the sender left out - a model through MCP, unlike the browser that sends 0 - arrived
     * as NULL and the save was refused. A zero domain's NULL is its zero, so nothing is guessed.
     */
    public static String SentValue(this TableColumn column, String alias)
        => column.HasZero ? $"isnull({alias}.[{column.Name}], {column.EmptyLiteral()})" : $"{alias}.[{column.Name}]";

    /* IS_NULLABLE. Must match whatever CreateTable emits.
     * RowVersion is listed here not because we ask for not null, but because SQL Server
     * applies it itself: timestamp is an exception to the usual nullable default.
     *
     * 'Id' is asked by NAME and not by ColumnType. The primary key is always on Id - the
     * convention CreateTable itself writes out - and it is the table that makes a column not
     * null, not the type in it: a key is platformid or a code (NaturalKey), and whichever it is,
     * a type-based answer can say 'nullable' about a column SQL Server has already made NOT NULL.
     * That disagreement is invisible until something compares the seed with the catalog, and
     * then it is unfixable from the seed side: a primary key cannot be altered to null.
     *
     * A default makes a column not null, and nothing else among the types does: the one road
     * to NOT NULL, as in the declaration.
     */
    public static Boolean DeployNullable(this TableColumn column)
        => !(column.Name == Constants.FieldNames.Id
            || column.Type == ColumnType.Master
            || column.Type == ColumnType.RowVersion
            || column.DeployDefault() != null);

    /* RowVersion is the one type the descriptor cannot answer for: the catalog calls it
     * 'timestamp', the DDL wants 'rowversion' and a table type wants 'varbinary(8)'.
     * Which of the three applies is the caller's context, not a property of the type, so
     * it stays here as an explicit exception rather than being forced into the record.
     */
    public static String ToSqlDataType(this ColumnType columnDataType, Int32? length = null, Int32? precision = null, Int32? scale = null,
        Boolean toTableType = false, ColumnType key = ColumnType.Id)
        => columnDataType == ColumnType.RowVersion
            ? (toTableType ? "varbinary(8)" : "rowversion")
            : columnDataType.ToSqlDbTypeInfo(length, precision, scale, key).SqlFullName;

    public static String SqlDataType(this TableColumn column, Boolean toTableType = false)
        => column.Type.ToSqlDataType(column.Length, column.Precision, column.Scale, toTableType, column.KeyType);

    /* A value the declaration wrote, as SQL spells it. Quoted by what the COLUMN is and never by
     * what the text looks like: '20' is a code in one column and a number in another, and guessing
     * from the spelling would make the meaning of a declaration depend on how it was typed.
     * A reference is spelled by its KEY here - platformid is deliberately absent, because its base
     * is a property of the database and a literal identifier in a file is not a thing we support.
     * A date is ISO 'yyyy-MM-dd' in the file and 'yyyyMMdd' in SQL - the one form SQL Server reads
     * alike under any DATEFORMAT; cast, because a select hands the client the type of its expression,
     * and a bare string would reach the defaults as text.
     */
    public static String SqlLiteral(this TableColumn column, String value)
    {
        var ti = column.ToSqlDbTypeInfo();
        return ti.SqlName switch
        {
            "nvarchar" or "nchar" => $"N'{value.Replace("'", "''")}'",
            "bit" => value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase) ? "1" : "0",
            "int" or "bigint" or "smallint" or "decimal" or "money" or "float" =>
                Decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var num)
                    ? num.ToString(CultureInfo.InvariantCulture)
                    : throw new InvalidOperationException(
                        $"'{value}' is not a number, and column '{column.Name}' is {ti.SqlName}"),
            "date" or "datetime" =>
                DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                    ? $"cast(N'{date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}' as {ti.SqlName})"
                    : throw new InvalidOperationException(
                        $"'{value}' is not a date 'yyyy-MM-dd', and column '{column.Name}' is {ti.SqlName}"),
            _ => throw new InvalidOperationException(
                $"A literal value is not supported for column '{column.Name}' ({column.Type})")
        };
    }

    /* A reference is always TR{Model}, whatever it carries: T{Model} is the record a recordset is
     * about, and the two must never share a name - a record pointing at its own table would be a
     * type containing itself, which the client model unfolds without end.
     */
    public static String SqlModelColumnName(this TableColumn column, String alias)
        => column.Type switch
        {
            _ when column.IsKey => $"[Id!!Id] = {alias}.[Id]",
            ColumnType.Name => $"[Name!!Name] = {alias}.[Name]",
            ColumnType.RowNumber => $"[{column.Name}!!RowNumber] = {alias}.[{column.Name}]",
            ColumnType.Parent => $"[{column.ModelName}] = {alias}.[{column.Name}]",
            // not an endpoint, so no RefTable: the type is the platform's, resolved by the blob map
            ColumnType.Image => $"[{column.Name}!{Constants.Blobs.TypeName}!RefId] = {alias}.[{column.Name}]",
            // the link to the header is nobody's display and resolves to nothing (RefMapBuilder.Flatten)
            ColumnType.Master => $"{alias}.[{column.Name}]",
            _ when column.IsRef => $"[{column.Name}!{column.RefTableCheck.Storage.RefTypeName}!RefId] = {alias}.[{column.Name}]",
            _ => $"{alias}.[{column.Name}]"
        };

    /* The one place a domain has to be answered for in CLR terms, for the one consumer
     * that cannot use a SQL type name: a DataColumn wants a System.Type. SQL Server keeps
     * 'platformid' nominal all the way through (DDL, table types, DOMAIN_NAME), ADO.NET
     * has no such notion - so this is where the alias is resolved to its base, and the
     * only reason AppPlatformId has to travel at all.
     * Keyed on the SQL name rather than on ColumnType: CLR type is a function of the SQL
     * type, so there is no second table of domains to fall out of step with this one.
     */
    public static Type ClrDataType(this TableColumn column, AppPlatformId platformId)
        => column.ToSqlDbTypeInfo().SqlName switch
        {
            "platformid" => platformId.ClrType,
            "nvarchar" or "nchar" => typeof(String),
            "bit" => typeof(Boolean),
            "smallint" => typeof(Int16),
            "int" => typeof(Int32),
            "bigint" => typeof(Int64),
            "date" or "datetime" => typeof(DateTime),
            "decimal" or "money" => typeof(Decimal),
            "float" => typeof(Double),
            "varbinary" or "timestamp" => typeof(Byte[]),
            "uniqueidentifier" => typeof(Guid),
            var sqlName => throw new InvalidOperationException($"ClrDataType. No CLR type for '{sqlName}'")
        };

    internal static Boolean IsFieldUpdated(this TableColumn column)
    {
        return !column.IsKey
            && column.Type != ColumnType.Void
            && column.Type != ColumnType.Done
            && column.Type != ColumnType.Operation
            && column.Type != ColumnType.IsSystem
            && column.Type != ColumnType.Master
            && column.Type != ColumnType.Parent
            && column.Type != ColumnType.RowVersion
            && !column.IsStamp
            && !column.HasSqlAs;
    }
    /* A document with a list of operations is switched between them while it is edited, so its
     * operation is saved like any field; one implicit operation is the endpoint and never changes.
     */
    internal static Boolean IsHeaderSaved(this NormalEndpointMetadata endpoint, TableColumn column)
        => column.IsFieldUpdated() || endpoint.Declaration.OperationDeclarations.Count > 0 && column.IsOperation;

    // of a collection's row: the master and the kind are the merge's own, a row's id is its key
    internal static Boolean IsRowFieldUpdated(this TableColumn column)
        => column.Type != ColumnType.Master && column.Type != ColumnType.RowKind && column.Type != ColumnType.Id && !column.HasSqlAs;

    internal static Boolean IsFieldInserted(this TableColumn column)
    {
        return column.IsFieldUpdated() || column.Type == ColumnType.Operation;
    }
}
