// Copyright © 2025 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace A2v10.Metadata;

/* One source of references, and how to reach ITS rows. 'Where' travels with the table because the
 * two are one answer: a header is found by Id, a collection by its master column, a journal by the document
 * that posted it - and nothing downstream can derive which from the table alone. 'From' is the table as
 * the statement reads it: its name, or at birth the table variable holding the record (LoadRows).
 */
internal record RefMapItem(String From, String Where,
       Dictionary<String, TableColumn[]> ByTarget
    );
internal class RefMapBuilder
{
    private readonly List<RefMapItem> _flat;
    private readonly Dictionary<String, List<TableColumn>> _tableStruct;
    private readonly Dictionary<String, List<TableColumn>> _carriedStruct;
    private readonly Boolean _isPlain;
    private readonly Boolean _hasDefaults;

    /* The endpoint's own, and null when this map spans SEVERAL tables and therefore belongs to no
     * single endpoint. The three readers that need them - inherits, initials, the document
     * operation - all run on the plain path only, which is never that mode.
     */
    private readonly DeclarationMetadata? _declaration;
    private readonly NormalEndpointMetadata? _endpoint;

    public RefMapBuilder(NormalEndpointMetadata endpoint, Boolean isPlain, Boolean hasDefaults, LoadRows? rows = null)
    {
        var table = endpoint.Storage;
        _declaration = endpoint.Declaration;
        _endpoint = endpoint;
        _isPlain = isPlain;
        _hasDefaults = hasDefaults;
        rows ??= LoadRows.Stored;
        _flat = [.. Flatten(table, $"Id = {rows.Key}", $"= {rows.Key}", rows)];
        _tableStruct = BuildTableStructure();
        _carriedStruct = BuildCarriedStructure();
    }

    /* The UNION of several tables into one map - which is the same machine, fed a list instead of
     * a table and its details: '_flat' has always been a list and '_tableStruct' has always been
     * the union over it. One '@map', one resolve recordset per target, so a catalog three journals
     * point at is fetched once. See CLAUDE.md, "System endpoints" for why this is not an endpoint.
     */
    public RefMapBuilder(IEnumerable<(TableMetadata Table, String Where, IEnumerable<TableColumn> Columns)> sources)
    {
        _isPlain = false;
        _hasDefaults = false;
        _flat = [.. sources.Select(s => RefsOf(s.Table.SqlTableName, s.Where, s.Columns))];
        _tableStruct = BuildTableStructure();
        _carriedStruct = [];
    }

    public Boolean IsEmpty => _flat.Count == 0;


    private static String TargetKey(TableColumn c)
        => $"{c.RefTableCheck.Storage.SqlTableName}|{c.RefTableCheck.Storage.RefTypeName}";

    /* The columns are a parameter, not 'table.Columns': the map exists to resolve what a recordset
     * SENT, and a caller that emits a subset would otherwise fetch objects for columns nobody
     * shows - a journal's Document among them, resolved on every row of the very document you are
     * standing on.
     */
    private RefMapItem RefsOf(String from, String where, IEnumerable<TableColumn> columns) =>
        new(from, where,
            columns
                .Where(c => c.IsRef)
                .GroupBy(TargetKey)
                .ToDictionary(g => g.Key, g => g.ToArray())
        );

    // 'ofMaster' - whose rows a collection of this table takes: the record is named by its key, the rows of a collection by a query
    private IEnumerable<RefMapItem> Flatten(TableMetadata table, String where, String ofMaster, LoadRows rows)
    {
        // the baseline too (a ledger's Acc); not the link to the header, which is nobody's display
        yield return RefsOf(rows.From(table), where, table.AllColumns(c => c.Type != ColumnType.Master));

        if (!_isPlain)
            yield break;
        foreach (var detail in table.Details.Values)
        {
            var ofThis = $"[{detail.MasterField}] {ofMaster}";
            foreach (var item in Flatten(detail, ofThis, $"in (select [{Constants.FieldNames.Id}] from {rows.From(detail)} where {ofThis})", rows))
                yield return item;
        }
    }

    // the card only: it is the place a target is chosen, an index shows it (CarriedColumns)
    private Dictionary<String, List<TableColumn>> BuildCarriedStructure()
    {
        if (!_isPlain || _declaration == null)
            return [];
        return _tableStruct.ToDictionary(kvp => kvp.Key, kvp => CarriedColumns(_declaration, kvp.Value[0].RefTableCheck.Storage));
    }

