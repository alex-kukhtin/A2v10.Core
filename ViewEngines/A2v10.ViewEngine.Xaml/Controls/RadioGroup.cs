// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Collections.Generic;

namespace A2v10.Xaml;

// One option of a RadioGroup. Badge is a slot for the existing Badge, not a string: its colour and size are Badge's.
// An empty badge is hidden by its own If, the screen decides whether "0" shows.
// Icon is drawn before the text, as Button's; an item with an icon and no content draws no empty span, so the gap does not shift the icon.
// Tip is the label's title, the tooltip over the whole segment. An icon-only item has no text for the radio's name, so there
// Tip is also the input's aria-label; with text it is not: an aria-label would replace the visible name.
[ContentProperty("Content")]
public class RadioItem : UIElementBase
{
	public Object? Content { get; set; }
	public Object? Value { get; set; }
	public Icon Icon { get; set; }
	public Badge? Badge { get; set; }

	public override void RenderElement(RenderContext context, Action<TagBuilder>? onRender = null)
	{
		throw new XamlException("A RadioItem is rendered by its RadioGroup only");
	}

	internal void RenderItem(RenderContext context, Action<TagBuilder> onInput, Action<TagBuilder>? onRender)
	{
		if (SkipRender(context))
			return;
		var label = new TagBuilder("label", "radio-item");
		onRender?.Invoke(label);
		MergeAttributes(label, context, MergeAttrMode.Visibility | MergeAttrMode.Tip);
		label.RenderStart(context);

		var contBind = GetBinding(nameof(Content));
		var hasContent = contBind != null || Content != null;

		var input = new TagBuilder("input");
		input.MergeAttribute("type", "radio");
		onInput(input);
		var valBind = GetBinding(nameof(Value));
		if (valBind != null)
			input.MergeAttribute(":value", valBind.GetPathFormat(context));
		else if (Value is IJavaScriptSource jsSource)
			input.MergeAttribute(":value", jsSource.GetJsValue(context));
		else if (Value != null)
			input.MergeAttribute("value", Value.ToString());
		else
			throw new XamlException("The Value attribute is required for RadioItem");
		if (!hasContent)
			MergeBindingAttributeString(input, context, "aria-label", nameof(Tip), Tip);
		input.Render(context, TagRenderMode.SelfClosing);

		var hasIcon = RenderIcon(context, Icon);
		if (hasContent || !hasIcon)
		{
			var span = new TagBuilder("span");
			if (contBind != null)
				span.MergeAttribute("v-text", contBind.GetPathFormat(context));
			span.RenderStart(context);
			if (Content is UIElementBase contElem)
				contElem.RenderElement(context);
			else if (contBind == null && Content != null)
				context.Writer.Write(context.LocalizeCheckApostrophe(Content.ToString()?.Trim()));
			span.RenderEnd(context);
		}

		Badge?.RenderElement(context);
		label.RenderEnd(context);
	}

	protected override void OnEndInit()
	{
		base.OnEndInit();
		if (Content is XamlElement contElem)
			contElem.SetParent(this);
		Badge?.SetParent(this);
	}

	public override void OnSetStyles(RootContainer root)
	{
		base.OnSetStyles(root);
		if (Content is UIElementBase contElem)
			contElem.OnSetStyles(root);
		Badge?.OnSetStyles(root);
	}
}

public class RadioItems : List<RadioItem>
{
}

// A filter value from a few options, all visible (design/radiogroup.md). Native radios with v-model, rendered here:
// no client component. The name is generated per instance, so two groups on a page keep their own choice.
// Values are scalars: a radio compares :value by equality, an object would be compared by identity.
// With ItemsSource the only RadioItem is the template of every option, bound in the item's scope.
[ContentProperty("Children")]
public class RadioGroup : ValuedControl
{
	public Object? ItemsSource { get; set; }

	RadioItems? _children;

	public RadioItems Children
	{
		get
		{
			_children ??= [];
			return _children;
		}
		set
		{
			_children = value;
		}
	}

	public override void RenderElement(RenderContext context, Action<TagBuilder>? onRender = null)
	{
		if (CheckDisabledModel(context))
			return;
		var valBind = GetBinding(nameof(Value))
			?? throw new XamlException("The Value property of RadioGroup must be a binding");

		// a fieldset: its disabled disables every radio inside, natively
		var group = new TagBuilder("fieldset", "radio-group", IsInGrid);
		onRender?.Invoke(group);
		MergeAttributes(group, context, MergeAttrMode.SpecialTab);
		// the label is rendered as text below, not as the attribute a component would take
		group.RemoveAttribute("label");
		group.RemoveAttribute(":label");
		group.MergeAttribute("role", "radiogroup");
		SetSize(group, nameof(RadioGroup));
		MergeDisabled(group, context, nativeControl: true);
		group.RenderStart(context);

		TagBuilder.RenderSpanText(context, "radio-group-label", GetBinding(nameof(Label)),
			Label != null ? context.LocalizeCheckApostrophe(Label) : null);

		var name = $"rg-{Guid.NewGuid():N}";
		// before the item scope: the value is the page's, not the item's
		var modelPath = valBind.GetPath(context);
		void onInput(TagBuilder input)
		{
			input.MergeAttribute("name", name);
			input.MergeAttribute("v-model", modelPath);
		}

		var isBind = GetBinding(nameof(ItemsSource));
		if (isBind != null)
		{
			if (_children == null || _children.Count != 1)
				throw new XamlException("A RadioGroup with ItemsSource must have exactly one RadioItem as the template");
			var tml = new TagBuilder("template");
			tml.MergeAttribute("v-for", $"(rgItem, rgIndex) in {isBind.GetPath(context)}");
			context.MergeForTemplateKey(tml, "rgIndex");
			tml.RenderStart(context);
			using (new ScopeContext(context, "rgItem", isBind.Path))
			{
				_children[0].RenderItem(context, onInput, (tag) => context.MergeForItemKey(tag, "rgIndex"));
			}
			tml.RenderEnd(context);
		}
		else if (_children != null)
		{
			foreach (var item in _children)
				item.RenderItem(context, onInput, null);
		}
		group.RenderEnd(context);
	}

	protected override void OnEndInit()
	{
		base.OnEndInit();
		if (_children != null)
			foreach (var ch in _children)
				ch.SetParent(this);
	}

	public override void OnSetStyles(RootContainer root)
	{
		base.OnSetStyles(root);
		if (_children != null)
			foreach (var ch in _children)
				ch.OnSetStyles(root);
	}
}
