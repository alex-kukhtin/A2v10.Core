// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Dynamic;

using A2v10.Metadata;

namespace A2v10.Metadata.Tests;

/* A pivot: a turnover laid across one key the author fixes. The measure and the number of a cell are picked one
 * each; the rows, the edge and the cells are one #tmpturn; the width is refused before the result.
 */
public class PivotTests
{
    static async Task<ReportEndpointMetadata> EndpointAsync(String report) =>
        Assert.IsType<ReportEndpointMetadata>(
            await TestHost.GetService<DatabaseMetadataProvider>().GetEndpointAsync(null, "report", report));

    static async Task<PivotReportBuilder> BuilderAsync(String report, Action<dynamic>? set = null)
    {
        var builder = Assert.IsType<PivotReportBuilder>(BaseReportBuilder.Create(TestHost.Services,
            await EndpointAsync(report), new AppPlatformId(typeof(Int64)), useGrants: false));
        dynamic query = new ExpandoObject();
        set?.Invoke(query);
        builder.SetGrouping(query);
        return builder;
    }

    static async Task<String> SqlAsync(String report, Action<dynamic>? set = null) =>
        (await BuilderAsync(report, set)).CreateSqlText();

    [Theory]
    [InlineData("stockpivot")]
    [InlineData("stockmonths")]
    public async Task A_pivot_passes_every_stage(String report)
    {
        var result = await new EndpointValidator(
            TestHost.GetService<DatabaseMetadataProvider>(),
            TestHost.GetService<A2v10.Infrastructure.IAppCodeProvider>(),
            TestHost.Services,
            TestHost.GetService<A2v10.Infrastructure.ILocalizer>()).ValidateAsync($"/report/{report}");

        Assert.Null(result.Error);
    }

    // the echo carries what the run was built for, so the radios of the page bind it; no list of measures is offered
    [Fact]
    public async Task The_measure_and_the_cell_are_echoed_one_each()
    {
        var sql = await SqlAsync("stockpivot", q => { q.Group = "Item"; q.Data = "Sum"; q.Cell = "in"; });

        Assert.Contains("[Data] = N'Sum', [Cell] = N'in', ", sql);
        Assert.DoesNotContain("DataInfo", sql);
        Assert.Contains("[GroupingInfo!TGInfo!Array]", sql);
    }

    [Fact]
    public async Task A_pivot_opens_on_its_defaults()
    {
        var sql = await SqlAsync("stockpivot");

        Assert.Contains("[Data] = N'Qty', [Cell] = N'end', ", sql);
    }

