// Copyright © 2025 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Linq;
using System.Collections.Generic;

namespace A2v10.Metadata;

/* The balance before the period, what came in and went out within it, the balance after - per node of the
 * picked groups. A time key (Date.<grain>) gives each node a window: a bucket where the key is in the node's
 * groups, the period where it is not; skill concepts/report, "Період".
 *
 * The rows of the surface are summed into #tmpturn twice: a row per key with the balance before @From and no
 * bucket, and a row per key and bucket with the movement of the period. The rollup sums both; In and Out add
 * up along any group, the start does not add up along time - so a node with a bucket takes the start of its
 * partition (the same keys, the same groups rolled up) plus the movement of the buckets before its own: the
 * row without a bucket sorts first and carries the balance at @From. That row is a node of no bucket and is
 * not shown. The edges of the period cut the outer buckets by themselves: before @From is the start.
 *
 * Under a bucket a node is shown whether it moved or not: its children are those the turnover of the window
 * would show - a key with rows before the window ends; a bucket, with movement in it. So a key under a time
 * key is dense (an item with a balance and no movement in March is under March) and a bucket under a key is
 * not (an item's months are those it moved in: the ladder holds by itself). The dense rows are zeros.
 */
internal class TurnoverReportBuilder(IServiceProvider serviceProvider, ReportMetadata report, TableMetadata source, AppPlatformId platformId)
    : BaseReportBuilder(serviceProvider, report, source, platformId)
{
    static readonly String[] _forms = ["Start", "In", "Out", "End"];

    // the query names an empty group by its key (ReferenceWithGrouping), and a quarter by its own
    internal override IEnumerable<String> DataKeys()
    {
        var all = new ReportGrouping(_report, _source, []);
        return all.NoDataKeys().Concat(all.TimeKeys());
    }

    internal override String Reading => """
        One row per combination of groupBy. Each measure comes four ways: Start<M> before the period, In<M> and Out<M> within it, End<M> = Start + In - Out.
        The balance on a date: Period with To alone, read End<M>.
        A group Date.Day, Date.Month, Date.Quarter or Date.Year cuts the period into buckets: Id - the first day, Name - the label. With one in the row, Start<M> and End<M> are the balance at the edges of the bucket, cut by the period, In<M> and Out<M> the movement within it.
        Under a bucket every key with a balance is a row, moved or not. A bucket under a key is there only when the key moved in it: a missing one kept the balance of the one before.
        """;

    internal override IEnumerable<String> RowNumbers => _grouping.Data.SelectMany(d => _forms.Select(f => $"{f}{d.Column}"));

    // the sign of a row of the surface: what came in, what went out
    protected String Dir => _source.AllColumns().Single(c => c.Type == ColumnType.Direction).Name;

    protected static String List(IEnumerable<String> items) => String.Join(", ", items);

    // an insert by position: the columns and the values from one list, so the two cannot part
    protected static String Insert(IEnumerable<(String Column, String Value)> columns, String rest) => $"""
        insert into #tmpturn({List(columns.Select(c => $"[{c.Column}]"))})
        select {List(columns.Select(c => c.Value))}
        {rest};
        """;

    protected static IEnumerable<(String, String)> Groups(IEnumerable<ReportItemMetadata> items, Func<ReportItemMetadata, String> value) =>
        items.Select(g => (g.Field, value(g)));

    /* A number #tmpturn sums three ways - before @From, in and out within the period - and its type: a measure of
     * the surface, or what a type adds to it (a count of rows, PivotReportBuilder).
     */
    protected sealed record TurnNumber(String Field, String SqlType, String Start, String In, String Out);

    protected IEnumerable<TurnNumber> MeasureNumbers() => _grouping.Data.Select(d => new TurnNumber(d.Field, SqlType(d),
        $"sum(j.[{d.Column}] * j.[{Dir}])",
        $"sum(case when j.[{Dir}] = 1 then j.[{d.Column}] else 0 end)",
        $"sum(case when j.[{Dir}] = -1 then j.[{d.Column}] else 0 end)"));

    protected static IEnumerable<(String, String)> Zeros(IEnumerable<TurnNumber> numbers) =>
        numbers.SelectMany(n => new[] { ($"Start{n.Field}", "0"), ($"In{n.Field}", "0"), ($"Out{n.Field}", "0") });

    /* #tmpturn over the items picked: a row per key with the balance before @From and no bucket, a row per key and
     * bucket with the movement of the period.
     */
    protected String TurnRowsSql(IReadOnlyList<ReportItemMetadata> items, IReadOnlyList<TurnNumber> numbers)
    {
        var keys = items.Where(g => g.Time == null).ToList();
        var where = _grouping.SqlWhereClause("j");
        String GroupBy(IEnumerable<ReportItemMetadata> list) => list.Any() ? $"group by {List(list.Select(g => ReportGrouping.KeyOf(g, "j")))}" : String.Empty;

        var startRows = Insert(
            Groups(keys, g => ReportGrouping.KeyOf(g, "j")).Concat(numbers.SelectMany(n => new[] { ($"Start{n.Field}", n.Start), ($"In{n.Field}", "0"), ($"Out{n.Field}", "0") })),
            $"""
            from {_source.SqlTableName} j
            where @Run = 1 and j.[Date] < @From{where}
            {GroupBy(keys)}
            having count(*) > 0
            """);

        var movementRows = Insert(
            Groups(items, g => ReportGrouping.KeyOf(g, "j")).Concat(numbers.SelectMany(n => new[] { ($"Start{n.Field}", "0"), ($"In{n.Field}", n.In), ($"Out{n.Field}", n.Out) })),
            $"""
            from {_source.SqlTableName} j
            where @Run = 1 and j.[Date] >= @From and j.[Date] < @end{where}
            {GroupBy(items)}
            """);

        return $"""
            drop table if exists #tmpturn;
            create table #tmpturn({List(items.Select(g => CreateField(g)).Concat(numbers.SelectMany(n => new[] { $"[Start{n.Field}] {n.SqlType}", $"[In{n.Field}] {n.SqlType}", $"[Out{n.Field}] {n.SqlType}" })))});

            {startRows}

            {movementRows}
            """;
    }

    /* The start of a node of the rollup R: a node with a bucket takes the start of its partition (the same keys,
     * the same groups rolled up) plus the movement of the buckets before its own; 'moved' is that movement of a row.
     * 'fixedWhen' - when a node has a bucket; null - it always has one.
     */
    protected static String Opening(String field, String moved, IEnumerable<String> partition, IReadOnlyList<String> order, String? fixedWhen)
    {
        if (order.Count == 0)
            return $"R.[Start{field}]";
        var window = $"isnull(sum(R.[Start{field}] + {moved}) over (partition by {List(partition)} order by {List(order)} rows between unbounded preceding and 1 preceding), 0)";
        return fixedWhen == null ? window : $"""
            case when {fixedWhen}
                then {window}
                else R.[Start{field}] end
            """;
    }

    protected override String CreateBodySql()
    {
        var groups = _grouping.Grouping;
        var keys = groups.Where(g => g.Time == null).ToList();
        var times = groups.Where(g => g.Time != null).ToList();
        var data = _grouping.Data;
        var where = _grouping.SqlWhereClause("j");
        List<TurnNumber> numbers = [.. MeasureNumbers()];

        String Keys(IEnumerable<ReportItemMetadata> items) => List(items.Select(g => $"[{g.Field}] = {ReportGrouping.KeyOf(g, "j")}"));
        // an empty key is a key too: 'not specified' is a node
        String Equal(String left, String right) => $"({left} = {right} or {left} is null and {right} is null)";

        /* A key below a time key: every key with rows before the window of its node ends, under every bucket that
         * moved within the node above it. Checked level by level, as the tree is read from the top.
         */
        String DenseRows()
        {
            var below = groups.Select((g, ix) => (g, ix)).Where(x => x.g.Time == null && groups.Take(x.ix).Any(a => a.Time != null)).ToList();
            if (below.Count == 0)
                return String.Empty;
            IEnumerable<String> Levels()
            {
                for (var ix = 0; ix < groups.Count; ix++)
                {
                    var above = groups.Take(ix).ToList();
                    var keysAbove = above.Where(a => a.Time == null).Select(a => Equal($"j.[{a.Column}]", $"k.[{a.Field}]"));
                    if (groups[ix].Time != null)
                    {
                        var buckets = above.Append(groups[ix]).Where(a => a.Time != null).Select(a => $"{ReportGrouping.KeyOf(a, "j")} = b.[{a.Field}]");
                        yield return $"""
                            exists(select 1 from {_source.SqlTableName} j where j.[Date] >= @From and j.[Date] < @end{where}
                                and {String.Join(" and ", keysAbove.Concat(buckets))})
                            """;
                    }
                    else if (above.Any(a => a.Time != null))
                    {
                        var ends = above.Where(a => a.Time != null).Select(a => $"({ReportTimeKey.End(a.Time!.Value, $"b.[{a.Field}]")})");
                        yield return $"""
                            exists(select 1 from {_source.SqlTableName} j where j.[Date] < (select min(e) from (values (@end), {List(ends)}) v(e)){where}
                                and {String.Join(" and ", keysAbove.Append(Equal($"j.[{groups[ix].Column}]", $"k.[{groups[ix].Field}]")))})
                            """;
                    }
                }
            }
            return Insert(
                Groups(keys, g => $"k.[{g.Field}]").Concat(Groups(times, g => $"b.[{g.Field}]")).Concat(Zeros(numbers)),
                $"""
                from (select distinct {Keys(keys)} from {_source.SqlTableName} j where @Run = 1 and j.[Date] < @end{where}) k
                    cross join (select distinct {Keys(times)} from {_source.SqlTableName} j where @Run = 1 and j.[Date] >= @From and j.[Date] < @end{where}) b
                where {String.Join("\n    and ", Levels())}
                """);
        }

        var markers = groups.Select(g => $"R.[{g.Field}Grp]");
        var timeFixed = String.Join(" or ", times.Select(t => $"R.[{t.Field}Grp] = 0"));
        var partition = keys.Select(g => $"R.[{g.Field}]").Concat(markers);
        List<String> order = [.. times.Select(t => $"R.[{t.Field}]")];
        // a time key fixed and empty is the balance at @From, not a bucket
        var shown = String.Concat(times.Select(t => $" and (T.[{t.Field}Grp] = 1 or T.[{t.Field}] is not null)"));

        return $"""
        {TurnRowsSql(groups, numbers)}

        {DenseRows()}

        -- Main Select
        with R as (
            select
                {_grouping.FieldsWithGrouping()},
                {List(data.Select(d => $"[Start{d.Field}] = sum([Start{d.Field}]), [In{d.Field}] = sum([In{d.Field}]), [Out{d.Field}] = sum([Out{d.Field}])"))}
            from #tmpturn
            where @Run = 1
            group by rollup({_grouping.SimpleFields()})
        ),
        T as (
            select {List(groups.Select(g => $"R.[{g.Field}], R.[{g.Field}Grp]"))},
                {List(data.Select(d => $"[Start{d.Field}] = {Opening(d.Field, $"R.[In{d.Field}] - R.[Out{d.Field}]", partition, order, timeFixed)}, [In{d.Field}] = R.[In{d.Field}], [Out{d.Field}] = R.[Out{d.Field}]"))}
            from R
        )
        select [RepData!TRepData!Group] = null,
            {_grouping.ReferenceWithGrouping()},
            {_grouping.FullDataFields()},
            [Items!TRepData!Items] = null
        from T
            {_grouping.ReferenceJoins()}
        where @Run = 1{shown}
        order by {_grouping.ReferenceOrderByGrp()};
        """;
    }
}
