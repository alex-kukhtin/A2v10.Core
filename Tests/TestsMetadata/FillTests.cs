// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Dynamic;

using Newtonsoft.Json;

using A2v10.Infrastructure;
using A2v10.Metadata;
using A2v10.Services;

namespace A2v10.Metadata.Tests;

/* fill: a document's procedures that fill the saved record, each a menu item of one button, run in the
 * platform's frame. TestApp: document/debtmove offers two (a menu), document/order one (the button runs
 * it). See CLAUDE.md, "Fill".
 */
public class FillTests
{
    static async Task<NormalEndpointMetadata> LoadNormalAsync(String schema, String table) =>
        Assert.IsType<NormalEndpointMetadata>(
            await TestHost.GetService<DatabaseMetadataProvider>().GetEndpointAsync(null, schema, table));

    static async Task<String> Materialize(String endpoint, String action, MaterializeWhat what)
    {
        var mat = TestHost.GetService<EndpointMaterializer>();
        return (await mat.MaterializeAsync(endpoint, action, what)).Files[0].Text;
    }

    static async Task<SqlBuilder> BuilderOf(String url, Boolean useGrants)
    {
        var provider = TestHost.GetService<DatabaseMetadataProvider>();
        var platformUrl = new PlatformUrl($"_page{url}");
        var (schema, table) = DatabaseMetadataProvider.ParsePath(platformUrl.LocalPath);
        var descriptor = new BuilderDescriptor()
        {
            Endpoint = await provider.GetNormalEndpointAsync(null, schema, table),
            PlatformUrl = platformUrl,
            PlatformId = await provider.GetPlatformIdAsync(null),
            UseGrants = useGrants,
        };
        return new SqlBuilder(descriptor, TestHost.Services);
    }

    [Fact]
    public async Task The_frame_gates_on_edit_claims_the_record_and_passes_two_ports()
    {
        var builder = await BuilderOf("/document/debtmove/edit/5", useGrants: true);
        var move = await LoadNormalAsync("document", "debtmove");

        var sql = builder.FillSql(move.Declaration.Fill[1]);

        Assert.Contains("@Url = N'/document/debtmove', @Flag = N'Edit'", sql);
        Assert.Contains($"update {move.Storage.SqlTableName} set [Done] = 0", sql);
        Assert.Contains("where [Id] = @Id and [Done] = 0 and [Void] = 0;", sql);
        Assert.Contains("@[Error.Document.AlreadyApplied]", sql);
        Assert.Contains("@[Error.Document.Void]", sql);
        Assert.Contains("exec doc.[DebtMove.FillMirror] @Id = @Id, @UserId = @UserId;", sql);
        Assert.True(sql.IndexOf("begin tran") < sql.IndexOf("set [Done] = 0") && sql.IndexOf("exec doc.") < sql.IndexOf("commit tran"));
    }

    // the request names its entry by the procedure; anything not declared did not come from the menu
    [Theory]
    [InlineData("doc.[DebtMove.FillDebts]", "doc.[DebtMove.FillDebts]")]
    [InlineData("DOC.[debtmove.fillmirror]", "doc.[DebtMove.FillMirror]")]
    public async Task The_request_names_the_fill_by_its_procedure(String sent, String found)
    {
        var move = await LoadNormalAsync("document", "debtmove");

        Assert.Equal(found, move.Declaration.FillOf(sent).Sql);
    }

