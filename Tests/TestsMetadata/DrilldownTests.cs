// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Dynamic;

using A2v10.Metadata;
using A2v10.Services;

namespace A2v10.Metadata.Tests;

/* 'drilldown' of a trial balance: an account of the chart -> account turnovers that break it down by its
 * analytics. A command per report, a row's property that says whether the report is its; checked at load
 * like 'entries', the code against the chart's file.
 */
public class DrilldownTests
{
    static DatabaseMetadataProvider Metadata => TestHost.GetService<DatabaseMetadataProvider>();

    static async Task<ReportEndpointMetadata> EndpointAsync(String name) =>
        Assert.IsType<ReportEndpointMetadata>(await Metadata.GetEndpointAsync(null, "report", name));

    static async Task<String> TemplateAsync(String name)
    {
        var builder = BaseReportBuilder.Create(TestHost.Services, await EndpointAsync(name), new AppPlatformId(typeof(Int64)), useGrants: false);
        builder.SetGrouping(new ExpandoObject());
        return builder.CreateTemplate();
    }

    // one report for two accounts: one command, the row decides by its code
    [Fact]
    public async Task A_report_opens_on_the_rows_of_its_accounts()
    {
        var template = await TemplateAsync("agenttrial");

        Assert.Contains("'TRepData.$drilldown0'() { return ['361', '281'].includes(this.Id); }", template);
        Assert.Contains("this.$ctrl.$navigate('/report/agentaccount/index', { Id: 0, Period: f.Period, Company: f.Company, Acc: row.Id, Run: true });", template);
        Assert.DoesNotContain("drilldown1", template);
    }

    static async Task<ReportEndpointMetadata> SourceAsync(ReportMetadata report) =>
        new() { Schema = "report", Name = "x", Surface = (await EndpointAsync("agenttrial")).Surface, Report = report };

    [Fact]
    public async Task A_target_that_is_not_an_account_turnover_is_refused()
    {
        var source = await SourceAsync(new ReportMetadata() { Type = ReportType.TrialBalance, Filters = ["Company"], Required = ["Company"] });

        var message = Assert.Throws<InvalidOperationException>(() => DatabaseMetadataProvider.CheckBreakdown(source, "drilldown: 361",
            "/report/agententries", Metadata.GetEndpointAsync(null, "report", "agententries").Result, [ReportType.AccountTurnover])).Message;
        Assert.Contains("drilldown: 361: /report/agententries is a 'accountEntries' report, and it leads to 'accountTurnover'", message);
    }

    [Fact]
    public async Task A_code_not_in_the_chart_is_refused()
    {
        var source = await SourceAsync(new ReportMetadata() { Type = ReportType.TrialBalance,
            Drilldown = new() { ["631"] = ["/report/agentaccount"] } });
        var chart = (await Metadata.GetNormalEndpointAsync(null, "accplan", "national")).Storage;

        var message = Assert.Throws<InvalidOperationException>(() => DatabaseMetadataProvider.CheckDrilldownAccounts(source, chart)).Message;
        Assert.Contains("drilldown: '631' is not an account of", message);
    }

    // a schema's row is a corresponding account: its turnover is not the account's own
    [Fact]
    public async Task Drilldown_on_a_schema_is_refused_at_load()
    {
        var surface = (await EndpointAsync("agenttrial")).Surface;
        var report = new ReportMetadata() { Type = ReportType.AccountSchema, Drilldown = new() { ["361"] = ["/report/agentaccount"] } };

        var message = Assert.Throws<InvalidOperationException>(() => report.Check("report/x/metadata.json", surface)).Message;
        Assert.Contains("'drilldown' on a 'accountSchema' report. Its rows are not an account's own turnover; an account drills down from 'trialBalance'", message);
    }
}
