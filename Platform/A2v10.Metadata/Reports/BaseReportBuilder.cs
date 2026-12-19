// Copyright © 2025 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Data.Common;
using System.Dynamic;
using System.Linq;

using Microsoft.Extensions.DependencyInjection;

using A2v10.Data.Core.Extensions;
using A2v10.Data.Interfaces;
using A2v10.Infrastructure;

namespace A2v10.Metadata;

// one of a few the screen picks: its name in the url and the echo, what it may be, what the report opens on
internal sealed record ReportChoice(String Name, IReadOnlyList<String> Values, String Default);

internal abstract class BaseReportBuilder(IServiceProvider serviceProvider, ReportMetadata report, TableMetadata source, AppPlatformId platformId)
{
    protected IServiceProvider _serviceProvider = serviceProvider;
#pragma warning disable IDE1006 // Naming Styles
    protected TableMetadata _source => source;
    protected ReportMetadata _report => report;
    protected IDbContext _dbContext => _serviceProvider.GetRequiredService<IDbContext>();
    protected ICurrentUser _currentUser => _serviceProvider.GetRequiredService<ICurrentUser>();

    protected ReportGrouping _grouping = default!;
#pragma warning restore IDE1006 // Naming Styles

    // the report's own address: the right is on it, not on the surface it reads
    internal required String Path { get; init; }
    internal required Boolean UseGrants { get; init; }

    // a report only reads
    protected String GateSql() => UseGrants ? Gate.View.Sql(Path) : String.Empty;

    internal String CreateField(ReportItemMetadata item, String? prefix = null) => $"[{prefix}{item.Field}] {SqlType(item)}";

    // a temporary table cannot use the alias type: platformid is its base
    protected String SqlType(ReportItemMetadata item)
    {
        var dt = item.DataType.ToSqlDataType();
        return dt == "platformid" ? platformId.SqlTypeName : dt;
    }

    // a filter is a reference: typed as its key, empty is 'not picked' - the WHERE reads null as no filter
    protected void AddFilterParameters(DbParameterCollection dbprms, ExpandoObject prms)
    {
        foreach (var f in _grouping.Filters)
            dbprms.AddReference(SqlExtensions.ColumnParam(f.Column), f.DataType, platformId,
                prms.Get<Object>(f.Column)?.ToString());
    }

    /* What the filters start on, and what a run cannot go without. A start is for the page that opens
     * (no Run): a run is exactly its url, so a filter the user cleared stays cleared, and report_query,
     * always a run, gets no preset. The refusal is the batch's, so the page ($alertUi) and the model
     * read the one judge.
     */
    protected String FilterStartSql()
    {
        var initials = _report.InitialValues
            .Select(x => (Name: x.Key, Initial: x.Value, Column: _source.AllColumns().First(c => c.Name == x.Key)))
            .ToList();
        // a variable for what is computed first, as a record's (SqlInitialValue): an expression, a profile slot
        IEnumerable<String> declares = initials.Where(x => x.Initial.Source is InitialSource.Sql or InitialSource.Profile)
            .Select(x => x.Initial.Source == InitialSource.Sql
                ? $"declare @Init{x.Name} {x.Column.SqlDataType()} = ({x.Initial.Value});"
                : $"declare @Init{x.Name} {x.Column.SqlDataType()};");
        var slots = initials.Where(x => x.Initial.Source == InitialSource.Profile)
            .Select(x => ($"@Init{x.Name}", x.Initial.Value)).ToList();
        if (slots.Count > 0)
            declares = declares.Append(SqlExtensions.ProfileReadSql(slots));
        var sets = initials.Select(x =>
            $"set {SqlExtensions.ColumnParam(x.Name)} = isnull({SqlExtensions.ColumnParam(x.Name)}, {x.Column.SqlInitialValue(x.Initial)});");
        var start = initials.Count == 0 ? String.Empty : $"""
            if isnull(@Run, 0) = 0
            begin
            {String.Join("\n", declares.Concat(sets))}
            end;
            """;
        var refuse = _report.Required.Count == 0 ? String.Empty : $"""
            if @Run = 1 and ({String.Join(" or ", _report.Required.Select(r => $"{SqlExtensions.ColumnParam(r)} is null"))})
                {SqlExtensions.UserError("Report.Error.FilterRequired")}
            """;
        return $"{start}\n{refuse}";
    }

