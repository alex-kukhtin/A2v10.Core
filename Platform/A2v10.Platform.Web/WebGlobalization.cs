// Copyright © 2025-2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.Extensions.Configuration;

using A2v10.Infrastructure;

namespace A2v10.Platform.Web;


public class WebGlobalization : IGlobalization
{
    // as written: two cultures of one language (en-US, en-GB) are two entries
    private readonly List<String> _availableLocales = [];
    public String? DateLocale { get; private set; }
    public String? NumberLocale { get; private set; }

    public WebGlobalization(IConfiguration _config)
    {
        DateLocale = _config.GetValue<String>("Globalization:DateLocale");
        NumberLocale = _config.GetValue<String>("Globalization:NumberLocale");

        var langs = _config.GetValue<String>("Globalization:AvailableLocales");
        if (langs == null)
            return;
        _availableLocales = [.. langs.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }

    public IReadOnlyCollection<String> AvailableLocales => _availableLocales;

    /* The culture as written in AvailableLocales: the asked one itself (en-GB), else the first of its
     * language ('en', 'en-AU' -> en-US). The language is the first two letters, as UserLocale.Language
     * and the dictionary's file mask read it.
     */
    public String? IsAvailable(String lang)
    {
        var exact = _availableLocales.FirstOrDefault(l => String.Equals(l, lang, StringComparison.OrdinalIgnoreCase));
        if (exact != null || lang.Length < 2)
            return exact;
        return _availableLocales.FirstOrDefault(l => l.Length >= 2 && String.Equals(l[..2], lang[..2], StringComparison.OrdinalIgnoreCase));
    }
}
