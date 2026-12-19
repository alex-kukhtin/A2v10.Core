// Copyright © 2015-2025 Oleksandr Kukhtin. All rights reserved.

using System.Collections.Generic;
using System.ComponentModel;
using A2v10.Infrastructure;

namespace A2v10.Xaml;
public class XamlElement : ISupportBinding, IInitComplete, IBindWriter
{

	internal XamlElement? Parent { get; private set; }
	internal Dictionary<String, Object>? _attachedProps;

	public Action<XamlElement>? Bindings { get; init; }
	public Action<IDictionary<String, Object>>? Attach { get; set; }

	BindImpl? _bindImpl;

	#region ISupportBinding
	public BindImpl BindImpl
	{
		get
		{
			_bindImpl ??= new BindImpl();
			return _bindImpl;
		}
	}

	public Bind? GetBinding(String name)
	{
		return _bindImpl?.GetBinding(name);
	}


    #region IBindWriter
    public String? CreateMarkup(String name)
    {
		if (_bindImpl == null)
			return null;
        var bind = _bindImpl.GetBindingBase(name);
        if (bind != null)
            return bind.CreateMarkup();
        return null;
    }
    #endregion

    public void SetBinding(String name, BindBase? bind)
	{
		if (bind == null)
			return;
		if (bind is ISupportInitialize init)
			init.EndInit();
		BindImpl.SetBinding(name, bind);
	}

	public BindCmd? GetBindingCommand(String name)
	{
		return _bindImpl?.GetBindingCommand(name);
	}
	#endregion

	protected virtual void OnEndInit()
	{
		Bindings?.Invoke(this);
		if (Attach != null)
		{
			_attachedProps = [];
			Attach.Invoke(_attachedProps);
		}
	}

	public virtual void OnSetStyles(RootContainer root)
	{

	}

	public void SetParent(XamlElement parent)
	{
		Parent = parent;
		OnEndInit();
	}

	protected virtual T? FindInside<T>() where T : class
	{
		if (this is T tT)
			return tT;
		return null;
	}

	internal T? FindParentExact<T>() where T : class
	{
		var p = Parent;
		while (p != null)
		{
			if (p is T tT)
				return tT;
			p = p.Parent;
		}
		return default;
	}

	internal T? FindParent<T>() where T : class
	{
		var p = Parent;
		while (p != null)
		{
			var t = p.FindInside<T>();
			if (t != null)
				return t;
			p = p.Parent;
		}
		return default;
	}


	public void MergeBoolAttribute(TagBuilder tag, RenderContext context, String propName, Boolean value)
	{
		var attrBind = GetBinding(propName);
		// bool attrs always with ':'
		String attrName = $":{propName.ToLowerInvariant()}";
		if (attrBind != null)
			tag.MergeAttribute(attrName, attrBind.GetPath(context), true);
		else if (value)
			tag.MergeAttribute(attrName, value.ToString().ToLowerInvariant(), true);

	}

	public void MergeBoolAttributeIfExists(TagBuilder tag, RenderContext context, String propName, Boolean? value)
	{
		var attrBind = GetBinding(propName);
		// bool attrs always with ':'
		String attrName = $":{propName.ToLowerInvariant()}";
		if (attrBind != null)
			tag.MergeAttribute(attrName, attrBind.GetPath(context), true);
		else if (value != null)
			tag.MergeAttribute(attrName, value.ToString()!.ToLowerInvariant(), true);

	}

	public String? GetBindingString(RenderContext context, String propertyName, String? propValue)
	{
		String? resVal = null;
		var bindString = GetBinding(propertyName);
		if (bindString != null)
			resVal = bindString.GetPathFormat(context);
		else if (propValue != null)
			resVal = $"'{context.LocalizeJsString(propValue)}'";
		return resVal;
	}

	internal void MergeBindingAttributeBool(TagBuilder tag, RenderContext context, String attrName, String propName, Boolean? propValue, Boolean bInvert = false)
	{
		String? attrVal = null;
		var attrBind = GetBinding(propName);
		if (attrBind != null)
			attrVal = attrBind.GetTypedPath(context, TypeCheckerTypeCode.Boolean);
		else if (propValue != null)
			attrVal = propValue.ToString()!.ToLowerInvariant();
		if (attrVal == null)
			return;
		if (bInvert)
			attrVal = "!" + attrVal;
		tag.MergeAttribute(attrName, attrVal);
	}

	internal void MergeCommandAttribute(TagBuilder tag, RenderContext context, Boolean withHref = true)
	{
		var cmd = GetBindingCommand("Command");
		if (cmd == null)
			return;
		cmd.MergeCommandAttributes(tag, context);
		tag.MergeAttribute("@click.stop.prevent", cmd.GetCommand(context, indirect: false, argument: null, src: this));
		if (withHref)
			tag.MergeAttribute(":href", cmd.GetHrefForCommand(context));
	}

	// aria-label only; whether the control needs it (icon-only, no Tip) is the caller's call
	internal void MergeAriaLabel(TagBuilder tag, RenderContext context)
	{
		var label = GetBindingCommand("Command")?.DefaultAriaLabel;
		if (label != null)
			tag.MergeAttribute("aria-label", context.Localize(label));
	}

	internal Boolean RenderIcon(RenderContext context, Icon icon, String? addClass = null)
	{
		var iconBind = GetBinding("Icon");
		if (icon == Icon.NoIcon && iconBind == null)
			return false;
		var iTag = new TagBuilder("i", "ico");
		if (iconBind != null)
			iTag.MergeAttribute(":class", $"'ico-' + {iconBind.GetPath(context)}");
		else if (icon != Icon.NoIcon)
			iTag.AddCssClass($"ico-{icon.ToString().ToKebabCase()}");
		iTag.AddCssClass(addClass);
		iTag.Render(context);
		context.RenderSpace(); // after icon - always
		return true;
	}

	#region IInitComplete
	public virtual void InitComplete()
	{
		OnEndInit();
	}
	#endregion


	public static T Create<T>(Action<BindImpl>? action) where T : ISupportBinding, new()
	{
		var elem = new T();
		action?.Invoke(elem.BindImpl);
		return elem;
	}
}

