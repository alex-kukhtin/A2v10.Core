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

    protected override String CreateBodySql()
    {
        var groups = _grouping.Grouping;
        var keys = groups.Where(g => g.Time == null).ToList();
        var times = groups.Where(g => g.Time != null).ToList();
        var data = _grouping.Data;
        var dir = _source.AllColumns().Single(c => c.Type == ColumnType.Direction).Name;
        var where = _grouping.SqlWhereClause("j");

        String List(IEnumerable<String> items) => String.Join(", ", items);
        String Keys(IEnumerable<ReportItemMetadata> items) => List(items.Select(g => $"[{g.Field}] = {ReportGrouping.KeyOf(g, "j")}"));
        String GroupBy(IEnumerable<ReportItemMetadata> items) => items.Any() ? $"group by {List(items.Select(g => ReportGrouping.KeyOf(g, "j")))}" : String.Empty;
        // an empty key is a key too: 'not specified' is a node
        String Equal(String left, String right) => $"({left} = {right} or {left} is null and {right} is null)";

        // an insert by position: the columns and the values from one list, so the two cannot part
        String Insert(IEnumerable<(String Column, String Value)> columns, String rest) => $"""
            insert into #tmpturn({List(columns.Select(c => $"[{c.Column}]"))})
            select {List(columns.Select(c => c.Value))}
            {rest};
            """;
        IEnumerable<(String, String)> Numbers(Func<ReportItemMetadata, String> start, Func<ReportItemMetadata, String> @in, Func<ReportItemMetadata, String> @out) =>
            data.SelectMany(d => new[] { ($"Start{d.Field}", start(d)), ($"In{d.Field}", @in(d)), ($"Out{d.Field}", @out(d)) });
        IEnumerable<(String, String)> Groups(IEnumerable<ReportItemMetadata> items, Func<ReportItemMetadata, String> value) =>
            items.Select(g => (g.Field, value(g)));

        var startRows = Insert(
            Groups(keys, g => ReportGrouping.KeyOf(g, "j")).Concat(Numbers(d => $"sum(j.[{d.Column}] * j.[{dir}])", _ => "0", _ => "0")),
            $"""
            from {_source.SqlTableName} j
            where @Run = 1 and j.[Date] < @From{where}
            {GroupBy(keys)}
            having count(*) > 0
            """);

        var movementRows = Insert(
            Groups(groups, g => ReportGrouping.KeyOf(g, "j")).Concat(Numbers(_ => "0",
                d => $"sum(case when j.[{dir}] = 1 then j.[{d.Column}] else 0 end)",
                d => $"sum(case when j.[{dir}] = -1 then j.[{d.Column}] else 0 end)")),
            $"""
            from {_source.SqlTableName} j
            where @Run = 1 and j.[Date] >= @From and j.[Date] < @end{where}
            {GroupBy(groups)}
            """);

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
                Groups(keys, g => $"k.[{g.Field}]").Concat(Groups(times, g => $"b.[{g.Field}]")).Concat(Numbers(_ => "0", _ => "0", _ => "0")),
                $"""
                from (select distinct {Keys(keys)} from {_source.SqlTableName} j where @Run = 1 and j.[Date] < @end{where}) k
                    cross join (select distinct {Keys(times)} from {_source.SqlTableName} j where @Run = 1 and j.[Date] >= @From and j.[Date] < @end{where}) b
                where {String.Join("\n    and ", Levels())}
                """);
        }

        var markers = List(groups.Select(g => $"R.[{g.Field}Grp]"));
        var timeFixed = String.Join(" or ", times.Select(t => $"R.[{t.Field}Grp] = 0"));
        var partition = List(keys.Select(g => $"R.[{g.Field}]").Append(markers));
        String Start(ReportItemMetadata d) => times.Count == 0
            ? $"R.[Start{d.Field}]"
            : $"""
                case when {timeFixed}
                    then isnull(sum(R.[Start{d.Field}] + R.[In{d.Field}] - R.[Out{d.Field}]) over (partition by {partition} order by {List(times.Select(t => $"R.[{t.Field}]"))} rows between unbounded preceding and 1 preceding), 0)
                    else R.[Start{d.Field}] end
                """;
        // a time key fixed and empty is the balance at @From, not a bucket
        var shown = String.Concat(times.Select(t => $" and (T.[{t.Field}Grp] = 1 or T.[{t.Field}] is not null)"));

        return $"""
        drop table if exists #tmpturn;
        create table #tmpturn({List(groups.Select(g => CreateField(g)).Concat(data.SelectMany(d => new[] { CreateField(d, "Start"), CreateField(d, "In"), CreateField(d, "Out") })))});

        {startRows}

        {movementRows}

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
                {List(data.Select(d => $"[Start{d.Field}] = {Start(d)}, [In{d.Field}] = R.[In{d.Field}], [Out{d.Field}] = R.[Out{d.Field}]"))}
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
