// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;

namespace A2v10.Metadata;

/* The card of one account (the filter Acc): its movement within the period, a row per document and side -
 * the document's legs on the account within the filters, the debit and the credit apart - with the balance
 * after it; the total is the account's opening balance, turnover and closing balance, as in a schema.
 *
 * A document with both sides on the account (a move between stores of 281, no store picked) is two rows:
 * netted, the turnover would not be the trial balance's. Within a day the side the account keeps its balance
 * on goes first (NormalBalance; Both and Split - the debit): a payment ahead of the receipt on 631 would show
 * an advance in the middle of the day that is not there. The document after that keeps the order stable only.
 *
 * The balance of a row is the account's collapsed - debit minus credit across every object - laid out into a
 * pair by NormalBalance as one number: a liability's stands in the credit column, a minus on an asset stays
 * visible in the debit one. The total's is laid out per grain (SplitBy), as a schema's: one object's debt and
 * another's advance are two numbers there and one in a row.
 *
 * In currency (InCurrency): the same numbers in CurSum, prefixed 'Cur', and only with one currency picked -
 * a sum across currencies means nothing. The currency is fixed then, so its balance is laid out per SplitBy.
 */
internal class AccountCardReportBuilder(IServiceProvider serviceProvider, ReportMetadata report, TableMetadata source, AppPlatformId platformId)
    : LedgerReportBuilder(serviceProvider, report, source, platformId)
{
    private const String Cur = "Cur";

    // the ledger keeps currencies, and the report lets one be picked - the page asks the same
    internal static Boolean InCurrency(ReportMetadata report, TableMetadata surface) =>
        surface.Currency != null && report.Filters.Contains(Constants.FieldNames.Currency);

    // each measure read, with the prefix of its numbers
    private (String Column, String Prefix)[] Sums => InCurrency(_report, _source)
        ? [(Constants.FieldNames.Sum, String.Empty), (Constants.FieldNames.CurSum, Cur)]
        : [(Constants.FieldNames.Sum, String.Empty)];

    internal override IEnumerable<String> Measures => Sums.Select(s => s.Column);

    internal override String Reading => $"""
        The movement of one account (the filter Acc) within the period, a row per document and side: Date; the document and its operation; DtSum - the sum of its legs when the account is debited, CtSum - when it is credited; DtBalance, CtBalance - the balance of the account after the row.
        The rows go by date; within a day the side the account keeps its balance on comes first, so no row shows a balance the day never had.
        A row's balance is the account's as one number, on the side the account keeps it; a minus in a debit column is an error in the books.
        The summary is the account's: DtStart, CtStart - the balance before the period; DtSum, CtSum - the turnover within it; DtEnd, CtEnd - the balance at its end. It is the account's row of the trial balance with the same filters; an account kept by sign lays its balance out per object there, so the last row's balance may differ from it.{(InCurrency(_report, _source) ? $"""

        With one Currency in the filter the same numbers in it are prefixed {Cur} (CurDtSum, CurDtBalance, CurDtStart...); with none they are empty.
        """ : String.Empty)}
        """;

    private IEnumerable<TableColumn> References => [.. WriterColumns(_source), .. new[] { OperationColumn }.OfType<TableColumn>()];

    // a row names its document and operation; it is one level, not two
    internal override IReadOnlyList<String> RowGroups => [.. References.Select(c => c.Name)];
    internal override Int32 RowDepth => 1;

    internal override IEnumerable<String> RowDetails => [Constants.FieldNames.Date];

    internal override IEnumerable<String> RowNumbers =>
        Sums.SelectMany(s => new[] { "DtSum", "CtSum", "DtBalance", "CtBalance" }.Select(n => s.Prefix + n));

    internal override IEnumerable<String> SummaryNumbers =>
        Sums.SelectMany(s => new[] { "DtStart", "CtStart", "DtSum", "CtSum", "DtEnd", "CtEnd" }.Select(n => s.Prefix + n));

    protected override String CreateBodySql()
    {
        var inOut = Constants.FieldNames.InOut;
        var date = Constants.FieldNames.Date;
        var (apply, splitBy) = SplitGrain();
        var where = $"@Run = 1 and j.[{date}] < @end{_grouping.SqlWhereClause("j")}";
        var chart = $"{ChartTableName} a on a.[Id] = {SqlExtensions.ColumnParam(Constants.FieldNames.Acc)}";
        var refs = JoinRefs(References);
        var keys = References.Select(c => c.Name).ToList();
        // within the day: the side of NormalBalance first, the debit where there is no wrong side
        var dir = $"case when a.[{Constants.FieldNames.NormalBalance}] = N'{nameof(NormalBalance.Credit)}' then iif(D.[{inOut}] = -1, 0, 1) else iif(D.[{inOut}] = 1, 0, 1) end";
        var order = $"C.[{date}], C.[Dir]{String.Concat(keys.Take(WriterColumns(_source).Count).Select(k => $", C.[{k}]"))}";

        String Each(Func<String, String, String> part) => String.Join(",\n        ", Sums.Select(s => part(s.Column, s.Prefix)));

        // the total's half of the union: a bare null takes the type of the rows' half, platformid included
        String NullKeys() => String.Concat(References.Select(c => $"[{c.Name}] = null, "));

        // a currency's numbers are there with one currency picked; without, a sum across currencies
        String Number(String prefix, String name) => prefix.Length == 0
            ? $"X.[{name}]"
            : $"[{prefix}{name}] = iif({SqlExtensions.ColumnParam(Constants.FieldNames.Currency)} is null, null, X.[{prefix}{name}])";
        String Numbers(params String[] names) => String.Join(", ", Sums.SelectMany(s => names.Select(n => Number(s.Prefix, n))));

        return $"""
        with R as (
            select {Each((c, p) => $"""
                [{p}Start] = sum(case when j.[{date}] < @From then j.[{c}] * j.[{inOut}] else 0 end),
                        [{p}DtSum] = sum(case when j.[{date}] >= @From and j.[{inOut}] = 1 then j.[{c}] else 0 end),
                        [{p}CtSum] = sum(case when j.[{date}] >= @From and j.[{inOut}] = -1 then j.[{c}] else 0 end),
                        [{p}End] = sum(j.[{c}] * j.[{inOut}])
                """)}
            from {_source.SqlTableName} j{apply}
            where {where}
            group by j.[{Constants.FieldNames.Acc}]{splitBy}
        ),
        T as (
            select {Each((_, p) => $"""
                [{p}DtStart] = sum({Debit($"R.[{p}Start]")}),
                        [{p}CtStart] = sum({Credit($"R.[{p}Start]")}),
                        [{p}DtSum] = sum(R.[{p}DtSum]), [{p}CtSum] = sum(R.[{p}CtSum]),
                        [{p}DtEnd] = sum({Debit($"R.[{p}End]")}),
                        [{p}CtEnd] = sum({Credit($"R.[{p}End]")}),
                        [{p}Start] = isnull(sum(R.[{p}Start]), 0)
                """)}
            from R inner join {chart}
        ),
        D as (
            select {String.Concat(keys.Select(k => $"j.[{k}], "))}j.[{date}], j.[{inOut}],
                {Each((c, p) => $"[{p}Sum] = sum(j.[{c}])")}
            from {_source.SqlTableName} j
            where {where} and j.[{date}] >= @From
            group by {String.Concat(keys.Select(k => $"j.[{k}], "))}j.[{date}], j.[{inOut}]
        ),
        C as (
            select D.*, [Dir] = {dir}
            from D inner join {chart}
        ),
        B as (
            select C.*, [No] = row_number() over (order by {order}),
                {Each((_, p) => $"[{p}Balance] = T.[{p}Start] + sum(C.[{p}Sum] * C.[{inOut}]) over (order by {order} rows unbounded preceding)")}
            from C cross join T
        ),
        X as (
            select [Grp] = 1, [No] = cast(null as bigint), {NullKeys()}[{date}] = cast(null as date),
                {Each((_, p) => $"""
                T.[{p}DtStart], T.[{p}CtStart], T.[{p}DtSum], T.[{p}CtSum], T.[{p}DtEnd], T.[{p}CtEnd],
                        [{p}DtBalance] = cast(null as money), [{p}CtBalance] = cast(null as money)
                """)}
            from T
            union all
            select 0, B.[No], {String.Concat(keys.Select(k => $"B.[{k}], "))}B.[{date}],
                {Each((_, p) => $"""
                null, null, iif(B.[{inOut}] = 1, B.[{p}Sum], 0), iif(B.[{inOut}] = -1, B.[{p}Sum], 0), null, null,
                        {Debit($"B.[{p}Balance]")},
                        {Credit($"B.[{p}Balance]")}
                """)}
            from B inner join {chart}
        )
        select [RepData!TRepData!Group] = null, [Id!!Id] = X.[No], X.[{date}],
            {String.Join(",\n    ", refs.Select(r => r.Select("X")))},
            {Numbers("DtStart", "CtStart", "DtSum", "CtSum", "DtEnd", "CtEnd", "DtBalance", "CtBalance")},
            [Card!!GroupMarker] = X.[Grp],
            [Items!TRepData!Items] = null
        from X
            {String.Join("\n    ", refs.Select(r => r.Join("X")))}
        where @Run = 1
        order by X.[Grp] desc, X.[No];
        """;
    }
}
