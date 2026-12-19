// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;

namespace A2v10.Metadata;

/* A turnover laid across one key: the rows are the groups picked, the columns the values of 'cols' - a dimension
 * or a bucket of time - and a cell is one number of the turnover's node (row, column): start, in, out, net or end
 * of one measure. No number of its own: the rows and the edge column are the turnover of the groups, the cells the
 * same rollup with the key of the columns held - both over one #tmpturn, the start of a bucket by one window
 * (TurnoverReportBuilder.Opening). skill concepts/report, "Ключ у колонках - pivot".
 *
 * Time is dense on both axes: a grid of the keys with rows before @end by every bucket of the period, so a bucket
 * that did not move is a column (a balance carried over, a flow 0) and a row under a key. #tmpturn counts the rows
 * of the surface beside each number (N): a row is shown when one of its cells, the edge included, has a row of the
 * journal behind it - a node above a shown one is shown, a bucket is shown under a shown node. A column of a
 * dimension is a value some shown cell has rows of.
 */
internal sealed class PivotReportBuilder(IServiceProvider serviceProvider, ReportMetadata report, TableMetadata source, AppPlatformId platformId)
    : TurnoverReportBuilder(serviceProvider, report, source, platformId)
{
    private const String Cells = "Cells";
    // the rows of the surface a number is made of, summed beside it in #tmpturn
    private const String Lines = "N";
    // a month by days; the edge column is not counted, 'not specified' is
    internal const Int32 MaxColumns = 31;

    private ReportItemMetadata Cols => _grouping.Cols ?? throw new InvalidOperationException("A pivot has no 'cols'");
    private PivotCell Cell => _grouping.Cell ?? throw new InvalidOperationException("A pivot has no cell picked");
    private ReportItemMetadata Measure => _grouping.Data is [var one] ? one
        : throw new InvalidOperationException($"A pivot shows one measure, asked: '{String.Join('!', _grouping.Data.Select(d => d.Column))}'");
    // read off the file, not the picks: the template is built without a query (ScreenTexts)
    private Boolean TimeAcross => ReportTimeKey.Grain(_report.Cols!) != null;

    internal override IReadOnlyList<ReportChoice> Choices => [
        new(DataChoice, _report.Data, _report.Defaults.Data[0]),
        new(ReportGrouping.CellChoice, [.. Enum.GetValues<PivotCell>().Select(ReportMetadata.CellName)], ReportMetadata.CellName(_report.Defaults.Cell!.Value))
    ];

    protected override String Picked(ReportChoice choice) => choice.Name == DataChoice ? Measure.Column : ReportMetadata.CellName(Cell);

    // the empty value of the key across is a column too, and a quarter its own label
    internal override IEnumerable<String> DataKeys()
    {
        var cols = new ReportGrouping(_report, _source, []).Cols!;
        IEnumerable<String> own = cols.Time switch
        {
            null => [cols.NoDataKey],
            TimeGrain.Quarter => ReportTimeKey.QuarterKeys,
            _ => []
        };
        return base.DataKeys().Concat(own).Distinct();
    }

    internal override String Reading => $"""
        One row per combination of groupBy; its numbers lie across {_report.Cols}. Cells - an element per column, the same columns in every row and in summary: Key - the column (a bucket's first day, or the id of a value; empty - not specified), Name - its label, Value - the number; null - no row of the journal lies behind it (a day of another month), not 0.
        Cell picks the number of a cell: start - the balance at the start of its window, end - at its end, in and out - what came in and went out within it, net = in - out; Data picks the measure.
        Edge - the column beyond the cells: across a key of time with start, the balance at the end of the period, with end at its start; otherwise the sum of the cells.
        A key of time has every bucket of the period, moved or not, in the columns and in the rows under a row shown: a balance carries over, a flow is 0. A row of any other key is there when a row of the journal lies behind one of its numbers, in it or under it.
        """;

    internal override IEnumerable<String> RowNumbers => ["Edge"];

    internal override IEnumerable<String> RowDetails => [Cells];

    internal override IEnumerable<String> SummaryDetails => [Cells];

    /* What heads the cells and which side the edge is on: across time a stock's edge is the balance at the other end
     * of the period - on the left at end, on the right at start - and a flow's, as a dimension's, the total.
     */
    protected override String TemplateProperties => TimeAcross
        ? $"'TRepData.${Cells}Span': cellsSpan, 'TRepData.$EdgeFirst': edgeFirst, 'TRepData.$EdgeLabel': edgeLabel, 'TRoot.$CellLabel': cellLabel"
        : $"'TRepData.${Cells}Span': cellsSpan, 'TRoot.$CellLabel': cellLabel";

    protected override String TemplateFunctions
    {
        get
        {
            var items = new ReportGrouping(_report, _source, []).TypedReportItems(ReportItemKind.Data).ToList();
            var cells = Enum.GetValues<PivotCell>().Select(c => $"{ReportMetadata.CellName(c)}: `{CellLabel(c)}`");
            // the measure only when there is a choice of one: a lone measure is the report's own word
            var measure = items.Count < 2
                ? "return cell[this.Filter.Cell] || '';"
                : $"const data = {{ {String.Join(", ", items.Select(d => $"{d.Column}: `{d.LocalizeLabel()}`"))} }};\n    return `${{cell[this.Filter.Cell] || ''}}, ${{(data[this.Filter.Data] || '').toLowerCase()}}`;";
            var edges = TimeAcross ? """
                function edgeFirst() {
                    return this.$root.Filter.Cell === 'end';
                }
                function edgeLabel() {
                    const edge = { start: `@[TurnOver.End]`, end: `@[TurnOver.Start]` };
                    return edge[this.$root.Filter.Cell] || `@[Total]`;
                }
                """ : String.Empty;
            return $$"""
                function cellsSpan() {
                    return (this.{{Cells}} || []).length;
                }
                {{edges}}
                function cellLabel() {
                    const cell = { {{String.Join(", ", cells)}} };
                    {{measure}}
                }
                """;
        }
    }

    /* The page and the template name a number of a cell by one key: what the cell holds, a noun alone - the
     * header of the cells and a radio of the tab, where no measure stands above it; the short TurnOver.Start/End
     * head a column under a measure.
     */
    internal static String CellLabel(PivotCell cell) => cell switch
    {
        PivotCell.Start => "@[Pivot.Start]",
        PivotCell.In => "@[TurnOver.In]",
        PivotCell.Out => "@[TurnOver.Out]",
        PivotCell.End => "@[Pivot.End]",
        PivotCell.Net => "@[Pivot.Net]",
        _ => throw new InvalidOperationException($"Unknown cell {cell}")
    };

    // a number of a node of the rollup, the row's alias 'a'
    private static String Number(PivotCell cell, String a, String f) => cell switch
    {
        PivotCell.Start => $"{a}.[Start{f}]",
        PivotCell.In => $"{a}.[In{f}]",
        PivotCell.Out => $"{a}.[Out{f}]",
        PivotCell.Net => $"{a}.[In{f}] - {a}.[Out{f}]",
        PivotCell.End => $"{a}.[Start{f}] + {a}.[In{f}] - {a}.[Out{f}]",
        _ => throw new InvalidOperationException($"Unknown cell {cell}")
    };

    // the rows of the journal behind that number: before the window, in, out, any movement, all before its end
    private static String LinesOf(PivotCell cell, String a) => cell switch
    {
        PivotCell.Start => $"{a}.[Start{Lines}]",
        PivotCell.In => $"{a}.[In{Lines}]",
        PivotCell.Out => $"{a}.[Out{Lines}]",
        PivotCell.Net => $"{a}.[In{Lines}] + {a}.[Out{Lines}]",
        PivotCell.End => $"{a}.[Start{Lines}] + {a}.[In{Lines}] + {a}.[Out{Lines}]",
        _ => throw new InvalidOperationException($"Unknown cell {cell}")
    };

    protected override String CreateBodySql()
    {
        var measure = Measure.Field;
        var cell = Cell;
        var cols = Cols;
        var groups = _grouping.Grouping;
        List<ReportItemMetadata> items = [.. groups, cols];
        var keys = items.Where(g => g.Time == null).ToList();
        var times = items.Where(g => g.Time != null).ToList();
        var groupTimes = groups.Where(g => g.Time != null).ToList();
        var where = _grouping.SqlWhereClause("j");
        var timeAcross = cols.Time != null;
        List<TurnNumber> numbers = [.. MeasureNumbers(), new(Lines, "int", "count(*)",
            $"sum(case when j.[{Dir}] = 1 then 1 else 0 end)", $"sum(case when j.[{Dir}] = -1 then 1 else 0 end)")];

        // across time the edge is the other end of the period for a stock, and its rows are all before the end
        var edge = !timeAcross ? cell : cell switch { PivotCell.Start => PivotCell.End, PivotCell.End => PivotCell.Start, _ => cell };
        var rowLines = timeAcross && cell is PivotCell.Start or PivotCell.End ? PivotCell.End : cell;

        // the width of time is known from the period; a dimension's is counted below, before the result
        var timeWidth = cols.Time is { } grain ? $"""
            if @Run = 1 and datediff({grain.ToString().ToLowerInvariant()}, @From, @To) + 1 > {MaxColumns}
                {SqlExtensions.UserError("Report.Error.TooWide", $"N'(' + cast(datediff({grain.ToString().ToLowerInvariant()}, @From, @To) + 1 as nvarchar(10)) + N' > {MaxColumns})'")}
            """ : String.Empty;

        /* Every key with rows before @end by every bucket of the period, at the finest grain picked: the coarser
         * buckets of a day are its own, so a day of March never meets February.
         */
        String GridRows()
        {
            if (times.Count == 0)
                return String.Empty;
            var finest = times.Min(t => t.Time!.Value);
            var next = ReportTimeKey.End(finest, "C.[Day]");
            var buckets = List(times.Select(t => $"[{t.Field}] = {ReportTimeKey.Bucket(t.Time!.Value, "C.[Day]")}"));
            var rest = keys.Count == 0
                ? $"""
                    from (select distinct {buckets} from C) b
                    where @Run = 1
                    option (maxrecursion 0)
                    """
                : $"""
                    from (select distinct {List(keys.Select(g => $"[{g.Field}] = {ReportGrouping.KeyOf(g, "j")}"))} from {_source.SqlTableName} j where @Run = 1 and j.[Date] < @end{where}) k
                        cross join (select distinct {buckets} from C) b
                    option (maxrecursion 0)
                    """;
            return $"""
                with C([Day]) as (
                    select {ReportTimeKey.Bucket(finest, "@From")}
                    union all
                    select {next} from C where {next} < @end
                )
                {Insert(Groups(keys, g => $"k.[{g.Field}]").Concat(Groups(times, g => $"b.[{g.Field}]")).Concat(Zeros(numbers)), rest)}
                """;
        }

        String Sums() => List(numbers.Select(n => $"[Start{n.Field}] = sum([Start{n.Field}]), [In{n.Field}] = sum([In{n.Field}]), [Out{n.Field}] = sum([Out{n.Field}])"));
        // a count adds what came in and what went out: both are rows behind the start of the next bucket
        String Moved(TurnNumber n) => n.Field == Lines ? $"R.[In{n.Field}] + R.[Out{n.Field}]" : $"R.[In{n.Field}] - R.[Out{n.Field}]";
        String Openings(IEnumerable<String> partition, IReadOnlyList<String> order, String? fixedWhen) =>
            List(numbers.Select(n => $"[Start{n.Field}] = {Opening(n.Field, Moved(n), partition, order, fixedWhen)}, [In{n.Field}] = R.[In{n.Field}], [Out{n.Field}] = R.[Out{n.Field}]"));
        var groupFields = List(groups.Select(g => $"R.[{g.Field}], R.[{g.Field}Grp]"));
        var markers = groups.Select(g => $"R.[{g.Field}Grp]").ToList();
        var groupKeys = groups.Where(g => g.Time == null).Select(g => $"R.[{g.Field}]").ToList();
        var groupFixed = groupTimes.Count == 0 ? null : String.Join(" or ", groupTimes.Select(t => $"R.[{t.Field}Grp] = 0"));

        // a time key fixed and empty is the balance at @From, not a bucket
        var atFrom = String.Join(" or ", groupTimes.Select(t => $"T.[{t.Field}Grp] = 0 and T.[{t.Field}] is null"));
        var lines = atFrom.Length == 0
            ? $"case when {LinesOf(rowLines, "T")} > 0 then 1 else 0 end"
            : $"case when {atFrom} then 0 when {LinesOf(rowLines, "T")} > 0 then 1 else 0 end";

        /* A node with a key at the bottom is shown when a row of its subtree has rows behind it; a bucket, when the
         * node above it is shown; the total always. The subtree of the node of level j is its partition by the
         * values and the markers of the first j groups.
         */
        String Subtree(Int32 level) => $"max(T.[Lines]) over (partition by {List(groups.Take(level).SelectMany(g => new[] { $"T.[{g.Field}]", $"T.[{g.Field}Grp]" }))})";
        var levels = Enumerable.Range(1, groups.Count).Reverse().Select(k =>
        {
            var key = Enumerable.Range(1, k).LastOrDefault(j => groups[j - 1].Time == null);
            return $"when T.[{groups[k - 1].Field}Grp] = 0 then {(key == 0 ? "1" : Subtree(key))}";
        });
        var shown = $"case {(atFrom.Length == 0 ? String.Empty : $"when {atFrom} then 0 ")}{String.Join(" ", levels)} else 1 end";

        var node = _grouping.NodeKey(g => $"T.[{g.Field}]", g => $"T.[{g.Field}Grp]");
        var crossPartition = groupKeys.Concat(timeAcross ? [] : [$"R.[{cols.Field}]"]).Concat(markers);
        List<String> crossOrder = [.. groupTimes.Select(t => $"R.[{t.Field}]"), .. timeAcross ? [$"R.[{cols.Field}]"] : Array.Empty<String>()];
        // the bucket across is held in every row of the cross; else a bucket of the rows decides
        var crossFixed = timeAcross ? null : groupFixed;
        var emit = timeAcross ? $"T.[{cols.Field}] is not null" : $"{LinesOf(cell, "T")} > 0";

        var colsJoin = cols.Time == null ? $" left join {cols.Target!.RefSourceName} r on k.[{cols.Field}] = r.[Id]" : String.Empty;
        var colKey = cols.Time == null ? $"isnull(cast(k.[{cols.Field}] as nvarchar(255)), N'')" : $"k.[{cols.Field}]";
        var colOrder = cols.Time == null ? cols.NameSql("k", "r") : $"k.[{cols.Field}]";
        var dimensionWidth = cols.Time != null ? String.Empty : $"""
            declare @columns int = (select count(distinct c.[{cols.Field}]) + max(case when c.[{cols.Field}] is null then 1 else 0 end) from #cells c);
            if @Run = 1 and @columns > {MaxColumns}
                {SqlExtensions.UserError("Report.Error.TooWide", $"N'(' + cast(@columns as nvarchar(10)) + N' > {MaxColumns})'")}
            """;

        return $"""
        {timeWidth}

        {TurnRowsSql(items, numbers)}

        {GridRows()}

        -- the rows: the turnover of the groups, its node the edge column
        drop table if exists #pivot;
        with R as (
            select {_grouping.FieldsWithGrouping()}, {Sums()}
            from #tmpturn
            where @Run = 1
            group by rollup({_grouping.SimpleFields()})
        ),
        T as (
            select {groupFields}, {Openings(groupKeys.Concat(markers), [.. groupTimes.Select(t => $"R.[{t.Field}]")], groupFixed)}
            from R
        ),
        U as (
            select T.*, [Lines] = {lines}
            from T
        )
        select {List(groups.Select(g => $"T.[{g.Field}], T.[{g.Field}Grp]"))},
            [Id] = {node}, [Edge] = {Number(edge, "T", measure)}, [Shown] = {shown}
        into #pivot
        from U T;

        -- the cells: the same rollup with the key across held
        drop table if exists #cells;
        with R as (
            select [{cols.Field}], {_grouping.FieldsWithGrouping()}, {Sums()}
            from #tmpturn
            where @Run = 1
            group by [{cols.Field}], rollup({_grouping.SimpleFields()})
        ),
        T as (
            select R.[{cols.Field}], {groupFields}, {Openings(crossPartition, crossOrder, crossFixed)}
            from R
        )
        select [{cols.Field}] = T.[{cols.Field}], [Value] = {Number(cell, "T", measure)}, [ParentId] = p.[Id]
        into #cells
        from T inner join #pivot p on p.[Id] = {node} and p.[Shown] = 1
        where {emit};

        {dimensionWidth}

        select [RepData!TRepData!Group] = null, [Id!!Id] = T.[Id],
            {_grouping.ReferenceWithGrouping()},
            T.[Edge], [{Cells}!T{Cells}!CrossArray] = null,
            [Items!TRepData!Items] = null
        from #pivot T
            {_grouping.ReferenceJoins()}
        where @Run = 1 and T.[Shown] = 1
        order by {_grouping.ReferenceOrderByGrp()};

        -- every column on every row, Value null where no number lies: the reader's own filler would key a date by the culture and name nothing
        select [!T{Cells}!CrossArray] = null, [Key!!Key] = {colKey}, [Name] = {cols.NameSql("k", "r")}, [Value] = c.[Value],
            [!TRepData.{Cells}!ParentId] = p.[Id]
        from #pivot p
            cross join (select distinct [{cols.Field}] from #cells) k
            left join #cells c on c.[ParentId] = p.[Id] and (c.[{cols.Field}] = k.[{cols.Field}] or c.[{cols.Field}] is null and k.[{cols.Field}] is null){colsJoin}
        where @Run = 1 and p.[Shown] = 1
        order by {colOrder}, p.[Id];
        """;
    }
}
