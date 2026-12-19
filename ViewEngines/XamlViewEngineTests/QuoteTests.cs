// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

namespace XamlViewEngineTests;

// A translation is written into the markup as is: a quote in it must not close the attribute or the JS string around it
[TestClass]
[TestCategory("Xaml View Engine")]
public class QuoteTests
{
    const String NS = "xmlns=\"clr-namespace:A2v10.Xaml;assembly=A2v10.Xaml\"";

    [TestMethod]
    public void QuoteInAttributeIsEncoded()
    {
        var html = XamlRender.Vue2($$"""<TextBox {{NS}} Label="Договір &quot;Оптовий&quot;" Value="{Bind Agent.Name}"/>""");
        StringAssert.Contains(html, "Договір &quot;Оптовий&quot;");
        Assert.DoesNotContain("\"Оптовий\"", html);
    }

    // the text as the localizer hands it over: element syntax, the markup extension takes no bare apostrophe
    static String ButtonWithConfirm(String message) => XamlRender.Vue2($$"""
        <Button {{NS}} Content="Go">
            <Button.Command>
                <BindCmd Command="Execute" CommandName="go">
                    <BindCmd.Confirm>
                        <Confirm Message="{{message}}"/>
                    </BindCmd.Confirm>
                </BindCmd>
            </Button.Command>
        </Button>
        """);

    [TestMethod]
    public void ApostropheInConfirmIsEscaped()
    {
        var html = ButtonWithConfirm("Обов'язкове");
        StringAssert.Contains(html, @"message: 'Обов\'язкове'");
    }

    [TestMethod]
    public void EscapedApostropheIsKept()
    {
        // a classic dictionary writes \' for a JS string itself: escaping it again would close the string
        var html = ButtonWithConfirm(@"Обов\'язкове");
        StringAssert.Contains(html, @"message: 'Обов\'язкове'");
        Assert.DoesNotContain(@"\\'", html);
    }
}