    /* What a report TYPE means to the query and the template. The runtime asks on its way to the data
     * and the validator on its way to the screen; the page half is ReportPage.Create, and the
     * validator builds both for every report, so a fourth type taught to one of the two fails there.
     */
    internal static BaseReportBuilder Create(IServiceProvider serviceProvider,
        ReportEndpointMetadata endpoint, AppPlatformId platformId, Boolean useGrants) => endpoint.Report.Type switch
    {
        ReportType.Turnover => new TurnoverReportBuilder(serviceProvider, endpoint.Report, endpoint.Surface, platformId) { Path = endpoint.Path, UseGrants = useGrants },
        ReportType.TrialBalance => new TrialBalanceReportBuilder(serviceProvider, endpoint.Report, endpoint.Surface, platformId) { Path = endpoint.Path, UseGrants = useGrants },
        ReportType.Chessboard => new ChessboardReportBuilder(serviceProvider, endpoint.Report, endpoint.Surface, platformId) { Path = endpoint.Path, UseGrants = useGrants },
        ReportType.AccountTurnover => new AccountTurnoverReportBuilder(serviceProvider, endpoint.Report, endpoint.Surface, platformId) { Path = endpoint.Path, UseGrants = useGrants },
        ReportType.AccountSchema => new AccountSchemaReportBuilder(serviceProvider, endpoint.Report, endpoint.Surface, platformId) { Path = endpoint.Path, UseGrants = useGrants },
        ReportType.AccountEntries => new AccountEntriesReportBuilder(serviceProvider, endpoint.Report, endpoint.Surface, platformId) { Path = endpoint.Path, UseGrants = useGrants },
        ReportType.AccountCard => new AccountCardReportBuilder(serviceProvider, endpoint.Report, endpoint.Surface, platformId) { Path = endpoint.Path, UseGrants = useGrants },
        ReportType.BalanceCheck => new BalanceCheckReportBuilder(serviceProvider, endpoint.Report, endpoint.Surface, platformId) { Path = endpoint.Path, UseGrants = useGrants },
        ReportType.Pivot => new PivotReportBuilder(serviceProvider, endpoint.Report, endpoint.Surface, platformId) { Path = endpoint.Path, UseGrants = useGrants },
        _ => throw new NotImplementedException($"Invalid Report type '{endpoint.Report.Type}' for {endpoint.Path}")
    };

    /* The keys the query writes into the data, which no page shows before a run - none, unless the
     * type's query writes one (ReportGrouping.ReferenceWithGrouping).
     */
    internal virtual IEnumerable<String> DataKeys() => [];

    /* The picks the query is built for - which groups, which data - resolved against the surface.
     * The page resolves its own from the same url (ReportPage.Create).
     */
    internal void SetGrouping(ExpandoObject prms) =>
        _grouping = new ReportGrouping(_report, _source, prms);

    public async Task<IDataModel> LoadReportModelAsync(String? dataSource, ExpandoObject prms)
    {
        SetGrouping(prms);
        return await _dbContext.LoadModelSqlAsync(dataSource, CreateSqlText(), dbprms =>
        {
            dbprms.AddBigInt("@UserId", _currentUser.Identity.Id);
            dbprms
             .AddDateFromQuery("@From", prms, "From")
             .AddDateFromQuery("@To", prms, "To")
             .AddBitFromQuery("@Run", prms, "Run")
             .AddStringFromQuery("@Tab", prms, "Tab");
            AddFilterParameters(dbprms, prms);
        });
    }

    // the statements between the period and the echo of the filters; @From, @end and @Run are declared
    protected abstract String CreateBodySql();

