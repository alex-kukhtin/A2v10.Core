// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Collections.Generic;

namespace A2v10.Xaml;

// A zone of every card; its width is a track of CardList's grid, declared next to the content.
// No If/Show/Hide/Render: a cell missing in one row shifts the zones after it in that row only. Hide inside the zone.
// Width omitted is 1*: the one zone that takes the rest.
// MinWidth is the track's floor: below the sum of floors the list scrolls sideways in its own box.
[ContentProperty("Content")]
public class CardColumn : XamlElement
{
	public GridLength Width { get; set; } = GridLength.Fr1();
	public Length? MinWidth { get; set; }
	public TextAlign Align { get; set; }
	public UIElementBase? Content { get; set; }

	// takes the free space, 1* as well as 2* or MinMax(200px;1*)
	internal Boolean IsFraction => Width.Value?.Contains("fr") == true;

	// a bare 1* has the floor 0, not its content: a long text in it does not widen the track in every row.
	// Auto keeps its content as the floor: when the floors do not fit, the list scrolls instead of crushing a zone
	internal String? Track
	{
		get
		{
			if (MinWidth != null)
				return $"minmax({MinWidth.Value},{Width.Value})";
			if (Width.Value is String v && v.EndsWith("fr") && !v.Contains('('))
				return $"minmax(0,{v})";
			return Width.Value;
		}
	}

	internal void RenderColumn(RenderContext context)
	{
		var cell = new TagBuilder("div", "card-column");
		if (Align != TextAlign.Left)
			cell.AddCssClass("text-" + Align.ToString().ToLowerInvariant());
		cell.RenderStart(context);
		Content?.RenderElement(context);
		cell.RenderEnd(context);
	}

	protected override void OnEndInit()
	{
		base.OnEndInit();
		Content?.SetParent(this);
	}

	public override void OnSetStyles(RootContainer root)
	{
		base.OnSetStyles(root);
		Content?.OnSetStyles(root);
	}
}

public class CardColumnCollection : List<CardColumn>
{
}
