// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

namespace XamlViewEngineTests;

// Style="Chip" (design/chip.md): each control by the mechanism its Hyperlink uses; highlight on by itself, has-value is drawn only under it
[TestClass]
[TestCategory("Xaml View Engine")]
public class ChipTests
{
    const String NS = "xmlns=\"clr-namespace:A2v10.Xaml;assembly=A2v10.Xaml\"";

    [TestMethod]
    public void ComboBoxClassAndHighlight()
    {
        var html = XamlRender.Vue2($$"""<ComboBox {{NS}} Style="Chip" Label="Метод" Value="{Bind Filter.Method}"/>""");
        StringAssert.Contains(html, """class="combo-chip""");
        StringAssert.Contains(html, """:highlight="true""");
    }

    [TestMethod]
    public void SelectorHyperlinkModeAndClass()
    {
        // mode="chip" is unknown to the client: isCombo asks for combo-box and hyperlink only
        var html = XamlRender.Vue2($$"""<Selector {{NS}} Style="Chip" Label="Категорія" Value="{Bind Filter.Category}"/>""");
        StringAssert.Contains(html, """mode="hyperlink""");
        StringAssert.Contains(html, """class="selector-chip""");
        StringAssert.Contains(html, """:highlight="true""");
    }

    [TestMethod]
    public void SelectorAllItemWithoutClear()
    {
        // reset by the "all" item of the list; the cross is not drawn even when asked for; the reset is null
        var html = XamlRender.Vue2($$"""<Selector {{NS}} Style="Chip" ShowClear="True" Value="{Bind Filter.Category}"/>""");
        StringAssert.Contains(html, """:all-item="true""");
        Assert.DoesNotContain(":use-all", html);
        Assert.DoesNotContain(":has-clear", html);
    }

    [TestMethod]
    public void SelectorUseAllIsTheAuthors()
    {
        // the reset is Id = -1 only when UseAll is written
        var html = XamlRender.Vue2($$"""<Selector {{NS}} Style="Chip" UseAll="True" Value="{Bind Filter.Category}"/>""");
        StringAssert.Contains(html, """:all-item="true""");
        StringAssert.Contains(html, """:use-all="true""");
        Assert.DoesNotContain(":has-clear", html);
    }

    [TestMethod]
    public void SelectorHyperlinkUnchanged()
    {
        var html = XamlRender.Vue2($$"""<Selector {{NS}} Style="Hyperlink" Value="{Bind Filter.Category}"/>""");
        StringAssert.Contains(html, """mode="hyperlink""");
        Assert.DoesNotContain("selector-chip", html);
        Assert.DoesNotContain(":highlight", html);
    }

    [TestMethod]
    public void PeriodPickerClassAndHighlight()
    {
        // the template draws has-value under highlight only, so pickers that are not chips stay as they were
        var html = XamlRender.Vue2($$"""<PeriodPicker {{NS}} Style="Chip" Label="Період" Value="{Bind Filter.Period}" Display="Name"/>""");
        StringAssert.Contains(html, """class="pp-chip""");
        StringAssert.Contains(html, """:highlight="true""");
    }
}