    [Theory]
    [InlineData("doc.[Order.Fill]")]
    [InlineData(null)]
    public async Task A_procedure_the_document_does_not_declare_is_refused(String? sent)
    {
        var builder = await BuilderOf("/document/debtmove/edit/5", useGrants: false);
        var prms = new ExpandoObject();
        prms.TryAdd("Id", 5);
        prms.TryAdd("Sql", sent);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => builder.FillDocumentAsync(prms));
        Assert.Contains("is not a fill of this document", ex.Message);
    }

    [Fact]
    public async Task Several_fills_are_a_menu_of_their_titles()
    {
        var view = await Materialize("/document/debtmove", "edit", MaterializeWhat.View);

        Assert.Contains("<Button Content=\"@[Fill]\" If=\"{Bind !Move.Done}\">", view);
        Assert.Contains("{BindCmdExec fill, Argument='doc.[DebtMove.FillDebts]', SaveRequired=True, Confirm='@[Confirm.Document.Fill]'}\">@[Fill.Debts]</MenuItem>", view);
        Assert.Contains("{BindCmdExec fill, Argument='doc.[DebtMove.FillMirror]', SaveRequired=True, Confirm='@[Confirm.Document.Fill]'}\">@[Fill.Mirror]</MenuItem>", view);
        Assert.DoesNotContain("ValidRequired=True, Confirm='@[Confirm.Document.Fill]'", view);
    }

    [Fact]
    public async Task One_fill_runs_from_the_button()
    {
        var view = await Materialize("/document/order", "edit", MaterializeWhat.View);

        Assert.Contains("Command=\"{BindCmdExec fill, Argument='doc.[Order.Fill]', SaveRequired=True, Confirm='@[Confirm.Document.Fill]'}\" Content=\"@[Fill]\" If=\"{Bind !Order.Done}\"", view);
        Assert.DoesNotContain("<MenuItem Command=\"{BindCmdExec fill", view);
    }

    // a document that declares no fill has no button and no item
    [Fact]
    public async Task No_fill_no_button()
    {
        var view = await Materialize("/document/waybillin", "edit", MaterializeWhat.View);

        Assert.DoesNotContain("@[Fill]", view);
    }

    [Fact]
    public async Task The_template_invokes_the_server_with_the_procedure_and_reads_the_record_again()
    {
        var template = await Materialize("/document/debtmove", "edit", MaterializeWhat.Template);

        Assert.Matches(@"unPost,\s*fill\s*}", template);
        Assert.Contains("async function fill(this: TRoot, sql: string) {", template);
        Assert.Contains("await ctrl.$invoke('fill', {Id: this.Move.Id, Sql: sql}, '/document/debtmove');", template);
    }

    // what a command written in model.json beside metadata.json may not be named: the layer's list, one
    [Theory]
    [InlineData("post", true)]
    [InlineData("Fill", true)]
    [InlineData("unApply", true)]
    [InlineData("fetchFolder", true)]
    [InlineData("Number.unique", true)]
    [InlineData("refill", false)]
    [InlineData("print", false)]
    public void The_layer_answers_which_command_names_it_serves(String name, Boolean served)
    {
        Assert.Equal(served, TestHost.GetService<IAppRuntimeBuilder>().ServesCommand(name));
    }

    [Theory]
    [InlineData("""{ "fill": [ { "title": "@[A]" } ] }""", "declares no 'sql'")]
    [InlineData("""{ "fill": [ { "title": "@[A]", "sql": "x.[A]" }, { "sql": "x.[B]" } ] }""", "declares no 'title'")]
    [InlineData("""{ "fill": [ { "title": "@[A]", "sql": "x.[A]" }, { "title": "@[B]", "sql": "X.[a]" } ] }""", "declared twice")]
    [InlineData("""{ "details": { "Rows": { "fill": [ { "sql": "x.[A]" } ] } } }""", "which is a collection")]
    public async Task A_fill_that_cannot_run_is_refused_at_load(String json, String message)
    {
        var storage = (await LoadNormalAsync("document", String.Empty)).Storage;
        var declaration = JsonConvert.DeserializeObject<DeclarationMetadata>(json, JsonSettings.CamelCaseSerializerSettings)!;

        var ex = Assert.Throws<InvalidOperationException>(() => declaration.Bake(storage));
        Assert.Contains(message, ex.Message);
    }

    [Fact]
    public async Task A_fill_outside_a_document_is_refused()
    {
        var agents = (await LoadNormalAsync("catalog", "agent")).Storage;
        var declaration = JsonConvert.DeserializeObject<DeclarationMetadata>(
            """{ "fill": [ { "sql": "x.[A]" } ] }""", JsonSettings.CamelCaseSerializerSettings)!;

        var ex = Assert.Throws<InvalidOperationException>(() => declaration.Bake(agents));
        Assert.Contains("a document only", ex.Message);
    }
}