    /* What a reference to 'target' carries in the card beyond RefColumns, from two suppliers: the
     * target's lookup channels - a column of input of every reference to it, so the element has them
     * wherever it is chosen - and the columns the inherits of this endpoint read off it. One answer
     * for the map that sends them and the type that promises them (ScriptBuilder.RefTsProperties).
     * A channel an inherit reads too is sent once.
     */
    internal static List<TableColumn> CarriedColumns(DeclarationMetadata declaration, TableMetadata target) =>
        [.. target.LookupColumns
            // the presentation rides as Name already, the choice column among RefColumns
            .Where(c => c.Name != Constants.FieldNames.Name && !target.RefColumns.Any(r => r.Name == c.Name))
            .Concat(InheritSources(declaration, target))
            .DistinctBy(c => c.Name)];

    /* The columns of 'target' the inherits of an endpoint read, so the resolve of that target sends
     * them beside its key and name. One answer for the map that sends them and the type that
     * promises them (ScriptBuilder.RefTsProperties).
     *
     * The other half of InheritDescriptor's asymmetry: 'field' and 'ref' belong to the table the
     * rule is written on and are resolved at load, 'source' belongs to the table the reference
     * points at and can only be asked once the graph is linked - which is here, and nothing else.
     * So the third name is the one a typo carries past load, into SQL generation; it says where it
     * looked in the same words the other two do (DeclarationBake.BuildInherits).
     */
    internal static List<TableColumn> InheritSources(DeclarationMetadata declaration, TableMetadata target)
    {
        static TableColumn SourceColumn(InheritDescriptor descriptor)
        {
            var refTable = descriptor.Ref.RefTableCheck.Storage;
            return refTable.AllColumns().FirstOrDefault(c => c.Name == descriptor.Source)
                ?? throw new InvalidOperationException(
                    $"inherit: source '{descriptor.Source}' not found in {refTable.SqlTableName}");
        }

        return declaration.AllInherits()
            .Where(d => ReferenceEquals(d.Ref.RefTableCheck.Storage, target))
            .Select(SourceColumn)
            // what the resolve sends anyway: named twice, the select and the type would both repeat it
            .Where(c => c.Type != ColumnType.Id && c.Type != ColumnType.Name && !target.RefColumns.Any(r => r.Name == c.Name))
            .DistinctBy(c => c.Name)
            .ToList();
    }
    /* The slots of '@map' for one target: as many as the WIDEST source needs, named after that
     * source's own columns. Positional - GenerateInserts writes a source's i-th column into the
     * i-th slot - so a narrower source simply leaves the tail null.
     *
     * Widest and not first: taking the first and then reaching past its end for the missing names
     * was an index out of range. Unreachable while a header always out-numbered its details;
     * reachable the moment several tables are unioned, where nothing orders them at all.
     */
    private Dictionary<String, List<TableColumn>> BuildTableStructure()
    {
        return _flat
            .SelectMany(x => x.ByTarget)
            .GroupBy(kvp => kvp.Key)
            .ToDictionary(
                g => g.Key,
                g => g.MaxBy(x => x.Value.Length).Value.ToList()
            );
    }

    /* Where a key a column carries goes when it is not read from a row - an initial value. The slots
     * are named after the widest source (BuildTableStructure), so a header column of a target the rows
     * point at twice has no slot of its own name. Any slot of the target serves: the resolve unions them.
     */
    String SlotOf(TableColumn column) => _tableStruct[TargetKey(column)][0].Name;

    public String? GenerateDeclare()
    {
        var cols = _tableStruct
            .SelectMany(kvp => kvp.Value.Select(col => $"[{col.Name}] {col.SqlDataType()}"));
        if (!cols.Any())
            return null;
        return $"""
        -- map table
        declare @map table({String.Join(", ", cols)});
        """;
    }

    public String? GenerateInserts()
    {
        var ins = _flat.Select(item =>
        {
            var mappings = item.ByTarget
                            .SelectMany(kvp => kvp.Value
                                .Select((col, i) => (
                                    Target: $"[{_tableStruct[kvp.Key][i].Name}]",
                                    Source: $"[{col.Name}]"
                                )))
                            .ToList();

            var targetCols = String.Join(", ", mappings.Select(m => m.Target));
            var sourceCols = String.Join(", ", mappings.Select(m => m.Source));
            if (String.IsNullOrEmpty(targetCols) || String.IsNullOrEmpty(sourceCols))
                return null;
            return $"""
            insert into @map({targetCols})
            select {sourceCols}
            from {item.From}
            where {item.Where};
            """;
        });

        return String.Join("\n\n", ins);
    }

