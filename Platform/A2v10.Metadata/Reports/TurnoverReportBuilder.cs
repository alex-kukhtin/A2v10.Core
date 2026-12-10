// Copyright © 2025 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Linq;
using System.Collections.Generic;

namespace A2v10.Metadata;

internal class TurnoverReportBuilder(IServiceProvider serviceProvider, ReportMetadata report, TableMetadata source, AppPlatformId platformId)
    : BaseReportBuilder(serviceProvider, report, source, platformId)
{
    static readonly String[] _forms = ["Start", "In", "Out", "End"];

    // the query names an empty group by its key (ReferenceWithGrouping)
    internal override IEnumerable<String> DataKeys() => new ReportGrouping(_report, _source, []).NoDataKeys();

    internal override String Reading => """
        One row per combination of groupBy. Each measure comes four ways: Start<M> before the period, In<M> and Out<M> within it, End<M> = Start + In - Out.
        The balance on a date: Period with To alone, read End<M>.
        """;

    internal override IEnumerable<String> RowNumbers => _grouping.Data.SelectMany(d => _forms.Select(f => $"{f}{d.Column}"));

    protected override String CreateBodySql()
    {
        IEnumerable<String> createTempTableFeilds()
        {
            foreach (var f in _grouping.Filters.Union(_grouping.Grouping).Distinct(Comparers.ReportItemMetadata))
                yield return CreateField(f);
            foreach (var f in _grouping.Data)
            {
                yield return CreateField(f, "Start");
                yield return CreateField(f, "In");
                yield return CreateField(f, "Out");
            }
        }

        return $"""
        drop table if exists #tmpturn;
        create table #tmpturn({String.Join(',', createTempTableFeilds())});

        insert into #tmpturn({_grouping.SimpleFields()}, {_grouping.SimpleDataFields()})
        select {_grouping.SelectFields("j")},
            {_grouping.InsertIntoDataFields("j")}
        from {_source.SqlTableName} j
        where @Run = 1 and [Date] < @end
            {_grouping.SqlWhereClause("j")}
        group by {_grouping.SelectFields("j")};

        -- Main Select
        with T as (
            select
                {_grouping.FieldsWithGrouping()},
                {_grouping.AggregateDataFields()}
            from #tmpturn
            where @Run = 1
            group by rollup({_grouping.SimpleFields()})
        )
        select [RepData!TRepData!Group] = null,
            {_grouping.ReferenceWithGrouping()},
            {_grouping.FullDataFields()},
            [Items!TRepData!Items] = null
        from T
            {_grouping.ReferenceJoins()}
        where @Run = 1
        order by {_grouping.ReferenceOrderByGrp()};
        """;
    }
}
