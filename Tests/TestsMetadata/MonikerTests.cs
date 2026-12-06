// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Dynamic;

using A2v10.Infrastructure;
using A2v10.Metadata.Cli;
using A2v10.Services;

namespace A2v10.Metadata.Tests;

/* Who wrote a journal row (PostStatements.WriterColumn). TestApp: /ledger/national keys by Document
 * (target /document) and by Moniker; /document/waybillreturn lives in /document's table and writes
 * Document, /document/order has a table of its own and writes Moniker. /journal/stock has no Moniker.
 */
public class MonikerTests
{
    static async Task<NormalEndpointMetadata> LoadNormalAsync(String schema, String table) =>
        Assert.IsType<NormalEndpointMetadata>(
            await TestHost.GetService<DatabaseMetadataProvider>().GetEndpointAsync(null, schema, table));

    [Fact]
    public async Task The_target_of_document_writes_document_and_no_moniker()
    {
        var post = new PostStatements(await LoadNormalAsync("document", "waybillreturn"));

        Assert.DoesNotContain("@Moniker", post.Post);
        Assert.DoesNotContain("a2app.Monikers", post.Post);
        Assert.Contains("[Document] = d.[Id]", post.Post);
        Assert.Contains("delete from led.[National] where [Document] = @Id;", post.UnPost);
    }

    [Fact]
    public async Task A_document_with_its_own_table_writes_its_moniker()
    {
        var post = new PostStatements(await LoadNormalAsync("document", "order"));

        Assert.StartsWith("declare @Moniker bigint;", post.Post);
        Assert.Contains("merge a2app.Monikers as t", post.Post);
        Assert.Contains("[ObjectType] = N'/document/order'", post.Post);
        Assert.Contains("[ObjectUrl] = N'/document/order/edit'", post.Post);
        Assert.Contains("N'@[OpShort.' + N'order' + N'] @[NSign] ' + isnull(cast(d.[Number] as nvarchar(255)), N'@[NoNo]')", post.Post);
        Assert.Contains("[Moniker] = @Moniker", post.Post);
        Assert.DoesNotContain("[Document] =", post.Post);
        // the merge comes before the insert that reads it
        Assert.True(post.Post.IndexOf("merge") < post.Post.IndexOf("insert into"));

        Assert.Contains("delete from led.[National] where [Moniker] = (select m.[Id] from a2app.Monikers m where m.[ObjectType] = N'/document/order' and m.[ObjectId] = @Id);", post.UnPost);
    }

    [Fact]
    public async Task A_writer_of_its_own_table_is_refused_by_a_journal_without_moniker()
    {
        var stock = (await LoadNormalAsync("journal", "stock")).Storage;
        var order = (await LoadNormalAsync("document", "order")).Storage;

        var ex = Assert.Throws<InvalidOperationException>(() => PostStatements.WriterColumn(stock, order));
        Assert.Contains("'moniker'", ex.Message);
    }

    [Fact]
    public async Task Both_keys_in_one_table_are_held_to_exactly_one()
    {
        var national = (await LoadNormalAsync("ledger", "national")).Storage;
        var stock = (await LoadNormalAsync("journal", "stock")).Storage;

        Assert.Contains("constraint CK_National_Writer check ([Document] is null and [Moniker] is not null or [Document] is not null and [Moniker] is null);",
            CliDatabaseCreator.CreateChecks(national));
        Assert.Equal(String.Empty, CliDatabaseCreator.CreateChecks(stock));
    }

    // unpost deletes by the writer's key, deleting a writer checks the foreign key by it: indexed, not scanned
    [Fact]
    public async Task Each_writer_key_is_indexed()
    {
        var national = (await LoadNormalAsync("ledger", "national")).Storage;
        var stock = (await LoadNormalAsync("journal", "stock")).Storage;

        var indexes = CliDatabaseCreator.CreateIndexes(national);
        Assert.Contains("create index IX_National_Document on led.[National] ([Document]);", indexes);
        Assert.Contains("create index IX_National_Moniker on led.[National] ([Moniker]);", indexes);
        // not unique, so nothing to refuse: the journal is the author's
        Assert.DoesNotContain("throw", indexes);
        Assert.Contains("create index IX_StockJournal_Document on jrn.[StockJournal] ([Document]);", CliDatabaseCreator.CreateIndexes(stock));
    }

