// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Linq;
using System.Text.Json;
using System.Xml;
using System.Threading.Tasks;
using System.IO;
using System.Text;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using A2v10.Infrastructure;
using A2v10.Services;
using A2v10.Metadata;
using A2v10.Metadata.Cli;
using A2v10.Data.Interfaces;
using A2v10.Data.Providers;
using A2v10.ViewEngine.Xaml;
using A2v10.Platform.Web;
using System.Xml.Linq;

namespace A2v10.Cli;

/*
* https://learn.microsoft.com/en-us/dotnet/standard/commandline/syntax
*/
internal sealed partial class Program
{
    static async Task<int> Main(string[] args) 
    {
        try
        {
            // a parse error is the parser's own code; a failed command sets ExitCode in JsonResult.Fail
            var code = await (new Program(HostArgument(args)).RunAsync(args));
            if (code != 0)
                return code;
        }
        catch (Exception ex)
        {
            JsonResult.Fail(ex);
        }
        return Environment.ExitCode;
    }

    private readonly IServiceProvider _services;

    // every command takes it: added to the root in RunAsync
    private static readonly Option<String> _hostOption = new("--host")
    {
        Description = "The host folder, relative to the application root: --host WebApp. Required when the application has more than one.",
        HelpName = "folder",
        Recursive = true
    };

    /* Read ahead of the real parse: the commands are built from the services, and the services from
     * the host's configuration. The tokens, not GetValue: a '--host' without a value is reported by
     * the real parse, as any other mistake of the call.
     */
    private static String? HostArgument(String[] args)
    {
        var root = new RootCommand() { TreatUnmatchedTokensAsErrors = false };
        root.Options.Add(_hostOption);
        return root.Parse(args).GetResult(_hostOption)?.Tokens.FirstOrDefault()?.Value;
    }

    // the folder names as the host is addressed: relative to the current directory
    private static List<String> FindHostFolders(String dir) =>
        [.. Directory.EnumerateDirectories(dir)
            .Select(d => Path.GetFileName(d))
            .Where(fn => (fn.Contains("WebApp", StringComparison.OrdinalIgnoreCase) || fn.Contains("WebApiHost", StringComparison.OrdinalIgnoreCase))
                && File.Exists(Path.Combine(dir, fn, "appsettings.json")))];

