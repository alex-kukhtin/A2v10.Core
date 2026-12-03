// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Dynamic;

using A2v10.Metadata;
using A2v10.Services;

namespace A2v10.Metadata.Tests;

/* The account schema: the account is a filter the type adds, required, and nothing is chosen; the balance
 * is the total's alone, laid out at the split grain, and a row is a corresponding account.
 */
public class AccountSchemaTests
{
    static async Task<ReportEndpointMetadata> EndpointAsync() =>
        Assert.IsType<ReportEndpointMetadata>(
            await TestHost.GetService<DatabaseMetadataProvider>().GetEndpointAsync(null, "report", "agentschema"));

    static async Task<AccountSchemaReportBuilder> BuilderAsync()
    {
        var builder = Assert.IsType<AccountSchemaReportBuilder>(BaseReportBuilder.Create(TestHost.Services,
            await EndpointAsync(), new AppPlatformId(typeof(Int64)), useGrants: false));
        builder.SetGrouping(new ExpandoObject());
        return builder;
    }

    [Fact]
    public async Task The_account_is_the_first_filter_and_a_required_one()
    {
        var report = (await EndpointAsync()).Report;

        Assert.Equal(new[] { "Acc", "Company" }, report.Filters);
        Assert.Equal(new[] { "Acc", "Company" }, report.Required);
    }

    // a split account is laid out per object, then summed into the total: 631 keeps debt and advance apart
    [Fact]
    public async Task The_balance_is_laid_out_at_the_split_grain()
    {
        var sql = (await BuilderAsync()).CreateSqlText();

        Assert.Contains("group by j.[Acc], k.[Agent]", sql);
        Assert.Contains("a on a.[Id] = @$Acc", sql);
    }

    // a row is a leg of the period with another side; the total's turnover is the main set's
    [Fact]
    public async Task A_row_is_a_corresponding_account()
    {
        var sql = (await BuilderAsync()).CreateSqlText();

        Assert.Contains("j.[Date] >= @From and j.[CorrAcc] is not null", sql);
        Assert.Contains("group by j.[CorrAcc]", sql);
        Assert.Contains("[CorrAcc!!GroupMarker] = X.[Grp]", sql);
    }

    // the model reads a row by the corresponding account, and the balance on the summary alone
    [Fact]
    public async Task The_summary_holds_the_balance_and_a_row_does_not()
    {
        var builder = await BuilderAsync();

        Assert.Equal(new[] { "CorrAcc" }, builder.RowGroups);
        Assert.Equal(new[] { "DtSum", "CtSum" }, builder.RowNumbers);
        Assert.Equal(new[] { "DtStart", "CtStart", "DtSum", "CtSum", "DtEnd", "CtEnd" }, builder.SummaryNumbers);
    }

    [Fact]
    public async Task A_schema_of_an_account_passes_every_stage()
    {
        var result = await new EndpointValidator(
            TestHost.GetService<DatabaseMetadataProvider>(),
            TestHost.GetService<A2v10.Infrastructure.IAppCodeProvider>(),
            TestHost.Services,
            TestHost.GetService<A2v10.Infrastructure.ILocalizer>()).ValidateAsync("/report/agentschema");

        Assert.Null(result.Error);
    }

    static async Task<String> RefusedAsync(ReportMetadata report)
    {
        var surface = (await EndpointAsync()).Surface;
        return Assert.Throws<InvalidOperationException>(() => report.Check("report/x/metadata.json", surface)).Message;
    }

    [Fact]
    public async Task Groups_on_an_account_schema_are_refused_at_load() =>
        Assert.Contains("'groups' on a 'accountSchema' report. Its rows are fixed",
            await RefusedAsync(new ReportMetadata() { Type = ReportType.AccountSchema, Groups = ["Agent"] }));

    [Fact]
    public async Task The_account_written_in_the_file_is_refused_at_load() =>
        Assert.Contains("filters: 'Acc' - a 'accountSchema' report adds it itself",
            await RefusedAsync(new ReportMetadata() { Type = ReportType.AccountSchema, Filters = ["Acc"] }));
}
