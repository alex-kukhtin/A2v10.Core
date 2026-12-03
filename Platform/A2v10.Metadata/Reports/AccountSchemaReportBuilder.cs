// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;

namespace A2v10.Metadata;

/* The schema of one account (the filter Acc) - its T-account: the opening balance, the turnover and the
 * closing balance of the account, then a row per corresponding account with the debit and the credit
 * turnover between the two.
 *
 * The balance is the account's, not a row's: the legs of an account with one corresponding account
 * before the period sum to a number that means nothing. So it stands on the total alone, laid out as the
 * total row of an account turnover is - per grain, by NormalBalance, then summed - and equals the
 * account's row of the trial balance; the turnover of the total is the main set's too.
 *
 * A row is a leg of the period with another side, as in the chessboard and the cross of an account
 * turnover: a one-sided leg (an opening balance, an off-balance account) is in the total and in no row.
 */
internal class AccountSchemaReportBuilder(IServiceProvider serviceProvider, ReportMetadata report, TableMetadata source, AppPlatformId platformId)
    : AccountRowsReportBuilder(serviceProvider, report, source, platformId)
{
    internal override String Reading => """
        One account (the filter Acc). A row per corresponding account (CorrAcc): DtSum - the debit turnover of the account with it within the period, CtSum - the credit one.
        The summary is the account's: DtStart, CtStart - the balance before the period; DtSum, CtSum - the turnover within it; DtEnd, CtEnd - the balance at its end. It is the account's row of the trial balance.
        A balance lies on the side the account keeps it: a minus in a debit column is an error in the books, not a credit balance.
        A leg with no other side (an opening balance, an off-balance account) is in the summary and in no row.
        """;

    protected override String RowAccount => Constants.FieldNames.CorrAcc;

    internal override IEnumerable<String> RowNumbers => ["DtSum", "CtSum"];

    internal override IEnumerable<String> SummaryNumbers => ["DtStart", "CtStart", "DtSum", "CtSum", "DtEnd", "CtEnd"];

    protected override String CreateBodySql()
    {
        var corrAcc = Constants.FieldNames.CorrAcc;
        var sum = Constants.FieldNames.Sum;
        var inOut = Constants.FieldNames.InOut;
        var (apply, splitBy) = SplitGrain();
        var where = $"@Run = 1 and j.[Date] < @end{_grouping.SqlWhereClause("j")}";

        return $"""
        with R as (
            select [Start] = sum(case when j.[Date] < @From then j.[{sum}] * j.[{inOut}] else 0 end),
                [DtSum] = sum(case when j.[Date] >= @From and j.[{inOut}] = 1 then j.[{sum}] else 0 end),
                [CtSum] = sum(case when j.[Date] >= @From and j.[{inOut}] = -1 then j.[{sum}] else 0 end),
                [End] = sum(j.[{sum}] * j.[{inOut}])
            from {_source.SqlTableName} j{apply}
            where {where}
            group by j.[{Constants.FieldNames.Acc}]{splitBy}
        ),
        T as (
            select [DtStart] = sum({Debit("R.[Start]")}),
                [CtStart] = sum({Credit("R.[Start]")}),
                [DtSum] = sum(R.[DtSum]), [CtSum] = sum(R.[CtSum]),
                [DtEnd] = sum({Debit("R.[End]")}),
                [CtEnd] = sum({Credit("R.[End]")})
            from R inner join {ChartTableName} a on a.[Id] = {SqlExtensions.ColumnParam(Constants.FieldNames.Acc)}
        ),
        C as (
            select j.[{corrAcc}],
                [DtSum] = sum(case when j.[{inOut}] = 1 then j.[{sum}] else 0 end),
                [CtSum] = sum(case when j.[{inOut}] = -1 then j.[{sum}] else 0 end)
            from {_source.SqlTableName} j
            where {where} and j.[Date] >= @From and j.[{corrAcc}] is not null
            group by j.[{corrAcc}]
        ),
        X as (
            select [{corrAcc}] = cast(null as {_acc.SqlDataType()}), [Grp] = 1,
                T.[DtStart], T.[CtStart], T.[DtSum], T.[CtSum], T.[DtEnd], T.[CtEnd]
            from T
            union all
            select C.[{corrAcc}], 0, null, null, C.[DtSum], C.[CtSum], null, null
            from C
        )
        select [RepData!TRepData!Group] = null, [Id!!Id] = X.[{corrAcc}],
            [Name] = a.[Name], X.[DtStart], X.[CtStart], X.[DtSum], X.[CtSum], X.[DtEnd], X.[CtEnd],
            [{corrAcc}!!GroupMarker] = X.[Grp],
            [Items!TRepData!Items] = null
        from X left join {ChartTableName} a on a.[Id] = X.[{corrAcc}]
        where @Run = 1
        order by X.[Grp] desc, X.[{corrAcc}];
        """;
    }
}
