// Copyright © 2015-2022 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;

using A2v10.Data.Interfaces;

namespace A2v10.Infrastructure;
public abstract class BaseLocalizer(ICurrentUser user) : ILocalizer, IDataLocalizer
{
	protected abstract IDictionary<String, String> GetLocalizerDictionary(String locale);

	private readonly ICurrentUser _user = user;

    public IDictionary<String, String> Dictionary
	{ 
		get {
			String locale = _user.Locale.Locale;
			locale ??= Thread.CurrentThread.CurrentUICulture.Name;
			return GetLocalizerDictionary(locale);	
		}
	}

	/* A date written by the server into text it does not localize itself - @[Date:2026-12-01] - shown in
	 * the reader's culture, the same locale the dictionary is chosen by. ISO in, so the writer needs no culture.
	 */
	private const String DatePrefix = "@Date:";

	String GetLocalizedValue(String? locale, String key)
	{
		if (locale == null)
		{
			locale = _user.Locale.Locale;
			locale ??= Thread.CurrentThread.CurrentUICulture.Name;
		}
		if (key.StartsWith(DatePrefix, StringComparison.Ordinal)
			&& DateTime.TryParseExact(key[DatePrefix.Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
			return date.ToString("d", CultureInfo.GetCultureInfo(locale));
		var dict = GetLocalizerDictionary(locale);
		if (dict.TryGetValue(key, out String? value))
			return value;
		return key;
	}

	public String? Localize(String? content)
	{
		return Localize(null, content);
	}
	public String? this[String? index] => Localize($"@[{index}]");

	public String? Localize(String? locale, String? content, Boolean replaceNewLine = true)
	{
		if (content == null)
			return null;
		String s = content;
		if (replaceNewLine)
			s = content.Replace("\\n", "\n");
		var sb = new StringBuilder();
		Int32 xpos = 0;
		String key;
		do
		{
			Int32 start = s.IndexOf("@[", xpos);
			if (start == -1)
				break;
			Int32 end = s.IndexOf(']', start + 2);
			if (end == -1)
				break;
			else
				key = $"@{s.Substring(start + 2, end - start - 2)}";

			var value = GetLocalizedValue(locale, key);
			sb.Append(s[xpos..start]);
			sb.Append(value);
			xpos = end + 1;
		} while (true);
		// tail!
		sb.Append(s[xpos..]);
		return sb.ToString();
	}
}

