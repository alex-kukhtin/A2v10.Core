// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

namespace XamlViewEngineTests;

// CardList (design/cardlist.md): the widths are one grid on the list, the zones and details are slots of a card
[TestClass]
[TestCategory("Xaml View Engine")]
public class CardListTests
{
    const String NS = "xmlns=\"clr-namespace:A2v10.Xaml;assembly=A2v10.Xaml\"";

    [TestMethod]
    public void RendersColumnsAsOneGrid()
    {
        var html = XamlRender.Vue2($$"""
            <CardList {{NS}} ItemsSource="{Bind Tenders}" Mark="{Bind Attention}">
                <CardColumn Width="1*"><Span Content="{Bind Name}"/></CardColumn>
                <CardColumn Width="Auto" Align="Right"><Span Content="{Bind Amount}"/></CardColumn>
                <CardColumn Width="280px"/>
                <CardList.Details><Span Content="{Bind Memo}"/></CardList.Details>
                <CardList.EmptyPanel><Span Content="Empty"/></CardList.EmptyPanel>
            </CardList>
            """);
        Assert.AreEqual("""<a2-card-list mark="Attention" :items-source="Tenders" v-lazy="Tenders" style="--card-columns:minmax(0,1fr) auto 280px">""" +
            """<template slot="card" slot-scope="cardItem">""" +
                """<div class="card-column"><span v-text="cardItem.item.Name"></span></div>""" +
                """<div class="card-column text-right"><span v-text="cardItem.item.Amount"></span></div>""" +
                """<div class="card-column"></div>""" +
            """</template>""" +
            """<template slot="details" slot-scope="cardItem"><span v-text="cardItem.item.Memo"></span></template>""" +
            """<template slot="empty"><span>Empty</span></template>""" +
            """</a2-card-list>""", html);
    }

    // MinWidth is the floor of the track: below the sum of floors the list scrolls sideways
    [TestMethod]
    public void MinWidthIsTrackFloor()
    {
        var html = XamlRender.Vue2($$"""
            <CardList {{NS}} ItemsSource="{Bind Tenders}">
                <CardColumn Width="1*" MinWidth="300px"/>
                <CardColumn Width="Auto" MinWidth="8rem"/>
                <CardColumn Width="200px"/>
            </CardList>
            """);
        StringAssert.StartsWith(html, """<a2-card-list :items-source="Tenders" v-lazy="Tenders" style="--card-columns:minmax(300px,1fr) minmax(8rem,auto) 200px">""");
    }

    [TestMethod]
    public void WithoutFractionColumnRefused()
    {
        var ex = Assert.Throws<XamlException>(() => SingleContent.Load($$"""
            <CardList {{NS}}>
                <CardColumn Width="Auto"/>
                <CardColumn Width="280px"/>
            </CardList>
            """));
        Assert.AreEqual("CardList: at least one CardColumn must take the free space (Width=\"1*\"); without it the Auto columns widen in every row", ex.Message);
    }

    // CardColumn has no If/Show/Hide at all: the reader refuses it, a binding included
    [TestMethod]
    public void IfOnColumnRefused()
    {
        var ex = Assert.ThrowsExactly<A2v10.System.Xaml.XamlException>(() => SingleContent.Load($$"""
            <CardList {{NS}}>
                <CardColumn Width="1*" If="{Bind IsNew}"/>
            </CardList>
            """));
        Assert.AreEqual("Property If not found", ex.Message);
    }
}
