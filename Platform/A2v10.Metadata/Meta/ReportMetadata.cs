// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;

using Newtonsoft.Json;

namespace A2v10.Metadata;

/* The report body: the subset of the surface that is offered to the user, plus the layout it is
 * laid out in. The query itself is not here - the client composes it inside this subset.
 */


/* The layout. An enum, so a type nobody builds fails the load and not the page - two factories read it
 * (BaseReportBuilder.Create, ReportPage.Create), and both used to fall through to a throw at the first run.
 */
public enum ReportType
{
    Turnover,
    TrialBalance,
    Chessboard,
    AccountTurnover,
    AccountSchema,
    AccountEntries,
    AccountCard,
    BalanceCheck,
    Pivot
}

/* What a cell of a pivot holds: one of the numbers of a turnover's node, or their difference. start and end are
 * a stock, a balance at an edge of the window; in, out and net a flow within it (net = in - out = end - start).
 * The order is the window's: the start, what moved within it, the end - the page's radios and every list of the values read it.
 */
public enum PivotCell
{
    Start,
    In,
    Out,
    Net,
    End
}

public sealed record ReportDefaultMetadata
{
    public List<String> Groups { get; init; } = [];
    public List<String> Data { get; init; } = [];
    // what a pivot opens on; the user picks another
    public PivotCell? Cell { get; init; }
}

public sealed record ReportMetadata
{
    /* No 'surface' here. It is read off DeclarationMetadata, with 'table' and 'storage', because
     * all three answer one question and the loader resolves them in one place.
     */

    // not written is no type: an enum's zero would read it as 'turnover' (Check)
    [JsonProperty("type")]
    private ReportType? DeclaredType { get; init; }
    [JsonIgnore]
    public ReportType Type { get => DeclaredType ?? throw new InvalidOperationException("The report has no 'type'"); init => DeclaredType = value; }
    public List<String> Groups { get; init; } = [];
    public List<String> Data { get; init; } = [];
    // the key a pivot lays across: a reference of the surface or a key of time. The author's, since it fixes the form
    public String? Cols { get; init; }
    public ReportDefaultMetadata Defaults { get; init; } = new();

    /* The filters the type adds come first, ahead of the file's: everything that reads a filter - the
     * taskpad, the echo, the refusal, report_info - reads one list and never asks the type.
     */
    [JsonProperty("filters")]
    private List<String> DeclaredFilters { get; init; } = [];
    [JsonIgnore]
    public List<String> Filters { get => [.. TypeFilters, .. DeclaredFilters]; init => DeclaredFilters = value; }

    // filters a run cannot go without: a trial balance across companies adds up and means nothing
    [JsonProperty("required")]
    private List<String> DeclaredRequired { get; init; } = [];
    [JsonIgnore]
    public List<String> Required { get => [.. TypeRequired, .. DeclaredRequired]; init => DeclaredRequired = value; }

    // what a filter starts on when the page opens; the form of an endpoint's, keyed by filter
    public Dictionary<String, InitialMetadata> InitialValues { get; init; } = [];

    /* What a turnover on this report is made of: reports that break it down - its legs, its corresponding
     * accounts - over the same surface (DatabaseMetadataProvider.CheckEntriesAsync). Named by the source:
     * two such reports over one ledger would make a derived target a guess. One is a link, more a choice.
     */
    public List<String> Entries { get; init; } = [];

    /* Which accounts break down by their analytics, and where: account code -> accountTurnover reports
     * (DatabaseMetadataProvider.CheckDrilldownAsync). A pair 'account - report' of this report: neither
     * the chart, read by several ledgers, nor the target, which serves any account, can say it.
     */
    public Dictionary<String, List<String>> Drilldown { get; init; } = [];

    // a command and a row's property per report, in the order the map first names it
    internal IReadOnlyList<String> DrilldownTargets => [.. Drilldown.Values.SelectMany(t => t).Distinct()];
    internal IEnumerable<String> DrilldownAccounts(String target) => Drilldown.Where(d => d.Value.Contains(target)).Select(d => d.Key);

