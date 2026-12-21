// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using A2v10.Metadata;

namespace A2v10.Metadata.Tests;

/* The generated screen, as text. The materializer builds it with the same XamlBuilder the runtime
 * uses and holds no IDbContext, so this needs no database - TESTS.md, layer D.
 *
 * What it pins is the shape of the state control in each of its three reaches. Every one of them
 * fails silently: a badge with no colour reads as a plain grey status, and a picker bound to the
 * wrong half writes a code where the model keeps an object.
 */
public class ViewXamlTests
{
    static async Task<String> ViewOf(String endpoint, String action)
    {
        var mat = TestHost.GetService<EndpointMaterializer>();
        var res = await mat.MaterializeAsync(endpoint, action, MaterializeWhat.View);
        return res.Files[0].Text;
    }

    // the post writes these rows and no save sends them: the card of one only closes
    [Theory]
    [InlineData("/ledger/national")]
    [InlineData("/journal/stock")]
    public async Task The_card_of_a_posted_row_has_no_save(String endpoint)
    {
        var xaml = await ViewOf(endpoint, "edit");

        Assert.Contains("@[Close]", xaml);
        Assert.DoesNotContain("SaveAndClose", xaml);
    }

    [Fact]
    public async Task The_card_of_a_catalog_saves()
    {
        Assert.Contains("SaveAndClose", await ViewOf("/catalog/agent", "edit"));
    }

    // drawn, not spelled: the row's own colour is a class name, so Style is a binding
    [Fact]
    public async Task A_state_is_a_badge_in_the_grid()
    {
        var xaml = await ViewOf("/document/waybillin", "index");

        /* The two bindings and not the whole element: what must hold is that the cell is a badge
         * whose CLASS comes from the row's own colour - how the badge is dressed (Outline and
         * whatever follows it) is the author's, and a test that pinned the line would fight him.
         */
        var badge = xaml.Split('\n').Single(l => l.Contains("<TagLabel"));
        Assert.Contains("""Content="{Bind State.Name}""", badge);
        Assert.Contains("""Style="{Bind State.Color}""", badge);
    }

    /* A column of a set offers no sort: neither the set's Order nor its Name is the alphabet the
     * cell shows, so the builder writes Sort = false (IndexPageXaml).
     *
     * Written red: the attribute was lost on the way to the text - the object carried it, the
     * runtime honoured it, and a page ejected as text sorted where the runtime refuses to, which is
     * the rule "generated output is checked only where something reads it back" (CLAUDE.md, "Two files in one folder"). The loss was in the writer, and it is green since
     * A2v10.System.Xaml 10.1.8057. It stays because nothing else notices the difference: both
     * halves render, and only one of them obeys.
     */
    [Fact]
    public async Task The_ban_on_sorting_a_set_reaches_the_materialized_text()
    {
        var xaml = await ViewOf("/document/waybillin", "index");

        // by the header, and on one line - the attribute's position is the writer's business
        var column = xaml.Split('\n').Single(l => l.Contains("@[State]"));

        Assert.Contains("""Sort="False" """.TrimEnd(), column);
    }

    /* One control per column: the states themselves, drawn as the picker draws them. The roles a
     * state groups into are a second question about the same field, and the default panel does not
     * ask it - the entry stays in the namespace for a form that wants it (EndpointLoadTests).
     */
    [Fact]
    public async Task The_panel_filters_by_state_and_not_by_role()
    {
        var xaml = await ViewOf("/document/waybillin", "index");

        Assert.Contains("""<ColorComboBox ItemsSource="{Bind OrderStates}" Value="{Bind Parent.Filter.State}" """, xaml);
        Assert.DoesNotContain("Parent.Filter.StateRole", xaml);
    }

    /* The card holds the ELEMENT resolved through the map, so the item binds to it and the save
     * reads its Id like any other reference; the filter holds the bare CODE, which is what the
     * WHERE compares and what lets the set's own 'All' row be a value like any other.
     */
    [Fact]
    public async Task The_picker_binds_to_the_element_in_the_card_and_to_the_code_in_the_filter()
    {
        var card = await ViewOf("/document/waybillin", "edit");
        var index = await ViewOf("/document/waybillin", "index");

        Assert.Contains("""<ColorComboBoxItem Content="{Bind Name}" Value="{Bind}" Color="{Bind Color}" Outline="True" />""", card);
        Assert.Contains("""<ColorComboBoxItem Content="{Bind Name}" Value="{Bind Id}" Color="{Bind Color}" Outline="True" />""", index);
    }

    /* A referenced document opens from its cell, by the address the map sent - and only a document:
     * the journal's store, agent and item stay text. Single() is that half.
     */
    [Fact]
    public async Task A_document_in_the_grid_opens_by_its_address()
    {
        var xaml = await ViewOf("/journal/stock", "index");

        var link = xaml.Split('\n').Single(l => l.Contains("<Hyperlink"));
        Assert.Contains("""If="{Bind Document.Id}""", link);
        Assert.Contains("""Content="{Bind Document.Name}""", link);
        Assert.Contains("""Icon="{Bind Document.$Icon}""", link);
        Assert.Contains("Url={Bind Document.$Url}", link);
        Assert.Contains("Argument={Bind Document}", link);
    }

    /* A tree has no CollectionView, so nothing on its screen may read through Parent - the page
     * would not render at all. Written red: Edit took the grid's source (8666) and the picker had the
     * grid's whole bar.
     */
    [Theory]
    [InlineData("index")]
    [InlineData("browse")]
    public async Task A_chart_of_accounts_reads_its_collection_not_a_view(String action)
    {
        var xaml = await ViewOf("/accplan/national", action);

        Assert.DoesNotContain("Parent.", xaml);
        Assert.Contains("{Bind Accounts}", xaml);
    }
}
