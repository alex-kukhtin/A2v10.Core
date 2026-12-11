// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

namespace XamlViewEngineTests;

// Steps (design/steps.md): the step's content is a slot with the step in scope, the state flags are the slot's values, not fields
[TestClass]
[TestCategory("Xaml View Engine")]
public class StepsTests
{
    const String NS = "xmlns=\"clr-namespace:A2v10.Xaml;assembly=A2v10.Xaml\"";

    [TestMethod]
    public void HorizontalInCardZone()
    {
        // the set of stages from the root, the current one from the card's record
        var html = XamlRender.Vue2($$"""
            <CardList {{NS}} ItemsSource="{Bind Tenders}">
                <CardColumn>
                    <Steps ItemsSource="{Bind Root.Stages}" Value="{Bind Stage}">
                        <Span Content="{Bind Name}"/>
                    </Steps>
                </CardColumn>
            </CardList>
            """);
        StringAssert.Contains(html, """<a2-steps class="horizontal" :items-source="$data.Stages" :value="cardItem.item.Stage">""" +
            """<template slot="step" slot-scope="stepItem"><span v-text="stepItem.item.Name"></span></template></a2-steps>""");
    }

    [TestMethod]
    public void StateFlagsAreSlotValues()
    {
        var html = XamlRender.Vue2($$"""
            <Steps {{NS}} ItemsSource="{Bind Tender.Stages}" Value="{Bind Tender.Stage}" Orientation="Vertical">
                <StackPanel>
                    <Span Content="{Bind Name}" Bold="{Bind $current}"/>
                    <Span If="{Bind $pending}">попереду</Span>
                    <Span If="{Bind !$done}" Content="{Bind $done}"/>
                </StackPanel>
            </Steps>
            """);
        Assert.AreEqual("""<a2-steps class="vertical" :items-source="Tender.Stages" :value="Tender.Stage">""" +
            """<template slot="step" slot-scope="stepItem"><div class="stack-panel vertical"><template>""" +
                """<span :class="{bold: stepItem.current, }" v-text="stepItem.item.Name"></span>""" +
                """<span v-if="stepItem.pending">попереду</span>""" +
                """<span v-if="!stepItem.done" v-text="stepItem.done"></span>""" +
            """</template></div></template></a2-steps>""", html);
    }

    [TestMethod]
    public void ValueNotBindingRefused()
    {
        var ex = Assert.ThrowsExactly<XamlException>(() => XamlRender.Vue2($$"""<Steps {{NS}} ItemsSource="{Bind Stages}" Value="2"/>"""));
        Assert.AreEqual("The Value property must be a binding", ex.Message);
    }
}
