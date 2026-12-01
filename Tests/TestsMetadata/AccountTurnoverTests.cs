// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Dynamic;

using A2v10.Metadata;
using A2v10.Services;

namespace A2v10.Metadata.Tests;

/* The account turnover: the account is a filter the type adds, required; the groups are chosen and the
 * measure is not; every node lays out its own balance, and the cross finds its node by one key.
 */
public class AccountTurnoverTests
{
    static async Task<ReportEndpointMetadata> EndpointAsync() =>
        Assert.IsType<ReportEndpointMetadata>(
            await TestHost.GetService<DatabaseMetadataProvider>().GetEndpointAsync(null, "report", "agentaccount"));

    static async Task<String> SqlAsync(String group)
    {
        var builder = Assert.IsType<AccountTurnoverReportBuilder>(BaseReportBuilder.Create(TestHost.Services,
            await EndpointAsync(), new AppPlatformId(typeof(Int64)), useGrants: false));
        dynamic query = new ExpandoObject();
        query.Group = group;
        builder.SetGrouping(query);
        return builder.CreateSqlText();
    }

    [Fact]
    public async Task The_account_is_the_first_filter_and_a_required_one()
    {
        var report = (await EndpointAsync()).Report;

        Assert.Equal(new[] { "Acc", "Company" }, report.Filters);
        Assert.Equal(new[] { "Acc", "Company" }, report.Required);
    }

    [Fact]
    public async Task A_run_without_an_account_is_refused_by_the_batch()
    {
        var sql = await SqlAsync("Agent");

        Assert.Contains($"""
            if @Run = 1 and (@$Acc is null or @$Company is null)
                {SqlExtensions.UserError("Report.Error.FilterRequired")}
            """, sql);
    }

    // a run reloads the page, and a page the server refuses is a tab the shell closes: the page stops first
    [Fact]
    public async Task A_run_without_an_account_is_stopped_on_the_page()
    {
        var builder = BaseReportBuilder.Create(TestHost.Services, await EndpointAsync(), new AppPlatformId(typeof(Int64)), useGrants: false);

        var template = builder.CreateTemplate();
        Assert.Contains("'Filter.Acc': `@[Error.Required]`,\n'Filter.Company': `@[Error.Required]`", template);
        Assert.Contains("if (this.$invalid) {", template);
    }

    // a split account is laid out per object before a node sums it: grouped by item, 361 keeps debt and advance apart
    [Fact]
    public async Task A_node_lays_out_its_balance_at_the_split_grain()
    {
        var sql = await SqlAsync("Item");

        Assert.Contains("group by rollup(j.[Item]), k.[Agent]", sql);
        Assert.Contains("a on a.[Id] = @$Acc", sql);
    }

    // one expression in the main set and in the cross: the cross row finds its node by it, on every level
    [Fact]
    public async Task The_cross_finds_its_node_by_the_same_key()
    {
        var sql = await SqlAsync("Agent!Item");

        Assert.Contains("[Id!!Id] = concat(N'[', T.[Agent], N':', T.[AgentGrp], N'|', T.[Item], N':', T.[ItemGrp], N']')", sql);
        Assert.Contains("[!TRepData.DtCross!ParentId] = concat(N'[', j.[Agent], N':', grouping(j.[Agent]), N'|', j.[Item], N':', grouping(j.[Item]), N']')", sql);
        Assert.Contains("[!TRepData.CtCross!ParentId]", sql);
        Assert.Contains("j.[InOut] = -1 and j.[CorrAcc] is not null", sql);
        Assert.Contains("group by j.[CorrAcc], rollup(j.[Agent], j.[Item])", sql);
    }

    // the groups are offered, the measure is not: no list of data reaches the page
    [Fact]
    public async Task The_groups_are_offered_and_the_measure_is_not()
    {
        var sql = await SqlAsync("Agent");

        Assert.Contains("[GroupingInfo!TGInfo!Array]", sql);
        Assert.DoesNotContain("DataInfo", sql);
        Assert.Contains("[Group] = N'Agent'", sql);
    }

    [Fact]
    public async Task A_report_of_an_account_passes_every_stage()
    {
        var result = await new EndpointValidator(
            TestHost.GetService<DatabaseMetadataProvider>(),
            TestHost.GetService<A2v10.Infrastructure.IAppCodeProvider>(),
            TestHost.Services,
            TestHost.GetService<A2v10.Infrastructure.ILocalizer>()).ValidateAsync("/report/agentaccount");

        Assert.Null(result.Error);
    }

    static async Task<String> RefusedAsync(ReportMetadata report)
    {
        var surface = (await EndpointAsync()).Surface;
        return Assert.Throws<InvalidOperationException>(() => report.Check("report/x/metadata.json", surface)).Message;
    }

    [Fact]
    public async Task A_measure_on_an_account_turnover_is_refused_at_load() =>
        Assert.Contains("'data' on a 'accountTurnover' report. Its numbers are fixed",
            await RefusedAsync(new ReportMetadata() { Type = ReportType.AccountTurnover, Groups = ["Agent"], Data = ["Sum"] }));

    [Theory]
    [InlineData("filters")]
    [InlineData("required")]
    public async Task The_account_written_in_the_file_is_refused_at_load(String key)
    {
        var report = key == "filters"
            ? new ReportMetadata() { Type = ReportType.AccountTurnover, Groups = ["Agent"], Filters = ["Acc"] }
            : new ReportMetadata() { Type = ReportType.AccountTurnover, Groups = ["Agent"], Required = ["Acc"] };

        Assert.Contains($"{key}: 'Acc' - a 'accountTurnover' report adds it itself", await RefusedAsync(report));
    }
}
