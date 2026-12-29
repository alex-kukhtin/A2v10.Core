// Copyright © 2023-2024 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Dynamic;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

using A2v10.Infrastructure;

namespace A2v10.Identity.UI;

public class SetLocaleHandler(IServiceProvider serviceProvider) : IClrInvokeTarget
{
    private readonly IAppUserProfile _profile = serviceProvider.GetRequiredService<IAppUserProfile>();

    public async Task<object> InvokeAsync(ExpandoObject args)
    {
        var locale = args.Get<String>("Locale")
			?? throw new InvalidOperationException("Locale is null");

        await _profile.SetPersonalAsync(null, locale, null);

        return new ExpandoObject();
    }
}