    [Fact]
    public async Task A_moniker_column_points_at_the_platform_table()
    {
        var national = (await LoadNormalAsync("ledger", "national")).Storage;
        var moniker = national.Columns.First(c => c.Type == ColumnType.Moniker);

        Assert.Equal("a2app.[Monikers]", moniker.RefTableCheck.Storage.SqlTableName);
        Assert.Equal("bigint", moniker.ToSqlDbTypeInfo().SqlName);
        Assert.Contains("references a2app.[Monikers]([Id])", CliDatabaseCreator.CreateForeignKeys(national));
    }

    // a group shows the reference and asks no address: the moniker's has none (MonikersTarget.Path throws)
    [Fact]
    public async Task A_report_groups_by_the_moniker()
    {
        var endpoint = Assert.IsType<ReportEndpointMetadata>(
            await TestHost.GetService<DatabaseMetadataProvider>().GetEndpointAsync(null, "report", "bywriter"));
        var builder = BaseReportBuilder.Create(TestHost.Services, endpoint, new AppPlatformId(typeof(Int64)), useGrants: false);
        dynamic query = new ExpandoObject();
        query.Group = "Document!Moniker";
        builder.SetGrouping(query);

        Assert.Contains("left join a2app.[Monikers]", builder.CreateSqlText());
    }

    // in the card of a ledger row: the writer's link, as in the grid - no picker, no text box over an object
    [Fact]
    public async Task The_moniker_on_a_row_card_is_a_link_to_its_writer()
    {
        var mat = TestHost.GetService<EndpointMaterializer>();
        var lines = (await mat.MaterializeAsync("/ledger/national", "edit", MaterializeWhat.View)).Files[0].Text.Split('\n');

        var link = lines.Single(l => l.Contains("<Hyperlink") && l.Contains(".Moniker.Id"));
        Assert.Contains(".Moniker.ObjectUrl}", link);
        Assert.Contains(".Moniker.ObjectId}", link);
        Assert.DoesNotContain("Icon=", link);
        Assert.DoesNotContain(lines, l => !l.Contains("<Hyperlink") && l.Contains(".Moniker}"));
    }

    // the name a moniker carries, localized where it is read: the date in the reader's culture
    [Theory]
    [InlineData("uk-UA", "ПН № 12 від 01.12.2026")]
    [InlineData("en-US", "ПН # 12 for 12/1/2026")]
    public void The_moniker_name_reads_in_the_users_culture(String locale, String expected)
    {
        var localizer = new DictionaryLocalizer(locale);

        Assert.Equal(expected, localizer.Localize("@[OpShort.order] @[NSign] 12 @[BySign] @[Date:2026-12-01]"));
    }

    private sealed class DictionaryLocalizer(String locale) : BaseLocalizer(new LocaleUser(locale))
    {
        protected override IDictionary<String, String> GetLocalizerDictionary(String locale) => locale switch
        {
            "uk-UA" => new Dictionary<String, String> { ["@OpShort.order"] = "ПН", ["@NSign"] = "№", ["@BySign"] = "від" },
            _ => new Dictionary<String, String> { ["@OpShort.order"] = "ПН", ["@NSign"] = "#", ["@BySign"] = "for" }
        };
    }

    private sealed record LocaleUser(String Name) : ICurrentUser
    {
        public IUserIdentity Identity => new TestUserIdentity();
        public IUserState State => new TestUserState();
        public IUserLocale Locale => new Locale_(Name);
        public void AddModules(IEnumerable<Guid> modules) { }
        public ExpandoObject DefaultParams() => [];
        public Boolean IsPermissionEnabled(String key, PermissionFlag flag) => true;
        public void SetCompanyId(Int64 id) { }
        public void SetInitialTenantId(Int32 tenantId) { }
        public void SetUserState(Boolean admin, Boolean readOnly, String? permissions) { }

        private sealed record Locale_(String Locale) : IUserLocale
        {
            public String Language => Locale[..2];
        }
    }
}
