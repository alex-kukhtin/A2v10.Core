// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq;

using A2v10.Infrastructure;

namespace A2v10.Metadata;

/* A report over a ledger. The sum is the measure - the ledger's baseline, so 'data' offers nothing; what
 * every such report needs of the chart is here: where the accounts are named, how a balance is laid out
 * on the side the account keeps it, the grain a split account is laid out at.
 */
internal abstract class LedgerReportBuilder : BaseReportBuilder
{
    protected readonly TableColumn _acc;

    protected LedgerReportBuilder(IServiceProvider serviceProvider, ReportMetadata report, TableMetadata source, AppPlatformId platformId)
        : base(serviceProvider, report, source, platformId)
    {
        _acc = source.AllColumns().First(c => c.Name == Constants.FieldNames.Acc);
    }

    internal override IEnumerable<String> Measures => [Constants.FieldNames.Sum];

    // the chart the accounts are named from
    protected String ChartTableName => _acc.RefTableCheck.Storage.SqlTableName;

    /* The pair a balance is laid out into, by the side the account keeps it on ('a' - the chart): Debit
     * keeps it in the debit column even when negative (a minus on 281 is a visible error, moved to credit
     * it would be a plausible number), Credit mirrors that, Both and Split go by sign.
     */
    protected static String Debit(String balance) => $"""
        case a.[{Constants.FieldNames.NormalBalance}] when N'{nameof(NormalBalance.Debit)}' then {balance}
            when N'{nameof(NormalBalance.Credit)}' then 0 else iif({balance} > 0, {balance}, 0) end
        """;
    protected static String Credit(String balance) => $"""
        case a.[{Constants.FieldNames.NormalBalance}] when N'{nameof(NormalBalance.Debit)}' then 0
            when N'{nameof(NormalBalance.Credit)}' then -{balance} else iif({balance} < 0, -{balance}, 0) end
        """;

    /* The grain of a leg, beyond the account: a column per name some account is split by, holding the
     * leg's value on those accounts and null on the rest - so an account not split by it keeps the
     * account as its grain. The accounts come from the chart's file (SeedRow.SplitBy), not the table:
     * the column list shapes the query, and a query is not composed from data.
     */
    internal (String Apply, String GroupBy) SplitGrain()
    {
        var acc = Constants.FieldNames.Acc;
        var split = _acc.RefTableCheck.Storage.Rows
            .SelectMany(r => r.SplitBy.Select(c => (Column: c, Account: r.Id)))
            .GroupBy(x => x.Column, x => x.Account)
            .ToList();
        if (split.Count == 0)
            return (String.Empty, String.Empty);
        var values = split.Select(g => $"case when j.[{acc}] in ({String.Join(", ", g.Select(_acc.SqlLiteral))}) then j.[{g.Key}] end");
        var names = split.Select(g => $"[{g.Key}]");
        return ($"""

                cross apply (values ({String.Join(", ", values)})) k({String.Join(", ", names)})
            """, String.Concat(names.Select(n => $", k.{n}")));
    }
}

/* A fixed report over a ledger - trialBalance, chessboard, accountSchema: a row per account, nothing
 * picked but the period and the filters; a subset of either would not add up.
 */
internal abstract class AccountRowsReportBuilder(IServiceProvider serviceProvider, ReportMetadata report, TableMetadata source, AppPlatformId platformId)
    : LedgerReportBuilder(serviceProvider, report, source, platformId)
{
    // the column of the leg a row is per
    protected virtual String RowAccount => Constants.FieldNames.Acc;

    internal override IReadOnlyList<String> RowGroups => [RowAccount];

    // the account is the row itself here, where a turnover's group is an object on it
    internal override ExpandoObject? RowGroup(ExpandoObject node, String group)
    {
        var account = new ExpandoObject();
        account.Set(Constants.FieldNames.Id, node.Get<Object>(Constants.FieldNames.Id));
        account.Set(Constants.FieldNames.Name, node.Get<String>(Constants.FieldNames.Name));
        return account;
    }
}