    /* The frame every type shares: the gate, the period, the start and the refusal of the filters, the
     * echo of what was asked, the objects the filters point at; the picks offered when there are any.
     */
    internal String CreateSqlText()
    {
        var filterFields = _grouping.Filters.Select(f => $"[{f.Column}!T{f.Column}!RefId] = {SqlExtensions.ColumnParam(f.Column)}");
        var filterSql = filterFields.Any() ? $"{String.Join(", ", filterFields)}, " : String.Empty;
        var groupSql = _report.ChoosesGroups ? $"[Group] = N'{_grouping.GroupColumns()}', " : String.Empty;

        return $"""
        set nocount on;
        set transaction isolation level read uncommitted;
        {GateSql()}

        declare @now date = getdate();
        set @From = isnull(@From, datefromparts(year(@now), month(@now), 1));
        set @To = isnull(@To, eomonth(@From));
        declare @end date = dateadd(day, 1, @To);
        {FilterStartSql()}

        {CreateBodySql()}

        select [Filter!TFilter!Object] = null, {filterSql}{groupSql}{String.Concat(Choices.Select(c => $"[{c.Name}] = N'{Picked(c)}', "))}
            [Period.From!TPeriod!] = @From, [Period.To!TPeriod!] = @To, Run = @Run, Tab = @Tab;

        {_grouping.FilterMapsSql()}

        {_grouping.RepInfoSql(_report.ChoosesGroups, _report.ChoosesData && Choices.All(c => c.Name != DataChoice))}
        """;
    }

    /* What the screen picks one of, beside the groups and the filters: the name the url and the echo carry it by,
     * the values, the one the run was built for. The page binds the echo, report_info lists them, report_query takes
     * them by name - so none of the three asks the type. A measure picked one of is a choice too, and then no list
     * of measures is offered. A value is a declared name, so the echo can be SQL text.
     */
    internal virtual IReadOnlyList<ReportChoice> Choices => [];
    protected virtual String Picked(ReportChoice choice) => choice.Default;
    internal const String DataChoice = "Data";

    /* What a type means to the model, the third half beside the query and the page. Here and not in the tools
     * so that they never ask the type; abstract, so a fourth type does not build without it.
     */
    // what a row holds and how to read it, in the words of the row's own names
    internal abstract String Reading { get; }
    internal virtual IEnumerable<String> Measures => _report.Data;
    internal abstract IEnumerable<String> RowNumbers { get; }
    // the numbers over all rows: a row's own, unless the total holds what no row does (an account schema's balance)
    internal virtual IEnumerable<String> SummaryNumbers => RowNumbers;
    // what a row carries besides its numbers: nothing to sort or sum by
    internal virtual IEnumerable<String> RowDetails => [];
    // the details the total holds too (a pivot's cells: the total row of the screen); a date or a cross per row - not
    internal virtual IEnumerable<String> SummaryDetails => [];
    // what a row is per, after the load: the depth of the tree, each level one name
    internal virtual IReadOnlyList<String> RowGroups => [.. _grouping.Grouping.Select(c => c.Column)];
    // a group's node under its field: a time key's has no dot (ReportItemMetadata.Field)
    internal virtual ExpandoObject? RowGroup(ExpandoObject node, String group) =>
        node.Get<ExpandoObject>(_grouping.Grouping.FirstOrDefault(c => c.Column == group)?.Field ?? group);
    // the levels of the tree down to a row: a level per group, unless a flat row names several (a list of entries)
    internal virtual Int32 RowDepth => RowGroups.Count;

    // what a page computes on the client: template properties, and the functions they name
    protected virtual String TemplateProperties => String.Empty;
    protected virtual String TemplateFunctions => String.Empty;

