// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Dynamic;

using A2v10.Metadata;
using A2v10.Services;

namespace A2v10.Metadata.Tests;

/* The entries of an account: the account a required filter of the type, the corresponding one an
 * optional one; a row per leg. 'entries' on a trial balance or a schema leads to it and to a schema,
 * checked at load so that each adds up to the number it opens from.
 */
public class AccountEntriesTests
{
    static DatabaseMetadataProvider Metadata => TestHost.GetService<DatabaseMetadataProvider>();

    static async Task<ReportEndpointMetadata> EndpointAsync(String name) =>
        Assert.IsType<ReportEndpointMetadata>(await Metadata.GetEndpointAsync(null, "report", name));

    static async Task<T> BuilderAsync<T>(String name) where T : BaseReportBuilder
    {
        var builder = Assert.IsType<T>(BaseReportBuilder.Create(TestHost.Services,
            await EndpointAsync(name), new AppPlatformId(typeof(Int64)), useGrants: false));
        builder.SetGrouping(new ExpandoObject());
        return builder;
    }

    [Fact]
    public async Task The_account_is_required_and_the_corresponding_one_is_not()
    {
        var report = (await EndpointAsync("agententries")).Report;

        Assert.Equal(new[] { "Acc", "CorrAcc", "Company" }, report.Filters);
        Assert.Equal(new[] { "Acc", "Company" }, report.Required);
    }

    // a leg is a row; the total is the turnover of the period, one-sided legs in it
    [Fact]
    public async Task A_row_is_a_leg_of_the_period()
    {
        var sql = (await BuilderAsync<AccountEntriesReportBuilder>("agententries")).CreateSqlText();

        Assert.Contains("group by grouping sets ((), (j.[Id], j.[Date], j.[Document], j.[Moniker], j.[Operation], j.[CorrAcc]))", sql);
        Assert.Contains("j.[Date] >= @From and j.[Date] < @end", sql);
        Assert.Contains("(@$CorrAcc is null or j.[CorrAcc] = @$CorrAcc)", sql);
        Assert.DoesNotContain("[CorrAcc] is not null", sql);
    }

    // the model reads a flat row that names three references
    [Fact]
    public async Task A_row_names_its_document_operation_and_corresponding_account()
    {
        var builder = await BuilderAsync<AccountEntriesReportBuilder>("agententries");

        Assert.Equal(new[] { "Document", "Moniker", "Operation", "CorrAcc" }, builder.RowGroups);
        Assert.Equal(1, builder.RowDepth);
        Assert.Equal(new[] { "DtSum", "CtSum" }, builder.RowNumbers);
    }

    [Theory]
    [InlineData("agententries")]
    [InlineData("agentschema")]
    [InlineData("agenttrial")]
    public async Task A_list_and_its_source_pass_every_stage(String name)
    {
        var result = await new EndpointValidator(Metadata,
            TestHost.GetService<A2v10.Infrastructure.IAppCodeProvider>(),
            TestHost.Services,
            TestHost.GetService<A2v10.Infrastructure.ILocalizer>()).ValidateAsync($"/report/{name}");

        Assert.Null(result.Error);
    }

    // the schema's filters as they stand, its row's corresponding account, a run
    [Fact]
    public async Task A_turnover_opens_the_list_with_the_filters_and_the_row()
    {
        var template = (await BuilderAsync<AccountSchemaReportBuilder>("agentschema")).CreateTemplate();

        Assert.Contains("generate, entries0", template);
        Assert.Contains("this.$ctrl.$navigate('/report/agententries/index', { Id: 0, Period: f.Period, Acc: f.Acc, Company: f.Company, CorrAcc: row.Id, Run: true });", template);
    }

    // a command per report, the row the account
    [Fact]
    public async Task A_trial_balance_turnover_opens_its_legs_or_its_schema()
    {
        var template = (await BuilderAsync<TrialBalanceReportBuilder>("agenttrial")).CreateTemplate();

        Assert.Contains("generate, entries0, entries1, drilldown0", template);
        Assert.Contains("function entries0(row)", template);
        Assert.Contains("this.$ctrl.$navigate('/report/agententries/index', { Id: 0, Period: f.Period, Company: f.Company, Acc: row.Id, Run: true });", template);
        Assert.Contains("this.$ctrl.$navigate('/report/agentschema/index', { Id: 0, Period: f.Period, Company: f.Company, Acc: row.Id, Run: true });", template);
    }

    [Fact]
    public async Task A_report_without_entries_has_no_command()
    {
        var template = (await BuilderAsync<TrialBalanceReportBuilder>("trialbalance")).CreateTemplate();

        Assert.DoesNotContain("entries", template);
    }

    // a source over the same ledger, as a file would load it
    static async Task<String> RefusedAsync(ReportMetadata report, String target)
    {
        var surface = (await EndpointAsync("agententries")).Surface;
        var source = new ReportEndpointMetadata() { Schema = "report", Name = "x", Surface = surface, Report = report };
        return Assert.Throws<InvalidOperationException>(() =>
            DatabaseMetadataProvider.CheckBreakdown(source, "entries", $"/report/{target}", Metadata.GetEndpointAsync(null, "report", target).Result,
                ReportMetadata.Breakdowns)).Message;
    }

    [Fact]
    public async Task A_target_that_breaks_nothing_down_is_refused() =>
        Assert.Contains("entries: /report/trialbalance is a 'trialBalance' report, and it leads to 'accountSchema', 'accountEntries'",
            await RefusedAsync(new ReportMetadata() { Type = ReportType.AccountSchema, Entries = ["/report/trialbalance"] }, "trialbalance"));

    // a schema's row is a corresponding account, and a schema has no filter for one
    [Fact]
    public async Task A_schema_from_a_schema_is_refused() =>
        Assert.Contains("entries: /report/agentschema has no filter 'CorrAcc': it cannot take the account of this report's row",
            await RefusedAsync(new ReportMetadata() { Type = ReportType.AccountSchema, Filters = ["Company"], Required = ["Company"],
                Entries = ["/report/agentschema"] }, "agentschema"));

    // the list would drop the agent the source restricts by, and show more than the number it opens from
    [Fact]
    public async Task A_target_without_a_filter_the_source_passes_is_refused() =>
        Assert.Contains("has no filter 'Agent': it would not add up",
            await RefusedAsync(new ReportMetadata() { Type = ReportType.TrialBalance, Filters = ["Agent", "Company"],
                Required = ["Company"], Entries = ["/report/agententries"] }, "agententries"));

    [Fact]
    public async Task A_target_requiring_what_the_source_may_leave_empty_is_refused() =>
        Assert.Contains("requires 'Company', and this report may leave it empty",
            await RefusedAsync(new ReportMetadata() { Type = ReportType.TrialBalance, Filters = ["Company"],
                Entries = ["/report/agententries"] }, "agententries"));

    [Fact]
    public async Task Entries_on_a_chessboard_are_refused_at_load()
    {
        var surface = (await EndpointAsync("agententries")).Surface;
        var report = new ReportMetadata() { Type = ReportType.Chessboard, Entries = ["/report/agententries"] };

        var message = Assert.Throws<InvalidOperationException>(() => report.Check("report/x/metadata.json", surface)).Message;
        Assert.Contains("'entries' on a 'chessboard' report. Its numbers lead nowhere; a turnover is broken down from 'trialBalance', 'accountSchema'", message);
    }
}
