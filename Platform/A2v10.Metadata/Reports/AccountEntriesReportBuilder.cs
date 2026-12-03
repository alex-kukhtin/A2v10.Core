// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;

namespace A2v10.Metadata;

/* The entries of one account (the filter Acc) within the period: a row per leg of it, with the document
 * that posted it, the corresponding account and the sum on its side; the total is the debit and the
 * credit turnover. What a turnover of a trial balance or an account schema is made of - their numbers
 * open it ('entries'), with the account, the corresponding one where the number has it, and their filters.
 *
 * A leg and not a posting: the analytics lie on the leg, and the pair of a leg is not kept, so a posting
 * read off one side could not be restricted by the other's. With the account fixed a leg reads as a
 * posting all the same - the side of the account is the leg's, the other is CorrAcc.
 *
 * A one-sided leg (an opening balance, an off-balance account) is a row too, with no corresponding
 * account: so the total equals the trial balance's turnover, and with CorrAcc set it drops out, as it
 * does from a row of the schema.
 */
internal class AccountEntriesReportBuilder(IServiceProvider serviceProvider, ReportMetadata report, TableMetadata source, AppPlatformId platformId)
    : LedgerReportBuilder(serviceProvider, report, source, platformId)
{
    internal override String Reading => """
        The legs of one account (the filter Acc) within the period, a row per leg: Date; the document that posted it and its operation; CorrAcc - the other side of the posting; DtSum - the sum when the account is debited, CtSum - when it is credited.
        A leg with no CorrAcc has no other side: an opening balance, an off-balance account.
        The summary is the account's debit and credit turnover, as in the trial balance; with CorrAcc in the filter - its turnover with that account.
        """;

    // found by type: the names are the author's
    private TableColumn DocumentColumn => _source.AllColumns().First(c => c.Type == ColumnType.Document);
    private TableColumn? OperationColumn => _source.AllColumns().FirstOrDefault(c => c.Type == ColumnType.Operation);
    private TableColumn CorrAccColumn => _source.AllColumns().First(c => c.Name == Constants.FieldNames.CorrAcc);

    private IEnumerable<TableColumn> References => new[] { DocumentColumn, OperationColumn, CorrAccColumn }.OfType<TableColumn>();

    // a row names its document, operation and corresponding account; it is one level, not three
    internal override IReadOnlyList<String> RowGroups => [.. References.Select(c => c.Name)];
    internal override Int32 RowDepth => 1;

    internal override IEnumerable<String> RowNumbers => ["DtSum", "CtSum"];

    internal override IEnumerable<String> RowDetails => [Constants.FieldNames.Date];

    protected override String CreateBodySql()
    {
        var sum = Constants.FieldNames.Sum;
        var inOut = Constants.FieldNames.InOut;
        var id = Constants.FieldNames.Id;
        var date = Constants.FieldNames.Date;
        var refs = References.Select((c, ix) => (Column: c, Target: c.RefTableCheck.Storage, Alias: $"r{ix + 1}")).ToList();
        var leg = String.Join(", ", new[] { id, date }.Concat(refs.Select(r => r.Column.Name)).Select(n => $"j.[{n}]"));

        // a document carries where it opens and how it draws (TableMetadata.RefSourceName)
        String Reference((TableColumn Column, TableMetadata Target, String Alias) r)
        {
            var name = r.Column.Name;
            var members = r.Target.IsDocument
                ? String.Concat(Constants.FieldNames.RefViewMembers.Select(m => $", [{name}.{m}!T{name}!] = {r.Alias}.[{m}]"))
                : String.Empty;
            return $"[{name}.Id!T{name}!Id] = E.[{name}], [{name}.Name!T{name}!Name] = {r.Alias}.[{r.Target.Presentation}]{members}";
        }

        return $"""
        with E as (
            select {leg},
                [DtSum] = sum(iif(j.[{inOut}] = 1, j.[{sum}], 0)),
                [CtSum] = sum(iif(j.[{inOut}] = -1, j.[{sum}], 0)),
                [Grp] = grouping(j.[{id}])
            from {_source.SqlTableName} j
            where @Run = 1 and j.[{date}] >= @From and j.[{date}] < @end{_grouping.SqlWhereClause("j")}
            group by grouping sets ((), ({leg}))
        )
        select [RepData!TRepData!Group] = null, [{id}!!Id] = E.[{id}], E.[{date}],
            {String.Join(",\n    ", refs.Select(Reference))},
            E.[DtSum], E.[CtSum],
            [Entry!!GroupMarker] = E.[Grp],
            [Items!TRepData!Items] = null
        from E
            {String.Join("\n    ", refs.Select(r => $"left join {r.Target.RefSourceName} {r.Alias} on {r.Alias}.[Id] = E.[{r.Column.Name}]"))}
        where @Run = 1
        order by E.[Grp] desc, E.[{date}], E.[{id}];
        """;
    }
}
