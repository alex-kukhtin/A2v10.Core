// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.CommandLine;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

using A2v10.Metadata;

namespace A2v10.Cli;

/* The keys the application shows that one language has no translation for - the whole application,
 * because the dictionary is one. The language is required: an application in two languages is
 * checked twice, and a default would hide which one was. See CLAUDE.md, "localization validate".
 */
internal sealed class LocalizationValidateCommand(IServiceProvider services)
{
    private readonly LocalizationValidator _validator = services.GetRequiredService<LocalizationValidator>();

    internal Command Build()
    {
        var cmd = new Command("validate",
            "List the localization keys the application shows that the dictionary of a language does not translate: " +
            "the keys of every file the author wrote and of everything the platform generates - the screens of every " +
            "metadata endpoint, the names of set values, operations and monikers, the empty group of a report. " +
            "'missing' is each key as a line of _localization/*.txt spells it, with where it is used; 'unscanned' - " +
            "the endpoints whose screens could not be built, so their keys were not checked (meta validate says why). " +
            "Nothing is written and the database is not read. A key composed at run time from a value is not seen.");
        var localeArg = new Argument<String>("locale")
        {
            Description = "The language checked, as Globalization:Locale spells it (e.g. uk-UA, en-US)"
        };
        cmd.Arguments.Add(localeArg);

        cmd.SetAction(r => JsonResult.Try(() => Validate(r.GetValue(localeArg)!)));
        return cmd;
    }

    private async Task<Object> Validate(String locale)
    {
        HostProject.Create(services).EnsureForMeta();

        return await _validator.ValidateAsync(locale);
    }
}
