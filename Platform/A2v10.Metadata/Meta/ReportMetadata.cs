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
    Chessboard
}

public sealed record ReportDefaultMetadata
{
    public List<String> Groups { get; init; } = [];
    public List<String> Data { get; init; } = [];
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
    public List<String> Filters { get; init; } = [];
    public List<String> Data { get; init; } = [];
    public ReportDefaultMetadata Defaults { get; init; } = new();

    // filters a run cannot go without: a trial balance across companies adds up and means nothing
    public List<String> Required { get; init; } = [];

    // what a filter starts on when the page opens; the form of an endpoint's, keyed by filter
    public Dictionary<String, InitialMetadata> InitialValues { get; init; } = [];

    /* What a type reads and whether its rows are the user's to choose: one row per type, so the load,
     * the query and the page cannot disagree on it. A trial balance and a chessboard are fixed - an
     * account per row, the sum - so 'groups', 'data' and 'defaults' on them would offer nothing.
     */
    private static readonly Dictionary<ReportType, (TableKind Surface, Boolean Choices)> _types = new()
    {
        [ReportType.Turnover] = (TableKind.Journal, true),
        [ReportType.TrialBalance] = (TableKind.Ledger, false),
        [ReportType.Chessboard] = (TableKind.Ledger, false),
    };

    internal Boolean HasChoices => _types[Type].Choices;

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
        var (kind, choices) = _types[Type];
        if (surface.Kind != kind)
            throw new InvalidOperationException(
                $"{file}: a '{TypeName}' report reads a {Lower(kind)}, and surface {surface.Path} is a {Lower(surface.Kind)}");
        // the sign of a row: a ledger's is its baseline, a journal's is declared and may be absent
        if (!surface.AllColumns().Any(c => c.Type == ColumnType.Direction))
            throw new InvalidOperationException(
                $"{file}: surface {surface.Path} has no field of type 'direction'. A '{TypeName}' report reads the sign of a row: what came in, what went out");
        if (!choices)
        {
            foreach (var (key, list) in new[] { ("groups", Groups), ("data", Data), ("defaults", Defaults.Groups.Concat(Defaults.Data).ToList()) })
                if (list.Count > 0)
                    throw new InvalidOperationException(
                        $"{file}: '{key}' on a '{TypeName}' report. Its rows are fixed - the user chooses nothing to group or show");
        }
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
    private String TypeName => Camel(Type);
    private static String Camel(ReportType type) => $"{Char.ToLowerInvariant(type.ToString()[0])}{type.ToString()[1..]}";

    private static String Lower(TableKind kind) => kind.ToString().ToLowerInvariant();
}
