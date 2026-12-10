// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;

namespace A2v10.Metadata;

/* The turnover of one account, broken down by the analytics of its legs: a tree of the groups picked,
 * each node with its opening balance, its debit and credit turnover - in total and by the corresponding
 * account - and its closing balance. The account is a filter of the type, required (ReportMetadata).
 *
 * Every node lays out its own pair: the split grain and the rollup first, the layout by NormalBalance
 * per grain, then the sum per node. Laid out after the rollup (as a trial balance is), a split account
 * grouped by anything but its SplitBy would net one object's debt against another's advance; laid out
 * once and rolled up, Both and Split would not match the trial balance. So the total row is the
 * account's row of the trial balance, and below an account kept by sign children need not add up to
 * their parent - which is true.
 *
 * The cross is the turnover by the corresponding account, two sets (debit, credit) on every level of
 * the tree, read from the legs of the period that have another side: a one-sided leg (an opening
 * balance, an off-balance account) has no correspondence, and the total of the row is the main set's.
 */
internal class AccountTurnoverReportBuilder(IServiceProvider serviceProvider, ReportMetadata report, TableMetadata source, AppPlatformId platformId)
    : LedgerReportBuilder(serviceProvider, report, source, platformId)
{
    // the query names an empty group by its key (ReferenceWithGrouping)
    internal override IEnumerable<String> DataKeys() => new ReportGrouping(_report, _source, []).NoDataKeys();

    internal override String Reading => """
        The legs of one account (the filter Acc), one row per combination of groupBy. DtStart, CtStart - the balance before the period; DtSum, CtSum - the debit and the credit turnover within it; DtEnd, CtEnd - the balance at its end.
        DtCross, CtCross - the debit and the credit turnover by the corresponding account: Key is that account, Sum the turnover. A leg with no other side (an opening balance, an off-balance account) is in DtSum and CtSum and in no Key.
        A balance lies on the side the account keeps it: a minus in a debit column is an error in the books, not a credit balance. An account kept on both sides lays out every row by its own sign, so the rows need not add up to the summary.
        The summary is the account's row of the trial balance.
        """;

    internal override IEnumerable<String> RowNumbers => ["DtStart", "CtStart", "DtSum", "CtSum", "DtEnd", "CtEnd"];

    internal override IEnumerable<String> RowDetails => [DtCross, CtCross];

    private const String DtCross = "DtCross";
    private const String CtCross = "CtCross";

    // the header over a side's turnover spans its corresponding accounts and its total
    protected override String TemplateProperties => $"'TRepData.${DtCross}Span': dtCrossSpan, 'TRepData.${CtCross}Span': ctCrossSpan";

    protected override String TemplateFunctions => $$"""
        function dtCrossSpan() {
            return (this.{{DtCross}} || []).length + 1;
        }
        function ctCrossSpan() {
            return (this.{{CtCross}} || []).length + 1;
        }
        """;

    /* The key of a node, one expression in the main set and in the cross that finds its parent by it:
     * never null (a cross row without a parent is dropped without a word - so concat, not +), unique
     * between levels (a duplicate keeps the first one), with grouping() in it (a 'not specified' leaf
     * and the total over it carry the same values).
     */
    private String NodeKey(Func<String, String> value, Func<String, String> grouping) =>
        $"concat(N'[', {String.Join(", N'|', ", _grouping.Grouping.Select(g => $"{value(g.Column)}, N':', {grouping(g.Column)}"))}, N']')";

    protected override String CreateBodySql()
    {
        var sum = Constants.FieldNames.Sum;
        var inOut = Constants.FieldNames.InOut;
        var corrAcc = Constants.FieldNames.CorrAcc;
        var groups = _grouping.Grouping.Select(g => g.Column).ToList();
        var (apply, splitBy) = SplitGrain();
        var where = $"@Run = 1 and j.[Date] < @end{_grouping.SqlWhereClause("j")}";
        var rollup = $"rollup({String.Join(", ", groups.Select(g => $"j.[{g}]"))})";
        var nodeColumns = String.Join(", ", groups.Select(g => $"R.[{g}], R.[{g}Grp]"));

        String Cross(String name, Int32 side) => $"""
            select [!T{name}!CrossArray] = null, [Key!!Key] = j.[{corrAcc}], [Sum] = sum(j.[{sum}]),
                [!TRepData.{name}!ParentId] = {NodeKey(g => $"j.[{g}]", g => $"grouping(j.[{g}])")}
            from {_source.SqlTableName} j
            where {where} and j.[Date] >= @From and j.[{inOut}] = {side} and j.[{corrAcc}] is not null
            group by j.[{corrAcc}], {rollup}
            order by j.[{corrAcc}];
            """;

        return $"""
        with R as (
            select {String.Join(", ", groups.Select(g => $"j.[{g}], [{g}Grp] = grouping(j.[{g}])"))},
                [Start] = sum(case when j.[Date] < @From then j.[{sum}] * j.[{inOut}] else 0 end),
                [DtSum] = sum(case when j.[Date] >= @From and j.[{inOut}] = 1 then j.[{sum}] else 0 end),
                [CtSum] = sum(case when j.[Date] >= @From and j.[{inOut}] = -1 then j.[{sum}] else 0 end),
                [End] = sum(j.[{sum}] * j.[{inOut}])
            from {_source.SqlTableName} j{apply}
            where {where}
            group by {rollup}{splitBy}
        ),
        T as (
            select {nodeColumns},
                [DtStart] = sum({Debit("R.[Start]")}),
                [CtStart] = sum({Credit("R.[Start]")}),
                [DtSum] = sum(R.[DtSum]), [CtSum] = sum(R.[CtSum]),
                [DtEnd] = sum({Debit("R.[End]")}),
                [CtEnd] = sum({Credit("R.[End]")})
            from R inner join {ChartTableName} a on a.[Id] = {SqlExtensions.ColumnParam(Constants.FieldNames.Acc)}
            group by {nodeColumns}
        )
        select [RepData!TRepData!Group] = null, [Id!!Id] = {NodeKey(g => $"T.[{g}]", g => $"T.[{g}Grp]")},
            {_grouping.ReferenceWithGrouping()},
            T.[DtStart], T.[CtStart], T.[DtSum], T.[CtSum], T.[DtEnd], T.[CtEnd],
            [{DtCross}!T{DtCross}!CrossArray] = null, [{CtCross}!T{CtCross}!CrossArray] = null,
            [Items!TRepData!Items] = null
        from T
            {_grouping.ReferenceJoins()}
        where @Run = 1
        order by {_grouping.ReferenceOrderByGrp()};

        {Cross(DtCross, 1)}

        {Cross(CtCross, -1)}
        """;
    }
}
