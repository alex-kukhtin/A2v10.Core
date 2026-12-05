// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;

namespace A2v10.Metadata;

/* Where a balance went to the wrong side: a row per account and object whose balance, at the end of some
 * day of the period, stood against the account's NormalBalance - below zero on a Debit account (281: less
 * than no goods), above zero on a Credit one. Both and Split have no wrong side - an advance on 631 is a
 * debit balance by right - and are not read. A report and not a refusal at posting: the check reads the
 * balance of every day after the document's, and the posting would wait for it.
 *
 * The object is every reference of the leg (Grain): the account may be above zero while one item of it is
 * below - which is the case. Nothing declares which analytics an account has, and nothing need: a column a
 * leg leaves empty groups as one value. A leg that forgot its store makes a group 'item, no store' of its
 * own, mostly below zero - an error of the posting, reported as one.
 *
 * Any day, not the end of the period alone: a minus closed later by a receipt entered back in time is not
 * there at the end, and the cost it was sold at is wrong all the same. The balance changes on a day with
 * legs only, so those days are the ones read; a day's minimum is its end (inside a day the side of the
 * balance goes first, AccountCardReportBuilder), so the end of the day is the check. An object is read when
 * its balance was wrong on a day of the period or at its start.
 *
 * The first day is when the wrongness began, not when the period did: a minus carried into the period is
 * dated by the day after the last day the balance was right - the history before the period is read by day,
 * not collapsed into its start, else every old minus read as born on the 1st. The worst balance is the
 * period's, the balance at its start included and dated @From.
 *
 * A row: the first day it went wrong, the worst balance and its day, the balance at the end of the period.
 * The balances are Dt - Ct with their sign: the sign is the finding. With nothing wrong there are no rows -
 * what a scenario's 'expect' with "rows": [] says.
 */
internal class BalanceCheckReportBuilder(IServiceProvider serviceProvider, ReportMetadata report, TableMetadata source, AppPlatformId platformId)
    : LedgerReportBuilder(serviceProvider, report, source, platformId)
{
    /* The object a balance is kept for: every reference the author declares on the leg but who wrote it -
     * except the company, whose books are its own - then the currency of a ledger kept in currencies. In the
     * author's order, the currency last: the platform's columns come first in the table, and read so the
     * currency led the row. The page reads the same list.
     */
    internal static IReadOnlyList<TableColumn> Grain(TableMetadata ledger) =>
        [.. ledger.Columns.Where(c => c.IsRef && (!c.IsProvenance || c.Type == ColumnType.Company)),
            .. ledger.DefaultColumns.Where(c => c.Name == Constants.FieldNames.Currency)];

    internal override String Reading => """
        Where the balance of an account stood on the wrong side at the end of some day of the period: below zero on a debit account, above zero on a credit one. Accounts kept on both sides (Both, Split) have no wrong side and are not read.
        A row per account and object - every reference of the leg; an empty one is an object too, and a leg that left it empty is the likely error. FirstDate - the day it went wrong, before the period when it came into it wrong; MinBalance and MinDate - the worst balance and its day; End - the balance at the end of the period. The balances are debit minus credit.
        No rows - nothing is wrong.
        """;

    // a row names its account and its object; one level
    internal override IReadOnlyList<String> RowGroups => [Constants.FieldNames.Acc, .. Grain(_source).Select(c => c.Name)];
    internal override Int32 RowDepth => 1;

    internal override IEnumerable<String> RowNumbers => ["MinBalance", "End"];
    // a worst balance and an end summed over objects mean nothing
    internal override IEnumerable<String> SummaryNumbers => [];
    internal override IEnumerable<String> RowDetails => ["FirstDate", "MinDate"];

    protected override String CreateBodySql()
    {
        var acc = Constants.FieldNames.Acc;
        var sum = Constants.FieldNames.Sum;
        var inOut = Constants.FieldNames.InOut;
        var date = Constants.FieldNames.Date;
        var normal = Constants.FieldNames.NormalBalance;
        var grain = Grain(_source).Select(c => c.Name).ToList();
        var refs = JoinRefs([_acc, .. Grain(_source)]);
        String Cols(String alias) => String.Concat(grain.Select(g => $", {alias}.[{g}]"));
        String Part(String alias) => $"partition by {alias}.[{acc}]{Cols(alias)}";

        return $"""
        with M as (
            select j.[{acc}]{Cols("j")}, [Day] = j.[{date}], [{sum}] = sum(j.[{sum}] * j.[{inOut}])
            from {_source.SqlTableName} j
                inner join {ChartTableName} a on a.[Id] = j.[{acc}]
                    and a.[{normal}] in (N'{nameof(NormalBalance.Debit)}', N'{nameof(NormalBalance.Credit)}')
            where @Run = 1 and j.[{date}] < @end{_grouping.SqlWhereClause("j")}
            group by j.[{acc}]{Cols("j")}, j.[{date}]
        ),
        B as (
            select M.*, [Balance] = sum(M.[{sum}]) over ({Part("M")} order by M.[Day] rows unbounded preceding),
                [Side] = iif(a.[{normal}] = N'{nameof(NormalBalance.Debit)}', 1, -1)
            from M inner join {ChartTableName} a on a.[Id] = M.[{acc}]
        ),
        V as (
            select B.*, [Own] = B.[Side] * B.[Balance],
                [LastBefore] = max(iif(B.[Day] < @From, B.[Day], null)) over ({Part("B")}),
                [LastRight] = max(iif(B.[Day] < @From and B.[Side] * B.[Balance] >= 0, B.[Day], null)) over ({Part("B")}),
                [FirstIn] = min(iif(B.[Day] >= @From and B.[Side] * B.[Balance] < 0, B.[Day], null)) over ({Part("B")}),
                [End] = sum(B.[{sum}]) over ({Part("B")})
            from B
        ),
        S as (
            -- the run of wrong days the period came into: every day before it after the last right one
            select V.*, [RunStart] = min(iif(V.[Day] < @From and (V.[LastRight] is null or V.[Day] > V.[LastRight]), V.[Day], null)) over ({Part("V")})
            from V
        ),
        C as (
            -- the days of the period, and the balance it starts with
            select S.*, [Worst] = row_number() over ({Part("S")} order by S.[Own], S.[Day]),
                [FirstDay] = iif(S.[LastBefore] is not null and (S.[LastRight] is null or S.[LastRight] < S.[LastBefore]), S.[RunStart], S.[FirstIn])
            from S
            where S.[Day] >= @From or S.[Day] = S.[LastBefore]
        ),
        X as (
            select [Grp] = 1, [No] = null, [{acc}] = null{String.Concat(grain.Select(g => $", [{g}] = null"))},
                [FirstDate] = null, [MinDate] = null, [MinBalance] = null, [End] = null
            union all
            select 0, row_number() over (order by C.[{acc}], C.[FirstDay]), C.[{acc}]{Cols("C")},
                C.[FirstDay], iif(C.[Day] < @From, @From, C.[Day]), C.[Balance], C.[End]
            from C
            where C.[Worst] = 1 and C.[Own] < 0
        )
        select [RepData!TRepData!Group] = null, [Id!!Id] = X.[No],
            {String.Join(",\n    ", refs.Select(r => r.Select("X")))},
            X.[FirstDate], X.[MinDate], X.[MinBalance], X.[End],
            [Check!!GroupMarker] = X.[Grp],
            [Items!TRepData!Items] = null
        from X
            {String.Join("\n    ", refs.Select(r => r.Join("X")))}
        where @Run = 1
        order by X.[Grp] desc, X.[No];
        """;
    }
}