    public String? GenerateResolves()
    {
        var blocks = _tableStruct.Select(kvp =>
        {
            var typeName = kvp.Key.Split('|')[1];
            // the role 'Name' carries the target's presentation - every display binds to it
            var target = kvp.Value[0].RefTableCheck.Storage;

            var unionLines = kvp.Value
                .Select(col => $"""
                select id = [{col.Name}] from @map where [{col.Name}] is not null group by [{col.Name}]
                """)                
                .ToList();

            String cte;
            if (unionLines.Count == 1)
                cte = $"""
                -- {typeName} Map
                with T as ({unionLines[0]})
                """;
            else
                cte = $"""
                -- {typeName} Map
                with T as (
                  select id from (
                    {String.Join("\n    union all\n    ", unionLines)}
                  ) ids group by id
                )
                """;
            var carried = _carriedStruct.TryGetValue(kvp.Key, out var car) && car.Count > 0
                ? ", " + String.Join(", ", car.Select(c => c.SqlModelColumnName("a")))
                : String.Empty;

            var select = $"""
            select [!{typeName}!Map] = null, [Id!!Id] = a.Id, [Name!!Name] = a.[{target.Presentation}]{SqlBuilder.RefFields(target, "a")}{carried}
            from {target.RefSourceName} a inner join T on a.Id = T.id;
            """;
            return $"{cte}\n{select}";
        });

        if (!blocks.Any())
            return null;
        return String.Join("\n\n", blocks);
    }

    String? GenerateInitials()
    {
        if (!_hasDefaults || _endpoint == null)
            return null;
        // from user profile - the same one list, so there is no second place to ask what a new record starts on
        var storage = _endpoint.Storage;
        var profUser = _endpoint.AllInitials().Where(x => x.Value.Source == InitialSource.Profile)
            .Select(x => (x.Key, Slot: x.Value.Value, Column: storage.AllColumns().First(c => c.Name == x.Key)))
            .ToList();
        if (profUser.Count == 0)
            return null;
        var sb = new StringBuilder();
        sb.AppendLine();
        // typed by the field, as the url and 'sql' variables are: an account's key is its code, not a platformid
        sb.AppendJoin(Environment.NewLine, profUser.Select(p => $"declare @Init{p.Key} {p.Column.SqlDataType()};"));
        sb.AppendLine();
        sb.AppendLine();
        sb.AppendLine(SqlExtensions.ProfileReadSql(profUser.Select(p => ($"@Init{p.Key}", p.Slot))));
        sb.AppendLine();
        // one insert a key: two of one target share a slot
        sb.AppendJoin(Environment.NewLine, profUser.Select(p => $"insert into @map([{SlotOf(p.Column)}]) values (@Init{p.Key});"));
        sb.AppendLine();
        return sb.ToString();
    }
    
    /* What a NEW record starts on has to be in the map too, or its RefId resolves to nothing and
     * the card opens on an empty control. Only references: a literal in a scalar column is written
     * into the defaults recordset and has nothing to resolve.
     *
     * The list is the endpoint's whole answer (AllInitials), so the operation and the initial state
     * arrive here by being literals rather than by a method apiece. The one they replaced spelled
     * the column name 'Operation' into the SQL; this one asks the column for it.
     */
    String? GenerateInitialRefs()
    {
        if (!_hasDefaults || _endpoint == null)
            return null;
        // not the profile's: its insert follows its call (GenerateInitials)
        var refs = _endpoint.AllInitials()
            .Where(x => x.Value.Source != InitialSource.Profile)
            .Select(x => (Column: _endpoint.Storage.AllColumns().FirstOrDefault(c => c.Name == x.Key), Initial: x.Value))
            .Where(x => x.Column != null && x.Column.IsRef)
            .Select(x => (Column: x.Column!, x.Initial))
            .ToList();
        if (refs.Count == 0)
            return null;
        return String.Join(Environment.NewLine, refs.Select(r =>
            $"insert into @map([{SlotOf(r.Column)}]) values ({r.Column.SqlInitialValue(r.Initial)});"));
    }
    public void WriteRefMap(StringBuilder sb)
    {
        if (IsEmpty)
            return;
        var declare = GenerateDeclare();
        if (declare != null)
        {
            sb.AppendLine();
            sb.AppendLine(declare);
        }
        var inserts = GenerateInserts();
        if (inserts != null)
        {
            sb.AppendLine();
            sb.AppendLine(inserts);
        }

        var initRefs = GenerateInitialRefs();
        if (initRefs != null)
        {
            sb.AppendLine();
            sb.AppendLine(initRefs);
        }

        var initials = GenerateInitials();
        if (initials != null)
        {
            sb.AppendLine();
            sb.AppendLine(initials);
        }

        var resolvers = GenerateResolves();
        if (resolvers != null)
        {
            sb.AppendLine();
            sb.AppendLine(resolvers);
        }
    }

    public void WriteRefMapIndex(StringBuilder sb, Action<StringBuilder>? onInsert = null)
    {
        if (IsEmpty)
            return;

        onInsert?.Invoke(sb);

        var resolvers = GenerateResolves();
        if (resolvers != null)
        {
            sb.AppendLine();
            sb.AppendLine(resolvers);
        }
    }
}
