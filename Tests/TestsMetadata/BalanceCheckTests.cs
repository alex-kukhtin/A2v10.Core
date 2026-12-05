// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Dynamic;

using A2v10.Metadata;
using A2v10.Services;

namespace A2v10.Metadata.Tests;

/* Where a balance went to the wrong side: a row per account and object, the rule the chart's NormalBalance,
 * the check the end of every day. TestApp: report/balancecheck over ledger/national.
 */
public class BalanceCheckTests
{
    static DatabaseMetadataProvider Metadata => TestHost.GetService<DatabaseMetadataProvider>();

    static async Task<ReportEndpointMetadata> EndpointAsync() =>
        Assert.IsType<ReportEndpointMetadata>(await Metadata.GetEndpointAsync(null, "report", "balancecheck"));

    static async Task<BalanceCheckReportBuilder> BuilderAsync()
    {
        var builder = Assert.IsType<BalanceCheckReportBuilder>(BaseReportBuilder.Create(TestHost.Services,
            await EndpointAsync(), new AppPlatformId(typeof(Int64)), useGrants: false));
        builder.SetGrouping(new ExpandoObject());
        return builder;
    }

    // without an account - every account
    [Fact]
    public async Task The_account_is_the_type_s_own_filter_and_optional()
    {
        var report = (await EndpointAsync()).Report;

        Assert.Equal(new[] { "Acc", "Company" }, report.Filters);
        Assert.Empty(report.Required);
    }

    // every reference the author declares but who wrote it - the company stays - in the author's order, the currency last
    [Fact]
    public async Task The_object_is_every_reference_of_the_leg()
    {
        var grain = BalanceCheckReportBuilder.Grain((await EndpointAsync()).Surface).Select(c => c.Name);

        Assert.Equal(new[] { "Company", "Item", "Agent", "Currency" }, grain);
    }

    [Fact]
    public async Task A_row_names_the_account_and_the_object()
    {
        var builder = await BuilderAsync();

        Assert.Equal("Acc", builder.RowGroups[0]);
        Assert.Equal(1, builder.RowDepth);
        Assert.Equal(new[] { "MinBalance", "End" }, builder.RowNumbers);
        Assert.Equal(new[] { "FirstDate", "MinDate" }, builder.RowDetails);
        Assert.Empty(builder.SummaryNumbers);
    }

    // Both and Split have no wrong side: an advance on 631 is a debit balance by right
    [Fact]
    public async Task Only_an_account_with_one_side_is_read()
    {
        var sql = (await BuilderAsync()).CreateSqlText();

        Assert.Contains("and a.[NormalBalance] in (N'Debit', N'Credit')", sql);
        Assert.Contains("[Side] = iif(a.[NormalBalance] = N'Debit', 1, -1)", sql);
    }

    // the end of every day with legs, the history before the period too - not collapsed into its start
    [Fact]
    public async Task Every_day_is_checked_the_history_included()
    {
        var sql = (await BuilderAsync()).CreateSqlText();

        Assert.Contains("group by j.[Acc], j.[Company], j.[Item], j.[Agent], j.[Currency], j.[Date]", sql);
        Assert.Contains("order by M.[Day] rows unbounded preceding", sql);
        Assert.Contains("where C.[Worst] = 1 and C.[Own] < 0", sql);
    }

    // a minus carried into the period is dated by when it began, not by the 1st
    [Fact]
    public async Task A_minus_carried_into_the_period_is_dated_by_its_start()
    {
        var sql = (await BuilderAsync()).CreateSqlText();

        Assert.Contains("[RunStart] = min(iif(V.[Day] < @From and (V.[LastRight] is null or V.[Day] > V.[LastRight]), V.[Day], null))", sql);
        Assert.Contains("[FirstDay] = iif(S.[LastBefore] is not null and (S.[LastRight] is null or S.[LastRight] < S.[LastBefore]), S.[RunStart], S.[FirstIn])", sql);
        Assert.Contains("where S.[Day] >= @From or S.[Day] = S.[LastBefore]", sql);
    }

    [Fact]
    public async Task A_check_passes_every_stage()
    {
        var result = await new EndpointValidator(Metadata,
            TestHost.GetService<A2v10.Infrastructure.IAppCodeProvider>(),
            TestHost.Services,
            TestHost.GetService<A2v10.Infrastructure.ILocalizer>()).ValidateAsync("/report/balancecheck");

        Assert.Null(result.Error);
    }
}
