// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Text.RegularExpressions;

namespace XamlViewEngineTests;

// RadioGroup (design/radiogroup.md): native radios with v-model and one generated name per group, RadioItem.Badge is the Badge element
[TestClass]
[TestCategory("Xaml View Engine")]
public partial class RadioGroupTests
{
    const String NS = "xmlns=\"clr-namespace:A2v10.Xaml;assembly=A2v10.Xaml\"";

    [GeneratedRegex(@"rg-[0-9a-f]{32}")]
    private static partial Regex GroupName();

    static String Render(String xaml) => GroupName().Replace(XamlRender.Vue2(xaml), "rg-X");

    [TestMethod]
    public void ChildrenWithBadge()
    {
        // the badge is hidden by its own If, not by the item
        var html = Render($$"""
            <RadioGroup {{NS}} Label="Обсяг" Value="{Bind Filter.Scope}">
                <RadioItem Value="attention">
                    Потребують уваги
                    <RadioItem.Badge>
                        <Badge Content="{Bind Counts.Attention}" If="{Bind Counts.Attention}"/>
                    </RadioItem.Badge>
                </RadioItem>
                <RadioItem Value="mine">Мої тендери</RadioItem>
            </RadioGroup>
            """);
        Assert.AreEqual("""<fieldset class="radio-group" role="radiogroup"><span class="radio-group-label">Обсяг</span>""" +
            """<label class="radio-item"><input type="radio" name="rg-X" v-model="Filter.Scope" value="attention"/><span>Потребують уваги</span>""" +
                """<span class="a2-badge" v-if="Counts.Attention" v-text="Counts.Attention"></span></label>""" +
            """<label class="radio-item"><input type="radio" name="rg-X" v-model="Filter.Scope" value="mine"/><span>Мої тендери</span></label>""" +
            """</fieldset>""", html);
    }

    [TestMethod]
    public void ItemsSourceInItemScope()
    {
        var html = Render($$"""
            <RadioGroup {{NS}} ItemsSource="{Bind Scopes}" Value="{Bind Filter.Scope}">
                <RadioItem Value="{Bind Key}" Content="{Bind Name}">
                    <RadioItem.Badge>
                        <Badge Content="{Bind Count}"/>
                    </RadioItem.Badge>
                </RadioItem>
            </RadioGroup>
            """);
        Assert.AreEqual("""<fieldset class="radio-group" role="radiogroup"><template v-for="(rgItem, rgIndex) in Scopes">""" +
            """<label class="radio-item" :key="rgIndex"><input type="radio" name="rg-X" v-model="Filter.Scope" :value="rgItem.Key"/>""" +
                """<span v-text="rgItem.Name"></span><span class="a2-badge" v-text="rgItem.Count"></span></label>""" +
            """</template></fieldset>""", html);
    }

    [TestMethod]
    public void IconBeforeText()
    {
        // an icon alone draws no empty span
        var html = Render($$"""
            <RadioGroup {{NS}} Value="{Bind Root.$$ViewMode}">
                <RadioItem Value="" Icon="List">Список</RadioItem>
                <RadioItem Value="kanban" Icon="Board"/>
            </RadioGroup>
            """);
        StringAssert.Contains(html, """value/><i class="ico ico-list"></i> <span>Список</span></label>""");
        StringAssert.Contains(html, """value="kanban"/><i class="ico ico-board"></i> </label>""");
    }

    [TestMethod]
    public void TipTitleAndAriaForIconOnly()
    {
        // the tooltip on every item; the radio's name from Tip only where there is no text to name it
        var html = Render($$"""
            <RadioGroup {{NS}} Value="{Bind Root.$$ViewMode}">
                <RadioItem Value="" Icon="List" Tip="Список">Список</RadioItem>
                <RadioItem Value="kanban" Icon="Board" Tip="{Bind Root.$KanbanTip}"/>
            </RadioGroup>
            """);
        StringAssert.Contains(html, """<label class="radio-item" title="Список"><input type="radio" name="rg-X" v-model="$data.$$ViewMode" value/>""");
        StringAssert.Contains(html, """<label class="radio-item" :title="$data.$KanbanTip"><input type="radio" name="rg-X" v-model="$data.$$ViewMode" value="kanban" :aria-label="$data.$KanbanTip"/>""");
    }

    [TestMethod]
    public void NamePerGroup()
    {
        var xaml = $$"""<RadioGroup {{NS}} Value="{Bind Filter.Scope}"><RadioItem Value="a">A</RadioItem><RadioItem Value="b">B</RadioItem></RadioGroup>""";
        var one = GroupName().Matches(XamlRender.Vue2(xaml)).Select(m => m.Value).Distinct().ToList();
        var two = GroupName().Matches(XamlRender.Vue2(xaml)).Select(m => m.Value).Distinct().ToList();
        Assert.HasCount(1, one);
        Assert.HasCount(1, two);
        Assert.AreNotEqual(one[0], two[0]);
    }

    [TestMethod]
    public void DisabledOnGroup()
    {
        // the fieldset disables its radios; outside the item scope, so the path stays the page's
        var html = Render($$"""<RadioGroup {{NS}} ItemsSource="{Bind Scopes}" Value="{Bind Filter.Scope}" Disabled="{Bind Busy}"><RadioItem Value="{Bind Key}" Content="{Bind Name}"/></RadioGroup>""");
        StringAssert.StartsWith(html, """<fieldset class="radio-group" role="radiogroup" :disabled="Busy">""");
        Assert.DoesNotContain("rgItem.Busy", html);
    }

    [TestMethod]
    public void ValueNotBindingRefused()
    {
        Assert.ThrowsExactly<XamlException>(() => XamlRender.Vue2($$"""<RadioGroup {{NS}} Value="mine"><RadioItem Value="mine">M</RadioItem></RadioGroup>"""));
    }

    [TestMethod]
    public void ItemValueRequired()
    {
        Assert.ThrowsExactly<XamlException>(() => XamlRender.Vue2($$"""<RadioGroup {{NS}} Value="{Bind Filter.Scope}"><RadioItem>M</RadioItem></RadioGroup>"""));
    }
}
