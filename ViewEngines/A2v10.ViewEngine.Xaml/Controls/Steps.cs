// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Text.RegularExpressions;

namespace A2v10.Xaml;

// A line of stages (design/steps.md): ItemsSource are the steps, Value the current one, the content is the step's template.
// The client finds the current step by $id and gives each step its state by index: done, current, pending.
// The state is the class of the step and three flags in the template: {Bind $done}, {Bind $current}, {Bind $pending}.
// Flags, not a $state string: a binding is a path, the reader takes no comparison. The three names are reserved in the template.
// Display only: no click, no write back.
[ContentProperty("Content")]
public partial class Steps : UIElement
{
	public Object? ItemsSource { get; set; }
	public Object? Value { get; set; }
	public Orientation Orientation { get; set; } = Orientation.Horizontal;
	public UIElementBase? Content { get; set; }

	// the flags are not fields of the step: the component puts them into the slot beside the item
	static String ReplaceScope(String path) => StateFlag().Replace(path, "stepItem.$1");

	[GeneratedRegex(@"stepItem\.item\.\$(done|current|pending)\b")]
	private static partial Regex StateFlag();

	public override void RenderElement(RenderContext context, Action<TagBuilder>? onRender = null)
	{
		if (SkipRender(context))
			return;
		var steps = new TagBuilder("a2-steps", null, IsInGrid);
		onRender?.Invoke(steps);
		MergeAttributes(steps, context);
		steps.AddCssClass(Orientation.ToString().ToLowerInvariant());

		var isBind = GetBinding(nameof(ItemsSource));
		if (isBind != null)
			steps.MergeAttribute(":items-source", isBind.GetPath(context));

		// the whole reference: the client compares by $id, nothing is written back
		var valBind = GetBinding(nameof(Value));
		if (valBind != null)
			steps.MergeAttribute(":value", valBind.GetPath(context));
		else if (Value != null)
			throw new XamlException("The Value property must be a binding");

		steps.RenderStart(context);
		if (Content != null)
		{
			var tml = new TagBuilder("template");
			context.MergeSlot(tml, "step", "stepItem");
			tml.RenderStart(context);
			using (new ScopeContext(context, "stepItem.item", isBind?.Path, ReplaceScope))
			{
				Content.RenderElement(context);
			}
			tml.RenderEnd(context);
		}
		steps.RenderEnd(context);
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
