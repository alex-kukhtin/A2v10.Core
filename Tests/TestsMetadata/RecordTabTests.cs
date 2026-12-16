// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

namespace A2v10.Metadata.Tests;

/* A tab with no scope is a page of the record: editors laid out as a group, captioned @[name], and 'name'
 * is the value its strip switches on. TestApp: document/order opens on such a page ('Main') beside the
 * tab of its rows.
 */
public class RecordTabTests
{
    static async Task<String> Materialize(String endpoint, String action, MaterializeWhat what)
    {
        var mat = TestHost.GetService<EndpointMaterializer>();
        return (await mat.MaterializeAsync(endpoint, action, what)).Files[0].Text;
    }

    static async Task<TableMetadata> OrderAsync() =>
        Assert.IsType<NormalEndpointMetadata>(
            await TestHost.GetService<DatabaseMetadataProvider>().GetEndpointAsync(null, "document", "order")).Storage;

    static FormElement Tab(String? scope = null, String? name = null) =>
        new() { Is = FormElementKind.Tab, Scope = scope, Name = name };

    [Fact]
    public async Task A_page_of_the_record_is_a_tab_captioned_by_its_name_with_no_count()
    {
        var view = await Materialize("/document/order", "edit", MaterializeWhat.View);

        Assert.Contains("<TabButton ActiveValue=\"Main\">@[Main]</TabButton>", view);
        Assert.Contains("<TabButton ActiveValue=\"Rows\" Badge=\"{Bind Order.Rows.Count}\">@[Rows]</TabButton>", view);
        var page = view[view.IndexOf("<Case Value=\"Main\">")..view.IndexOf("<Case Value=\"Rows\">")];
        Assert.Contains("<FlowPanel Axis=\"Rows\">", page);
        Assert.Contains("Order.Agent", page);
        Assert.Contains("Order.Store", page);
        Assert.DoesNotContain("<Table", page);
    }

    [Fact]
    public async Task The_strip_opens_on_its_first_tab_by_name()
    {
        var template = await Materialize("/document/order", "edit", MaterializeWhat.Template);

        Assert.Matches(@"'T\w+\.\$\$TabMain': \{type: String, value: 'Main'\}", template);
    }

    // a page reads what a group reads; a row set's tab, its columns only
    [Fact]
    public void A_page_reads_fields_and_elements_and_nothing_else()
    {
        FormElement.CheckElement(FormElementKind.Tabs, Tab(name: "Main") with
        {
            Fields = ["Agent"],
            Elements = [new FormElement() { Is = FormElementKind.Group, Fields = ["Store"] }]
        });

        var ex = Assert.Throws<InvalidOperationException>(() => FormElement.CheckElement(FormElementKind.Tabs,
            Tab(name: "Main") with { Filters = ["Agent"] }));
        Assert.Equal("'tab' declares 'filters', which nothing reads. It shows 'fields', 'elements' and nothing else.", ex.Message);
        ex = Assert.Throws<InvalidOperationException>(() => FormElement.CheckElement(FormElementKind.Tabs,
            Tab(scope: "Rows") with { Elements = [new FormElement() { Is = FormElementKind.Group }] }));
        Assert.Contains("'tab' declares 'elements', which nothing reads", ex.Message);
    }

    public static TheoryData<FormElementKind?, FormElement, String> Refused => new()
    {
        { FormElementKind.Tabs, Tab(), "tab: neither 'scope' nor 'name'" },
        { FormElementKind.Tabs, Tab(scope: "Rows", name: "Main"), "tab 'Rows' with name 'Main': the tab of a row set is captioned by its scope and kind" },
        { FormElementKind.Tabs, Tab(name: "Main") with { Kind = "Stock" }, "'tab' with kind 'Stock' and no scope" },
        { null, new FormElement() { Is = FormElementKind.Group, Name = "Main" }, "'group' with name 'Main': only a tab of the record is named" },
        { null, new FormElement() { Is = FormElementKind.Group, Kind = "Stock" }, "'group' with kind 'Stock' and no scope" },
        { null, Tab(name: "Main"), "tab 'Main' outside tabs" },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void A_tab_that_is_neither_or_both_is_refused(FormElementKind? parent, FormElement el, String message)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => FormElement.CheckElement(parent, el));
        Assert.StartsWith(message, ex.Message);
    }

    // two tabs switching on one value: the second button opens a case the switch never reaches
    [Theory]
    [InlineData("Main", "Main")]
    [InlineData("Rows", null)]
    public async Task Two_tabs_of_one_strip_switching_on_one_value_are_refused(String first, String? second)
    {
        var order = await OrderAsync();
        var strip = new FormElement()
        {
            Is = FormElementKind.Tabs,
            Elements = [Tab(name: first), second == null ? Tab(scope: "Rows") : Tab(name: second)]
        };

        var ex = Assert.Throws<InvalidOperationException>(() => strip.Bake(order, [], [], (_, _, _) => []));
        Assert.Equal($"tabs: two tabs of one strip switch on '{first}'. A strip switches, so its tabs are different row sets and pages", ex.Message);
    }
}
