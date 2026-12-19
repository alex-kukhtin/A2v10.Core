// Copyright © 2025 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq;

using A2v10.Data.Core.Extensions.Dynamic;

namespace A2v10.Metadata;

public enum ReportItemKind
{
    G,
    F,
    D,
    Grouping = G,
    Filter = F,
    Data = D
}
public enum TimeGrain
{
    Day,
    Month,
    Quarter,
    Year
}

/* A key of time: the surface's Date cut into buckets of one grain, written 'Date.<grain>' - the form of a
 * reference's channel (Item.Article). The value is the bucket's first day, so its edges are at hand: the
 * window of a node is computed from them. In SQL and in the data model a dot nests, so the field is
 * 'Date<grain>'; the name stays what the file, the url and the model write.
 */
internal static class ReportTimeKey
{
    const String Prefix = $"{Constants.FieldNames.Date}.";

    internal static TimeGrain? Grain(String name) =>
        Enum.GetValues<TimeGrain>().Cast<TimeGrain?>().FirstOrDefault(g => name == $"{Prefix}{g}");

    // the column a key reads: a time key's is the surface's Date
    internal static String ColumnOf(String name) => Grain(name) == null ? name : Constants.FieldNames.Date;

    internal static String Bucket(TimeGrain grain, String date) => grain switch
    {
        TimeGrain.Day => $"cast({date} as date)",
        TimeGrain.Month => $"datefromparts(year({date}), month({date}), 1)",
        TimeGrain.Quarter => $"datefromparts(year({date}), (datepart(quarter, {date}) - 1) * 3 + 1, 1)",
        TimeGrain.Year => $"datefromparts(year({date}), 1, 1)",
        _ => throw new InvalidOperationException($"Unknown grain {grain}")
    };

    // the grain's name is a datepart of SQL
    internal static String End(TimeGrain grain, String start) => $"dateadd({grain.ToString().ToLowerInvariant()}, 1, {start})";

    /* Numbers, not words, where the reader's culture changes nothing; a day is the localizer's date macro, a
     * quarter its key (QuarterKeys) - the localizer replaces every key of a text.
     */
    internal static String Label(TimeGrain grain, String start) => grain switch
    {
        TimeGrain.Day => $"N'@[Date:' + convert(nchar(10), {start}, 23) + N']'",
        TimeGrain.Month => $"right(convert(nchar(10), {start}, 104), 7)",
        TimeGrain.Quarter => $"N'@[Quarter.' + cast(datepart(quarter, {start}) as nchar(1)) + N'] ' + cast(year({start}) as nchar(4))",
        TimeGrain.Year => $"cast(year({start}) as nchar(4))",
        _ => throw new InvalidOperationException($"Unknown grain {grain}")
    };

    internal static IEnumerable<String> QuarterKeys => Enumerable.Range(1, 4).Select(q => $"@[Quarter.{q}]");
}

public record ReportItemMetadata
{
    public ReportItemKind Kind { get; init; }
    public String Column { get; init; } = default!;
    // a group of time (ReportTimeKey); null - a reference
    public TimeGrain? Time { get; init; }
    // the name in SQL and in the data model: a column's own, a time key's without the dot
    internal String Field => Time is { } grain ? $"{Constants.FieldNames.Date}{grain}" : Column;
    public ColumnType DataType { get; init; } = default!;
    // the referenced table: a report shows its Presentation, read from RefSourceName, as everywhere else
    public TableMetadata? Target { get; init; }
    public String? Endpoint { get; init; }
    public Boolean Checked { get; init; }
    public Int32 Order { get; init; }
    public String? Label { get; init; }

    // the header of the item, on the page and in the picks the query sends back (RepInfoSql)
    internal String LocalizeLabel() => Label.Localize() ?? $"@[{Column}]";

    // the name of a group whose reference is empty: written by the query, so no page shows it before a run
    internal String NoDataKey => $"@[{Column}.NoData]";

    // the label of the group's node: a reference's presentation or the bucket's (alias - the joined target)
    internal String NameSql(String row, String alias) => Time is { } grain
        ? ReportTimeKey.Label(grain, $"{row}.[{Field}]")
        : $"isnull({alias}.[{Target!.Presentation}], N'{NoDataKey}')";
}

internal class ReportGrouping
{
    internal List<ReportItemMetadata> Filters { get; }
    internal List<ReportItemMetadata> Grouping { get; }
    internal List<ReportItemMetadata> Data { get; }

    private readonly ReportMetadata _report;
    private readonly TableMetadata _surface;
    private readonly ExpandoObject _prms;