    /* A report behind a number: this report's filters as they stand, the row's account, a run - the
     * address report_query gives (ReportQueryTool.Url). A tab per address, so one number opens one report.
     * 'row' is the node the page hands; a total has no Id and adds no account.
     */
    private String OpenFunction(String command, String path) => $$"""
        function {{command}}(row) {
            const f = this.Filter;
            this.$ctrl.$navigate('{{path}}/index', { Id: 0, Period: f.Period, {{String.Concat(_report.Filters.Select(n => $"{n}: f.{n}, "))}}{{_report.RowAccount}}: row.Id, Run: true });
        }
        """;

    private IEnumerable<(String Command, String Path)> Opens =>
        _report.Entries.Select((p, i) => (ReportMetadata.EntriesCommand(i), p))
            .Concat(_report.DrilldownTargets.Select((p, i) => (ReportMetadata.DrilldownCommand(i), p)));

    public virtual String CreateTemplate()
    {
        // each axis the type offers is picked, and a run without a pick on it is refused before it starts
        var groups = _report.ChoosesGroups ? """
            let group = this.GroupingInfo.filter(f => f.Checked).map(f => f.Id).join('!');
            if (!group) {
                ctrl.$alert(`@[Report.Error.AtLeastGroup]`);
                return;
            }
            filter.Group = group;
            """ : String.Empty;
        // a choice is sent as it stands in the echo: one value, no list to collect
        var picks = String.Concat(Choices.Select(c => $"filter.{c.Name} = repFilter.{c.Name};\n"));
        var data = _report.ChoosesData && Choices.All(c => c.Name != DataChoice) ? """
            let datinfo = this.DataInfo.filter(f => f.Checked).map(f => f.Id).join('!');
            if (!datinfo) {
                ctrl.$alert(`@[Report.Error.AtLeastData]`);
                return;
            }
            filter.Data = datinfo;
            """ : String.Empty;
        // a run is a reload of the page, and a page that fails to load is a tab the shell closes:
        // the server refusal stays for report_query and a bare url, the page stops before it.
        // The required filters are the page's only validators, so an invalid page is an empty one of them
        var validators = String.Join(",\n", _report.Required.Select(r => $"'Filter.{r}': `@[Error.Required]`"));
        var choices = $$"""
            if (this.$invalid) {
                ctrl.$alert(`@[Report.Error.FilterRequired]`);
                return;
            }
            let filter = {
                Run : true,
                Tab : repFilter.Tab
            };
            {{groups}}
            {{data}}
            {{picks}}
            """;

        return $$"""
        const utils = require("std:utils");
        const template = {
            options: {
                noDirty: true
            },
            properties: {
                'TRoot.$$Dirty': Boolean,
                'TRoot.$$Loading': Boolean,
                'TRoot.$AlertVisible'() { return this.$$Dirty && !this.$$Loading && this.Filter.Run; },
                'TRoot.$SheetPageClass'() { return this.$AlertVisible ? 'sheet-dirty' : undefined },
                {{TemplateProperties}}
            },
            validators: {
                {{validators}}
            },
            commands: {
                generate{{String.Concat(Opens.Select(o => $", {o.Command}"))}}
            },
            events: {
                'Model.dirty.change': modelChanged
            }
        };

        module.exports = template;

        function modelChanged(dirty, prop) {
        	if (!dirty) return;
        	if (prop === 'Filter.Tab')
        		return;
        	this.$$Dirty = true;
        }
        
        function generate() {
            const ctrl = this.$ctrl;
            
            let repFilter = this.Filter;

        {{choices}}
            this.$$Loading = true;
            let defNames = ['Run', 'Tab'];

            for (let fld of Object.getOwnPropertyNames(repFilter)
                .filter(f => !f.startsWith('_') && !f.startsWith('$') && !defNames.includes(f))) {
                if (fld === 'Period')
                    filter[fld] = repFilter.Period.format('DateUrl');
                else if (utils.isObjectExact(repFilter[fld]))   
                    filter[fld] = repFilter[fld].Id;
            }
            ctrl.$requery(filter);
        }

        {{TemplateFunctions}}

        {{String.Join("\n", Opens.Select(o => OpenFunction(o.Command, o.Path)))}}
        """;
    }

}