    [Fact]
    public async Task A_number_of_a_cell_outside_the_five_is_refused()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => BuilderAsync("stockpivot", q => q.Cell = "turn"));

        Assert.Contains("Known: start, in, out, net, end", ex.Message);
    }

    [Fact]
    public async Task Two_measures_are_refused()
    {
        var builder = await BuilderAsync("stockpivot", q => q.Data = "Qty!Sum");

        var ex = Assert.Throws<InvalidOperationException>(() => builder.CreateSqlText());
        Assert.Contains("one measure", ex.Message);
    }

    // the rows and the cells are one rollup of one #tmpturn; a cell finds its row by the node's key, shown rows only
    [Fact]
    public async Task The_cells_are_the_rollup_of_the_rows_with_the_key_held()
    {
        var sql = await SqlAsync("stockpivot", q => q.Group = "Agent!Item");

        Assert.Equal(1, Count(sql, "create table #tmpturn("));
        Assert.Contains("group by rollup([Agent], [Item])", sql);
        Assert.Contains("group by [Store], rollup([Agent], [Item])", sql);
        Assert.Contains("inner join #pivot p on p.[Id] = concat(N'[', T.[Agent], N':', T.[AgentGrp], N'|', T.[Item], N':', T.[ItemGrp], N']') and p.[Shown] = 1", sql);
        Assert.Contains("[!TRepData.Cells!ParentId] = p.[Id]", sql);
    }

    // every column on every shown row, null where no number lies: the reader fills nothing, so a key and a name are the same everywhere
    [Fact]
    public async Task Every_row_has_every_column()
    {
        var sql = await SqlAsync("stockmonths");

        Assert.Contains("cross join (select distinct [DateMonth] from #cells) k", sql);
        Assert.Contains("left join #cells c on c.[ParentId] = p.[Id] and (c.[DateMonth] = k.[DateMonth] or c.[DateMonth] is null and k.[DateMonth] is null)", sql);
        Assert.Contains("[Key!!Key] = k.[DateMonth]", sql);
    }

    // an empty value of a dimension is a column: a key that is not null, the label of its NoData
    [Fact]
    public async Task Not_specified_is_a_column_of_a_dimension()
    {
        var sql = await SqlAsync("stockpivot");

        Assert.Contains("[Key!!Key] = isnull(cast(k.[Store] as nvarchar(255)), N'')", sql);
        Assert.Contains("N'@[Store.NoData]'", sql);
        Assert.Contains("@[Store.NoData]", (await BuilderAsync("stockpivot")).DataKeys());
    }

    [Fact]
    public async Task A_dimension_too_wide_is_refused_by_its_count()
    {
        var sql = await SqlAsync("stockpivot");

        Assert.Contains("declare @columns int = (select count(distinct c.[Store]) + max(case when c.[Store] is null then 1 else 0 end) from #cells c);", sql);
        Assert.Contains($"if @Run = 1 and @columns > {PivotReportBuilder.MaxColumns}", sql);
        Assert.Contains("N'UI:@[Report.Error.TooWide] '", sql);
    }

    // time is known from the period: the refusal comes before anything is summed
    [Fact]
    public async Task Time_too_wide_is_refused_from_the_period()
    {
        var sql = await SqlAsync("stockmonths");

        var refusal = sql.IndexOf("if @Run = 1 and datediff(month, @From, @To) + 1 > 31", StringComparison.Ordinal);
        Assert.True(refusal >= 0);
        Assert.True(refusal < sql.IndexOf("create table #tmpturn(", StringComparison.Ordinal));
        Assert.DoesNotContain("@columns", sql);
    }

    /* Time is dense: every bucket of the period by every key with rows before @end, at the finest grain picked,
     * so a day of March never meets February; the bucket across is held in every cell, the window always applies.
     */
    [Fact]
    public async Task Every_bucket_of_the_period_is_a_column()
    {
        var sql = await SqlAsync("stockmonths", q => q.Group = "Item!Date.Day");

        Assert.Contains("select cast(@From as date)", sql);
        Assert.Contains("select dateadd(day, 1, C.[Day]) from C where dateadd(day, 1, C.[Day]) < @end", sql);
        Assert.Contains("[DateDay] = cast(C.[Day] as date), [DateMonth] = datefromparts(year(C.[Day]), month(C.[Day]), 1)", sql);
        Assert.Contains("option (maxrecursion 0)", sql);
        Assert.Contains("where T.[DateMonth] is not null", sql);
        Assert.Contains("order by R.[DateDay], R.[DateMonth] rows between unbounded preceding and 1 preceding", sql);
    }

    // a count beside the measure: its start adds what came in and what went out
    [Fact]
    public async Task The_rows_behind_a_number_are_counted_beside_it()
    {
        var sql = await SqlAsync("stockmonths", q => q.Group = "Item");

        Assert.Contains("[StartN] int, [InN] int, [OutN] int", sql);
        Assert.Contains("count(*)", sql);
        Assert.Contains("sum(R.[StartN] + R.[InN] + R.[OutN]) over", sql);
        Assert.Contains("sum(R.[StartSum] + R.[InSum] - R.[OutSum]) over", sql);
    }

    // across time a stock's edge is the balance at the other end of the period
    [Theory]
    [InlineData("end", "[Edge] = T.[StartSum]")]
    [InlineData("start", "[Edge] = T.[StartSum] + T.[InSum] - T.[OutSum]")]
    [InlineData("net", "[Edge] = T.[InSum] - T.[OutSum]")]
    public async Task Across_time_the_edge_of_a_stock_is_the_other_end(String cell, String edge)
    {
        var sql = await SqlAsync("stockmonths", q => { q.Group = "Item"; q.Cell = cell; });

        Assert.Contains(edge, sql);
    }

    [Fact]
    public async Task Across_a_dimension_the_edge_is_the_total()
    {
        var sql = await SqlAsync("stockpivot", q => q.Cell = "end");

        Assert.Contains("[Edge] = T.[StartQty] + T.[InQty] - T.[OutQty]", sql);
    }

    [Fact]
    public async Task The_template_sends_the_picks_and_places_the_edge()
    {
        var months = Assert.IsType<PivotReportBuilder>(BaseReportBuilder.Create(TestHost.Services,
            await EndpointAsync("stockmonths"), new AppPlatformId(typeof(Int64)), useGrants: false)).CreateTemplate();
        var stores = Assert.IsType<PivotReportBuilder>(BaseReportBuilder.Create(TestHost.Services,
            await EndpointAsync("stockpivot"), new AppPlatformId(typeof(Int64)), useGrants: false)).CreateTemplate();

        Assert.Contains("filter.Data = repFilter.Data;", months);
        Assert.Contains("filter.Cell = repFilter.Cell;", months);
        Assert.DoesNotContain("DataInfo", months);
        Assert.Contains("'TRepData.$EdgeFirst': edgeFirst", months);
        Assert.DoesNotContain("$EdgeFirst", stores);
    }

    // the header of the cells is what they hold; the measure joins it only when the report offers a choice of one
    [Fact]
    public async Task The_header_names_the_measure_only_when_there_is_a_choice()
    {
        static async Task<String> TemplateAsync(String report) => Assert.IsType<PivotReportBuilder>(BaseReportBuilder.Create(TestHost.Services,
            await EndpointAsync(report), new AppPlatformId(typeof(Int64)), useGrants: false)).CreateTemplate();
        var two = await TemplateAsync("stockpivot");
        var one = await TemplateAsync("stocksums");

        Assert.Contains("const cell = { start: `@[Pivot.Start]`, in: `@[TurnOver.In]`, out: `@[TurnOver.Out]`, net: `@[Pivot.Net]`, end: `@[Pivot.End]` };", two);
        Assert.Contains("(data[this.Filter.Data] || '').toLowerCase()", two);
        Assert.Contains("return cell[this.Filter.Cell] || '';", one);
        Assert.DoesNotContain("const data", one);
    }

    static async Task<String> RefusedAsync(ReportMetadata report)
    {
        var surface = (await EndpointAsync("stockpivot")).Surface;
        return Assert.Throws<InvalidOperationException>(() => report.Check("report/x/metadata.json", surface)).Message;
    }

    static ReportMetadata Pivot(String? cols = "Store", PivotCell? cell = PivotCell.End, List<String>? data = null, List<String>? groups = null) => new()
    {
        Type = ReportType.Pivot,
        Groups = groups ?? ["Item"],
        Cols = cols,
        Data = ["Qty", "Sum"],
        Defaults = new() { Data = data ?? ["Qty"], Cell = cell }
    };

    [Fact]
    public async Task A_pivot_without_cols_is_refused() =>
        Assert.Contains("has no 'cols'", await RefusedAsync(Pivot(cols: null)));

    [Fact]
    public async Task Cols_on_a_turnover_are_refused() =>
        Assert.Contains("'cols' on a 'turnover' report", await RefusedAsync(new ReportMetadata() { Type = ReportType.Turnover, Groups = ["Item"], Cols = "Store" }));

    [Fact]
    public async Task Cols_that_are_not_a_reference_are_refused() =>
        Assert.Contains("cols: 'Qty' is not a reference", await RefusedAsync(Pivot(cols: "Qty")));

    [Fact]
    public async Task Cols_in_groups_too_are_refused() =>
        Assert.Contains("cols: 'Store' is in 'groups' too", await RefusedAsync(Pivot(groups: ["Item", "Store"])));

    [Fact]
    public async Task A_pivot_without_a_cell_to_open_on_is_refused() =>
        Assert.Contains("has no 'defaults.cell'", await RefusedAsync(Pivot(cell: null)));

    [Fact]
    public async Task A_pivot_opens_on_one_measure() =>
        Assert.Contains("defaults.data: a 'pivot' report opens on one measure", await RefusedAsync(Pivot(data: ["Qty", "Sum"])));

    static Int32 Count(String text, String what)
    {
        var count = 0;
        for (var ix = text.IndexOf(what, StringComparison.Ordinal); ix >= 0; ix = text.IndexOf(what, ix + 1, StringComparison.Ordinal))
            count++;
        return count;
    }
}