    public ReportGrouping(ReportMetadata report, TableMetadata surface, ExpandoObject prms)
    {
        _prms = prms;
        _report = report;   
        _surface = surface;
        Filters = [.. TypedReportItems(ReportItemKind.Filter)];

        var gparam = GroupParams;
        if (String.IsNullOrEmpty(gparam))
            Grouping = [.. TypedReportItems(ReportItemKind.Grouping).Where(c => c.Checked)];
        else
        {
            var gitems = TypedReportItems(ReportItemKind.Grouping);
            Grouping = [..gparam.Split('!').Join(gitems, x => x, y => y.Column, (x, y) => y)];
        }
        var dparam = DataParams;
        if (String.IsNullOrEmpty(dparam))
            Data = [.. TypedReportItems(ReportItemKind.Data).Where(c => c.Checked)];
        else
        {
            var ditems = TypedReportItems(ReportItemKind.Data);
            Data = [.. dparam.Split('!').Join(ditems, x => x, y => y.Column, (x, y) => y)];
        }
        if (report.Cols is { } cols)
        {
            Cols = CreateItem(cols, ReportItemKind.Grouping);
            Cell = CellParam is { } asked
                ? Enum.GetValues<PivotCell>().Cast<PivotCell?>().FirstOrDefault(c => ReportMetadata.CellName(c!.Value) == asked)
                    ?? throw new InvalidOperationException($"Cell: '{asked}' is not a number of a cell. Known: {String.Join(", ", Enum.GetValues<PivotCell>().Select(ReportMetadata.CellName))}")
                : report.Defaults.Cell;
        }
    }

    // the key a pivot lays across and the number its cells hold; null on every other type
    internal ReportItemMetadata? Cols { get; }
    internal PivotCell? Cell { get; }

    // the browser's text: read here, resolved against the declared items, and nowhere else
    private String? GroupParams => _prms.Get<String>("Group");
    private String? DataParams => _prms.Get<String>("Data");
    private String? CellParam => _prms.Get<String>(CellChoice) is { Length: > 0 } cell ? cell : null;
    internal const String CellChoice = "Cell";

    // the picked groups as resolved - declared names only, so the echo of '?Group=' can be SQL text
    internal String GroupColumns()
        => String.Join("!", Grouping.Select(c => c.Column));

    // the value a row of the surface gives a group: its column, or the bucket of its date
    internal static String KeyOf(ReportItemMetadata c, String alias)
        => c.Time is { } grain ? ReportTimeKey.Bucket(grain, $"{alias}.[{Constants.FieldNames.Date}]") : $"{alias}.[{c.Column}]";

    internal String SimpleFields()
        => String.Join(", ", Grouping.Select(c => $"[{c.Field}]"));

    internal String FieldsWithGrouping()
        => String.Join(", ", Grouping.Select(c => $"[{c.Field}], [{c.Field}Grp] = grouping([{c.Field}])"));

    /* A group and a filter show a reference the way the platform shows one: the target's Presentation, read
     * from RefSourceName - a document's reference view. Read as [Name] of the table, a document (no Name)
     * failed the report and a catalog with another presentation showed what the index does not.
     * A time key is the same object: the bucket's first day as Id, its label as Name.
     */
    internal String ReferenceWithGrouping()
        => String.Join(", ", Grouping.Select((c, ix) => $"[{c.Field}.Id!T{c.Field}!Id] = T.[{c.Field}], [{c.Field}.Name!T{c.Field}!Name] = {c.NameSql("T", $"r{ix + 1}")}, [{c.Field}!!GroupMarker] = T.[{c.Field}Grp]"));

    // every group the report declares, picked or not: a run may pick any of them. A bucket is never empty
    internal IEnumerable<String> NoDataKeys() => TypedReportItems(ReportItemKind.Grouping).Where(c => c.Time == null).Select(c => c.NoDataKey);

    // the keys a time key writes into its label
    internal IEnumerable<String> TimeKeys() => TypedReportItems(ReportItemKind.Grouping).Any(c => c.Time == TimeGrain.Quarter)
        ? ReportTimeKey.QuarterKeys : [];

    internal String ReferenceJoins()
        => String.Join(" ", Grouping.Select((c, ix) => c.Time == null ? $"left join {c.Target!.RefSourceName} r{ix + 1} on T.[{c.Field}] = r{ix + 1}.[Id]" : null).OfType<String>());

    /* The object each filter's RefId points at. One for every report type - it was written twice, in the
     * turnover and the ledger builder. The type stays T{Column}, one per filter, as the page binds it.
     */
    internal String FilterMapsSql()
        => String.Join("\n", Filters.Select(f => $"""
            select [!T{f.Column}!Map] = null, [Id!!Id] = a.[Id], [Name!!Name] = a.[{f.Target!.Presentation}]{SqlBuilder.RefFields(f.Target, "a")}
            from {f.Target.RefSourceName} a
            where a.[Id] = {SqlExtensions.ColumnParam(f.Column)};
            """));

