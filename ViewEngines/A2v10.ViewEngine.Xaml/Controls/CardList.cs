// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Linq;

namespace A2v10.Xaml;

// A collection of cards whose zones are columns of the collection (design/cardlist.md).
// The widths are one --card-columns on the list, the grid inside reads it; a card is a subgrid, so zones align across rows.
// Expand is the card's own state on the client: no selection, no model flag.
[ContentProperty("Columns")]
public class CardList : UIElement
{
	public Object? ItemsSource { get; set; }
	public Object? Mark { get; set; }
	public CardColumnCollection Columns { get; set; } = [];
	public UIElementBase? Details { get; set; }
	public UIElement? EmptyPanel { get; set; }

	public override void RenderElement(RenderContext context, Action<TagBuilder>? onRender = null)
	{
		if (SkipRender(context))
			return;
		var cl = new TagBuilder("a2-card-list", null, IsInGrid);
		onRender?.Invoke(cl);
		MergeAttributes(cl, context);
		// a variable, not grid-template-columns: the root is the scroll box, the grid is inside it
		cl.MergeStyle("--card-columns", String.Join(" ", Columns.Select(c => c.Track)));

		var mbind = GetBinding(nameof(Mark));
		if (mbind != null)
			cl.MergeAttribute("mark", mbind.Path /*without scope, property name*/);
		else if (Mark != null)
			throw new XamlException("The Mark property must be a binding");

		var isBind = GetBinding(nameof(ItemsSource));
		if (isBind != null)
		{
			cl.MergeAttribute(":items-source", isBind.GetPath(context));
			cl.MergeAttribute("v-lazy", isBind.GetPath(context));
		}

		cl.RenderStart(context);
		RenderSlot(context, "card", () =>
		{
			foreach (var col in Columns)
				col.RenderColumn(context);
		});
		if (Details != null)
			RenderSlot(context, "details", () => Details.RenderElement(context));
		if (EmptyPanel != null)
		{
			var panel = new TagBuilder("template");
			context.MergeSlot(panel, "empty");
			panel.RenderStart(context);
			EmptyPanel.RenderElement(context);
			panel.RenderEnd(context);
		}
		cl.RenderEnd(context);
	}

	static void RenderSlot(RenderContext context, String name, Action render)
	{
		var tml = new TagBuilder("template");
		context.MergeSlot(tml, name, "cardItem");
		tml.RenderStart(context);
		using (new ScopeContext(context, "cardItem.item", null))
		{
			render();
		}
		tml.RenderEnd(context);
	}

	protected override void OnEndInit()
	{
		base.OnEndInit();
		// without a fraction track an expanded row widens the Auto tracks of every row
		if (!Columns.Any(c => c.IsFraction))
			throw new XamlException("CardList: at least one CardColumn must take the free space (Width=\"1*\"); without it the Auto columns widen in every row");
		foreach (var col in Columns)
			col.SetParent(this);
		Details?.SetParent(this);
		EmptyPanel?.SetParent(this);
	}

	public override void OnSetStyles(RootContainer root)
	{
		base.OnSetStyles(root);
		foreach (var col in Columns)
			col.OnSetStyles(root);
		Details?.OnSetStyles(root);
		EmptyPanel?.OnSetStyles(root);
	}
}
