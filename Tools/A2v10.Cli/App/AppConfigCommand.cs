// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.CommandLine;
using System.Dynamic;
using System.Threading.Tasks;
using System.IO;
using System.Xml.Linq;
using System.Linq;
using System.Collections.Generic;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

using A2v10.Infrastructure;

namespace A2v10.Cli;

internal class AppConfigCommand(IServiceProvider services)
{
    private readonly IConfiguration _config = services.GetRequiredService<IConfiguration>();
    private readonly AppOptions _appOptions = services.GetRequiredService<IOptions<AppOptions>>().Value;
    private readonly IHostEnvironment _hostEnvironment = services.GetRequiredService<IHostEnvironment>();
    private readonly HostRoot _rootHost = services.GetRequiredService<HostRoot>();

    internal Command Build()
    {
        var cmd = new Command("config", "Show application configuration");

        cmd.SetAction(r => JsonResult.Try(() => AppConfig()));
        return cmd;
    }

    Task<Object> AppConfig()
    {
        var info = new ExpandoObject()
        {
            { "multiTenant", _config.GetValue<Boolean>("Application:MultiTenant") },
            { "metadataEnabled", HostProject.Create(services).IsMetadataEnabled },
            { "hostRoot", _rootHost.Host },
            { "modules", GetModules() }
        };
        return Task.FromResult<Object>(info);
    }

    List<ExpandoObject> GetModules()
    {
        if (_appOptions.Modules == null)
            return [];

        var cd = _hostEnvironment.ContentRootPath;

        String? getModlulePath(String key, ModuleInfo mi)
        {
            // nullables is significant for LLM
            if (mi.Path is null || !String.IsNullOrEmpty(mi.Assembly))
                return null;
            if (mi.Path.Contains("clr-type:") || mi.Path.StartsWith(ModuleInfo.NoFilesPath))
                return null;
            if (mi.Path.Contains("A2v10."))
                return null;
            var fullPath = Path.GetFullPath(mi.Path);
            var root = Path.GetRelativePath(cd, fullPath);
            // a root the model would write endpoints into and the host would never read
            if (!Directory.Exists(fullPath))
                throw new InvalidOperationException($"Module '{key}': its Path in {_rootHost.Host}/appsettings.json resolves to {root}, and there is no such folder.");
            return root;
        }


        return [.._appOptions.Modules.Select(x => new ExpandoObject()
                {
                    { "prefix", x.Value.Default ? String.Empty : $"${x.Key.ToLowerInvariant()}" },
                    { "root",  getModlulePath(x.Key, x.Value) }
                }
            ).OrderBy(m => m.Get<String>("prefix"))
        ];
    }
}