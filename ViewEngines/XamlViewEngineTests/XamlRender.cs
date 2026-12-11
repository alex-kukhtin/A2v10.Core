// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using A2v10.Infrastructure;

namespace XamlViewEngineTests;

// A XAML fragment to the HTML the engine writes, Vue 2, no localization: for tests that compare the markup
internal static class XamlRender
{
    public static String Vue2(String xaml)
    {
        var elem = SingleContent.Load(xaml) as UIElementBase;
        Assert.IsNotNull(elem);
        using var writer = new StringWriter();
        var ri = new RenderInfo() { Framework = ClientFramework.Vue2 };
        elem.RenderElement(new RenderContext(elem, ri, new NoLocalizer(), writer));
        return writer.ToString();
    }

    sealed class NoLocalizer : ILocalizer
    {
        public String? Localize(String? locale, String? content, Boolean replaceNewLine = true) => content;
        public String? Localize(String? content) => content;
        public String? this[String? index] => index;
        public IDictionary<String, String> Dictionary => new Dictionary<String, String>();
    }
}