    /* A level before its children; the children of one node by their bucket or their name, as the screen shows
     * it - by the key alone two months listed one level in two orders.
     */
    internal String ReferenceOrderByGrp()
        => String.Join(", ", Grouping.Select(c => $"T.[{c.Field}Grp] desc")
            .Concat(Grouping.Select((c, ix) => c.Time != null ? $"T.[{c.Field}]" : c.NameSql("T", $"r{ix + 1}"))));

    internal String FullDataFields()
        => String.Join(", ", Data.Select(c => $"[Start{c.Column}], [In{c.Column}], [Out{c.Column}], End{c.Column} = [Start{c.Column}] + [In{c.Column}] - [Out{c.Column}]"));

    internal String SqlWhereClause(String alias)
    {
        var where = String.Join(" and ", Filters.Select(c =>
            $"({SqlExtensions.ColumnParam(c.Column)} is null or {alias}.[{c.Column}] = {SqlExtensions.ColumnParam(c.Column)})"));
        if (String.IsNullOrEmpty(where))
            return String.Empty;
        return $" and {where}";
    }

    // a group and the key across the columns are one kind of item: a reference shown by its target, or a bucket
    private ReportItemMetadata CreateItem(String name, ReportItemKind kind)
    {
        // a time key groups and nothing else: it reads the surface's Date
        var time = kind == ReportItemKind.Grouping ? ReportTimeKey.Grain(name) : null;
        var columnName = time == null ? name : Constants.FieldNames.Date;
        // the baseline counts: a ledger's Sum, Acc, CorrAcc are columns of the surface too
        var column = _surface.AllColumns().FirstOrDefault(c => c.Name == columnName)
            ?? throw new InvalidOperationException($"Column '{columnName}' not found in surface '{_surface.Path}'");
        Boolean isChecked = false;
        if (kind == ReportItemKind.Grouping)
            isChecked = _report.Defaults.Groups.Contains(name);
        else if (kind == ReportItemKind.Data)
            isChecked = _report.Defaults.Data.Contains(name);
        return new ReportItemMetadata()
        {
            Kind = kind,
            Column = name,
            Time = time,
            DataType = column.Type,
            Target = time == null && column.IsRef ? column.RefTableCheck.Storage : null,
            // what a filter's picker browses; a group only shows its reference, and a moniker has no address to ask
            Endpoint = kind == ReportItemKind.Filter && column.IsRef ? column.RefTableCheck.Path : null,
            Checked = isChecked
        };
    }

    internal IEnumerable<ReportItemMetadata> TypedReportItems(ReportItemKind kind)
        => kind switch
        {
            ReportItemKind.Grouping => _report.Groups.Select(n => CreateItem(n, kind)),
            ReportItemKind.Data => _report.Data.Select(n => CreateItem(n, kind)),
            ReportItemKind.Filter => _report.Filters.Select(n => CreateItem(n, kind)),
            _ => throw new InvalidOperationException($"Unknown kind {kind}")
        };

    /* The key of a node of the tree, one expression in the main set and in the cross that finds its parent by it:
     * never null (a cross row without a parent is dropped without a word - so concat, not +), unique between levels
     * (a duplicate keeps the first one), with grouping() in it (a 'not specified' leaf and the total over it carry
     * the same values). 'value' and 'grouping' spell a group's value and its marker in the set at hand.
     */
    internal String NodeKey(Func<ReportItemMetadata, String> value, Func<ReportItemMetadata, String> grouping) =>
        $"concat(N'[', {String.Join(", N'|', ", Grouping.Select(g => $"{value(g)}, N':', {grouping(g)}"))}, N']')";

    /* The picks the taskpad offers, one list per axis the type lets the user choose on: the picked ones
     * first in the order picked, then the rest. An axis the type fixes sends no list - its page shows none.
     */
    internal String RepInfoSql(Boolean groups, Boolean data)
    {
        String Info(String name, ReportItemKind kind, List<ReportItemMetadata> picked)
        {
            var rows = picked.Union(TypedReportItems(kind).Except(picked)).Select((c, ix) =>
                $"(N'{c.Column}', N'{c.LocalizeLabel()}', {ix + 1}, {(picked.Any(p => p.Column == c.Column) ? 1 : 0)})");
            return $"""
                select [{name}!TGInfo!Array] = null, Id, [Label], [Order!!RowNumber] = [Order], [Checked] = cast([Checked] as bit)
                from (values
                {String.Join(",\n", rows)}
                ) i(Id, [Label], [Order], [Checked])
                order by [Order];
                """;
        }

        return String.Join("\n\n", new[] {
            groups ? Info("GroupingInfo", ReportItemKind.Grouping, Grouping) : null,
            data ? Info("DataInfo", ReportItemKind.Data, Data) : null
        }.OfType<String>());
    }
}