    /* Checked before the file is added: a source that throws on load stays in the configuration's
     * list and throws again on the next rebuild. The options are those of the JSON configuration
     * provider - appsettings.json may carry comments and trailing commas.
     */
    private static String? JsonRefusal(String file)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file),
                new JsonDocumentOptions() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return null;
        }
        catch (JsonException ex)
        {
            // the parser's own text ends with its 0-based position: cut, the position is given 1-based
            var reason = ex.Message;
            var at = reason.IndexOf(" LineNumber:", StringComparison.Ordinal);
            if (at > 0)
                reason = reason[..at];
            return ex.LineNumber is Int64 line
                ? $"{file} is not valid JSON at line {line + 1}, position {ex.BytePositionInLine + 1}: {reason}"
                : $"{file} is not valid JSON: {reason}";
        }
    }

    private static (String? Folder, String? Refusal) ResolveHost(IConfigurationBuilder config, String cdPath, String? hostArgument)
    {
        var folders = FindHostFolders(cdPath);
        String folder;
        if (hostArgument != null)
        {
            // named, so taken as it is: the search by name only lists what there is
            folder = hostArgument.TrimEnd('/', '\\');
            if (!File.Exists(Path.Combine(cdPath, folder, "appsettings.json")))
                return (null, $"--host {hostArgument}: there is no such folder with appsettings.json in {cdPath}. Available: {(folders.Count > 0 ? String.Join(", ", folders) : "none")}.");
        }
        else if (folders.Count == 0)
            return (null, null);
        else if (folders.Count > 1)
            // two hosts are a legal layout, and which one is meant is not guessed from the names
            return (null, $"More than one host folder in {cdPath}: {String.Join(", ", folders)}. Add --host <folder> to the command, e.g. --host {folders[0]}.");
        else
            folder = folders[0];

        // one csproj per host folder: the secrets id is read from it, and so is the platform version (HostProject)
        var projects = Directory.EnumerateFiles(folder, "*.csproj").Select(f => Path.GetFileName(f)).ToList();
        if (projects.Count > 1)
            return (null, $"More than one project in the host folder {folder}: {String.Join(", ", projects)}. Expected one .csproj.");

        // every refusal before the first source is added: a refused host loads no configuration, as a missing one
        String? userSecretsId = null;
        if (projects.Count == 1)
        {
            var csproj = $"{folder}/{projects[0]}";
            try
            {
                userSecretsId = XDocument.Load(csproj).Descendants("UserSecretsId").FirstOrDefault()?.Value;
            }
            catch (XmlException ex)
            {
                return (null, $"{csproj} is not valid XML: {ex.Message}");
            }
        }

        var settings = $"{folder}/appsettings.json";
        if (JsonRefusal(settings) is String json)
            return (null, json);
        config.AddJsonFile(settings, optional: false);
        if (!String.IsNullOrEmpty(userSecretsId))
            config.AddUserSecrets(userSecretsId);
        return (folder, null);
    }

    private Program(String? hostArgument)
    {
        var host = Host.CreateApplicationBuilder();

        var cdPath = Directory.GetCurrentDirectory();
        var (webAppFolder, hostRefusal) = ResolveHost(host.Configuration, cdPath, hostArgument);

        host.Services.UseSimpleDbContext();

        // the metadata layer registers itself (UseAppMetadata below); the platform's services keep the host's lifetimes
        host.Services
            .AddScoped<IDataService, DataService>()
            .AddScoped<IModelJsonReader, ModelJsonReader>()
            .AddScoped<IExternalDataProvider, ExternalDataContext>()
            .AddSingleton<IAppVersion, PlatformAppVersion>()
            .AddScoped<ICurrentUser, CurrentUser>()
            .AddSingleton<ISqlQueryTextProvider, NullSqlQueryTextProvider>()
            // the server's dictionaries, not an empty one: 'meta validate' checks keys against them
            .AddScoped<ILocalizer, WebLocalizer>()
            .AddSingleton<ILocalizerDictionary, WebLocalizerDictionary>()
            .AddSingleton<IWebHostFilesProvider, HostFilesProvider>()
            .AddSingleton<IProfiler, NullProfiler>()
            .AddScoped<IApplicationHost, WebApplicationHost>()
            .AddScoped<IDataScripter, VueDataScripter>()
            .AddSingleton<HostRoot>((_) => new HostRoot(webAppFolder, cdPath, hostRefusal));

        host.Services.AddSingleton<IAppCodeProvider, AppCodeProvider>()
           .AddSingleton<IModelJsonPartProvider, ModelJsonPartProvider>()
           .AddSingleton<IXamlPartProvider, XamlPartProvider>();

        // the pages too: validate builds every view, materialize writes one
        host.Services.UseAppMetadata()
            .UseAppMetadataXaml();

        host.Services.Configure<AppOptions>(opts =>
        {
            String? getModulePath(ModuleInfo mi)
            {
                if (mi.Path == null)
                    return ModuleInfo.NoFilesPath;
                if (!String.IsNullOrEmpty(mi.Assembly))
                    return ModuleInfo.NoFilesPath;
                if (mi.Path.StartsWith("clr-type:"))
                    return ModuleInfo.NoFilesPath;
                return webAppFolder != null ? Path.Combine(webAppFolder, mi.Path) : null;
            }

            host.Configuration.GetSection("application").Bind(opts);
            opts.Modules = host.Configuration.GetSection("application:modules")
                .GetChildren().ToDictionary<IConfigurationSection, String, ModuleInfo>(
                    x => x.Key,
                    x =>
                    {
                        var mi = new ModuleInfo();
                        x.Bind(mi);
                        return new ModuleInfo()
                        {
                            Default = mi.Default,
                            // CurrentDirectory is Root!!!
                            Path = getModulePath(mi)
                        };
                    },
                    StringComparer.InvariantCultureIgnoreCase);
            opts.Environment.Watch = false;
        });


        host.Services.Configure<DataConfigurationOptions>(opts =>
        {
            opts.ConnectionStringName = "Default";
        });

        Console.OutputEncoding = Encoding.UTF8;

        /* Scopes are checked on every run, not only under Development (the host's default): a singleton
         * holding a scoped service builds silently elsewhere, and 'a2' failed only on a machine that set
         * DOTNET_ENVIRONMENT. RunAsync constructs every command, and each takes its services in the
         * constructor, so every run resolves - and checks - all the CLI uses. Not ValidateOnBuild: it
         * demands what the CLI never asks for (the print handler's report engines). One run is one
         * request, so one scope.
         */
        host.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions()
        {
            ValidateScopes = true
        }));
        _services = host.Build().Services.CreateScope().ServiceProvider;
    }

}