    /* What a type reads, what the user chooses in it and what it cannot go without: one row per type, so
     * the load, the query and the page cannot disagree on it. A trial balance and a chessboard are fixed -
     * an account per row, the sum. An account turnover breaks one account down by the analytics of its
     * legs: the groups are chosen, the measure is the sum, and the account is a filter of the type - the
     * report has no meaning without one, and an optional account is all of them, a trial balance. An
     * account schema is that account fixed: its balance, and its turnover by the corresponding account.
     * An account's entries are the legs behind such a number: the account required, the corresponding
     * one not - its absence is all of them. An account's card is its movement, document by document, with
     * the balance after each: the account required, nothing to pick. A balance check finds where an account's
     * balance went to the wrong side: any account or one, nothing to pick. RowAccount - the column of the leg a row is per, and the
     * filter it opens a breakdown with; Entries - whose turnovers lead to one; Breakdown - what they lead to;
     * Drilldown - whose row is an account's own turnover, so it breaks down by the account's analytics;
     * Time - whose groups take a key of time (Date.<grain>, ReportTimeKey): its window is the type's query.
     * Cols - whose numbers are laid across one key the author fixes (a pivot): a turnover's node per cell, one
     * measure, one number of it - the user picks both.
     */
    private static readonly Dictionary<ReportType, (TableKind Surface, Boolean Groups, Boolean Data, String[] Filters, String[] Required,
        String? RowAccount, Boolean Entries, Boolean Breakdown, Boolean Drilldown, Boolean Time, Boolean Cols)> _types = new()
    {
        [ReportType.Turnover] = (TableKind.Journal, true, true, [], [], null, false, false, false, true, false),
        [ReportType.TrialBalance] = (TableKind.Ledger, false, false, [], [], Constants.FieldNames.Acc, true, false, true, false, false),
        [ReportType.Chessboard] = (TableKind.Ledger, false, false, [], [], Constants.FieldNames.Acc, false, false, false, false, false),
        [ReportType.AccountTurnover] = (TableKind.Ledger, true, false, [Constants.FieldNames.Acc], [Constants.FieldNames.Acc], null, false, false, false, false, false),
        [ReportType.AccountSchema] = (TableKind.Ledger, false, false, [Constants.FieldNames.Acc], [Constants.FieldNames.Acc],
            Constants.FieldNames.CorrAcc, true, true, false, false, false),
        [ReportType.AccountEntries] = (TableKind.Ledger, false, false,
            [Constants.FieldNames.Acc, Constants.FieldNames.CorrAcc], [Constants.FieldNames.Acc], null, false, true, false, false, false),
        [ReportType.AccountCard] = (TableKind.Ledger, false, false, [Constants.FieldNames.Acc], [Constants.FieldNames.Acc], null, false, true, false, false, false),
        [ReportType.BalanceCheck] = (TableKind.Ledger, false, false, [Constants.FieldNames.Acc], [], null, false, false, false, false, false),
        [ReportType.Pivot] = (TableKind.Journal, true, true, [], [], null, false, false, false, true, true),
    };

    internal Boolean ChoosesGroups => _types[Type].Groups;
    internal Boolean LaysAcross => _types[Type].Cols;
    internal Boolean ChoosesData => _types[Type].Data;
    internal String RowAccount => _types[Type].RowAccount ?? throw new InvalidOperationException($"A '{TypeName}' report has no row per account");
    internal static ReportType[] Breakdowns => [.. _types.Where(t => t.Value.Breakdown).Select(t => t.Key)];
    internal static String Names(IEnumerable<ReportType> types) => String.Join(", ", types.Select(t => $"'{Camel(t)}'"));

    // the template and the page agree on them: a command per report a turnover opens, a row's 'it is mine' per drilldown
    internal static String EntriesCommand(Int32 index) => $"entries{index}";
    internal static String DrilldownCommand(Int32 index) => $"drilldown{index}";
    internal static String DrilldownFits(Int32 index) => $"$drilldown{index}";

    // not written is no type, and no filters of one: Check says so first
    private String[] TypeFilters => DeclaredType is { } type ? _types[type].Filters : [];
    private String[] TypeRequired => DeclaredType is { } type ? _types[type].Required : [];

    /* Both name filters, so both resolve against 'filters' and the surface - at load, where a wrong
     * name names the file. 'query' is the url's and a filter already is one; 'policy' has no registry
     * yet, and unrefused would reach the database as an undeclared variable. A 'profile' slot is
     * checked with the record's (DatabaseMetadataProvider.CheckProfileInitialsAsync).
     */
    internal void Check(String file, TableMetadata surface)
    {
        if (DeclaredType == null)
            throw new InvalidOperationException(
                $"{file}: 'type' is not written. A report is one of {String.Join(", ", _types.Keys.Select(t => $"'{Camel(t)}'"))}");
        var (kind, groups, data, typeFilters, _, _, entries, _, drilldown, time, cols) = _types[Type];
        if (surface.Kind != kind)
            throw new InvalidOperationException(
                $"{file}: a '{TypeName}' report reads a {Lower(kind)}, and surface {surface.Path} is a {Lower(surface.Kind)}");
        // the sign of a row: a ledger's is its baseline, a journal's is declared and may be absent
        if (!surface.AllColumns().Any(c => c.Type == ColumnType.Direction))
            throw new InvalidOperationException(
                $"{file}: surface {surface.Path} has no field of type 'direction'. A '{TypeName}' report reads the sign of a row: what came in, what went out");
        foreach (var (key, list, offered, what) in new[] {
            ("groups", Groups, groups, "rows"), ("data", Data, data, "numbers"),
            ("defaults", Defaults.Groups, groups, "rows"), ("defaults", Defaults.Data, data, "numbers") })
            if (!offered && list.Count > 0)
                throw new InvalidOperationException(
                    $"{file}: '{key}' on a '{TypeName}' report. Its {what} are fixed - the user chooses nothing there");
        if (!time && Groups.FirstOrDefault(g => ReportTimeKey.Grain(g) != null) is { } timeKey)
            throw new InvalidOperationException(
                $"{file}: groups: '{timeKey}' on a '{TypeName}' report. A key of time breaks down {Names(_types.Where(t => t.Value.Time).Select(t => t.Key))}");
        var across = Names(_types.Where(t => t.Value.Cols).Select(t => t.Key));
        if (!cols && (Cols != null || Defaults.Cell != null))
            throw new InvalidOperationException(
                $"{file}: '{(Cols != null ? "cols" : "defaults.cell")}' on a '{TypeName}' report. Numbers are laid across a key by {across}");
        if (cols)
        {
            if (Cols == null)
                throw new InvalidOperationException(
                    $"{file}: a '{TypeName}' report has no 'cols'. It lays its numbers across one key: a reference of the surface or Date.Day, Date.Month, Date.Quarter, Date.Year");
            if (ReportTimeKey.Grain(Cols) == null)
            {
                var column = surface.AllColumns().FirstOrDefault(c => c.Name == Cols)
                    ?? throw new InvalidOperationException($"{file}: cols: '{Cols}' not found in surface '{surface.Path}'");
                if (!column.IsRef)
                    throw new InvalidOperationException(
                        $"{file}: cols: '{Cols}' is not a reference. A column is a value of a dimension or a bucket of time");
            }
            if (Groups.Contains(Cols))
                throw new InvalidOperationException(
                    $"{file}: cols: '{Cols}' is in 'groups' too. A key is laid along the rows or across them, not both");
            if (Defaults.Cell == null)
                throw new InvalidOperationException(
                    $"{file}: a '{TypeName}' report has no 'defaults.cell'. The user picks what a cell holds; the report opens on one of {String.Join(", ", Enum.GetValues<PivotCell>().Select(c => $"'{CellName(c)}'"))}");
            if (Defaults.Data.Count != 1)
                throw new InvalidOperationException(
                    $"{file}: defaults.data: a '{TypeName}' report opens on one measure, the user picks another");
        }
        if (Entries.Count > 0 && !entries)
            throw new InvalidOperationException(
                $"{file}: 'entries' on a '{TypeName}' report. Its numbers lead nowhere; a turnover is broken down from {Names(_types.Where(t => t.Value.Entries).Select(t => t.Key))}");
        if (Drilldown.Count > 0 && !drilldown)
            throw new InvalidOperationException(
                $"{file}: 'drilldown' on a '{TypeName}' report. Its rows are not an account's own turnover; an account drills down from {Names(_types.Where(t => t.Value.Drilldown).Select(t => t.Key))}");
        foreach (var (key, list) in new[] { ("filters", DeclaredFilters), ("required", DeclaredRequired) })
            foreach (var name in list.Where(typeFilters.Contains))
                throw new InvalidOperationException(
                    $"{file}: {key}: '{name}' - a '{TypeName}' report adds it itself, ahead of the others");
        foreach (var (key, picks, offered) in new[] { ("groups", Defaults.Groups, Groups), ("data", Defaults.Data, Data) })
            foreach (var name in picks.Where(n => !offered.Contains(n)))
                throw new InvalidOperationException(
                    $"{file}: defaults.{key}: '{name}' is not in '{key}'. What a report starts on is one of what it offers");
        foreach (var name in Required.Where(n => !Filters.Contains(n)))
            throw new InvalidOperationException(
                $"{file}: required: '{name}' is not in 'filters'. A required filter is one of those offered");
        foreach (var (name, initial) in InitialValues)
        {
            if (!Filters.Contains(name))
                throw new InvalidOperationException(
                    $"{file}: initialValues: '{name}' is not in 'filters'. A report starts its filters, nothing else");
            if (initial.Source is not (InitialSource.Sql or InitialSource.Literal or InitialSource.Context or InitialSource.Profile))
                throw new InvalidOperationException(
                    $"{file}: initialValues: '{name}' - a report filter starts on 'sql', 'literal', 'context' or 'profile', not '{initial.Source}'");
            var column = surface.AllColumns().FirstOrDefault(c => c.Name == name)
                ?? throw new InvalidOperationException($"{file}: initialValues: '{name}' not found in surface '{surface.Path}'");
            DeclarationBake.CheckInitial(name, initial, column, $"{file}: initialValues");
        }
    }

    // as the file spells it: camelCase, the way every word of the format is written
    internal String TypeName => Camel(Type);
    private static String Camel(ReportType type) => $"{Char.ToLowerInvariant(type.ToString()[0])}{type.ToString()[1..]}";
    // the file, the url and the model write a cell's number lowercase, as the file writes every word
    internal static String CellName(PivotCell cell) => cell.ToString().ToLowerInvariant();

    private static String Lower(TableKind kind) => kind.ToString().ToLowerInvariant();
}
