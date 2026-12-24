// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Dynamic;
using System.CommandLine;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using A2v10.Infrastructure;
using A2v10.Data.Core.Extensions;

namespace A2v10.Cli;

internal class ResolveEndpointCommand(IServiceProvider services)
{
    private readonly IDataService _dataService = services.GetRequiredService<IDataService>();
    private readonly AppOptions _appOptions = services.GetRequiredService<IOptions<AppOptions>>().Value;
    private readonly HostRoot _hostRoot = services.GetRequiredService<HostRoot>();

    private const String NoRecordId = "No record id: the structure of the response is checked, not its data from the database.";

    internal IList<Command> Register(Command root)
    {
        root.Subcommands.Add(BuildAction());
        root.Subcommands.Add(BuildDialog());
        root.Subcommands.Add(BuildPopup());
        return root.Subcommands;
    }
    internal Command BuildAction()
    {
        var cmd = new Command("resolve-action", 
            "Resolve an action (page) route to its runtime contract: bound procedures, view/template, and model type tree.");
        var routeArg = new Argument<String>("route")
        {
            Description = $"Endpoint route: <path>/<action>, $prefix for a module (e.g. catalog/agent/index). {NoRecordId}",
        };
        cmd.Arguments.Add(routeArg);

        cmd.SetAction(r => JsonResult.Try(() => ResolveAction("_page", r.GetValue(routeArg)!)));
        return cmd;
    }
    internal Command BuildPopup()
    {
        var cmd = new Command("resolve-popup",
            "Resolve an action (popup) route to its runtime contract: bound procedures, view/template, and model type tree.");
        var routeArg = new Argument<String>("route")
        {
            Description = $"Endpoint route: <path>/<popup>, $prefix for a module (e.g. catalog/agent/balance). {NoRecordId}",
        };
        cmd.Arguments.Add(routeArg);

        cmd.SetAction(r => JsonResult.Try(() => ResolveAction("_popup", r.GetValue(routeArg)!)));
        return cmd;
    }

    internal Command BuildDialog()
    {
        var cmd = new Command("resolve-dialog",
            "Resolve an dialog (model) route to its runtime contract: bound procedures, view/template, and model type tree.");
        var routeArg = new Argument<String>("route")
        {
            Description = $"Endpoint route: <path>/<dialog>, $prefix for a module (e.g. catalog/agent/edit). {NoRecordId}",
        };
        cmd.Arguments.Add(routeArg);

        cmd.SetAction(r => JsonResult.Try(() => ResolveAction("_dialog", r.GetValue(routeArg)!)));
        return cmd;
    }

    private async Task<Object> ResolveAction(String prefix, String route)
    {
        // no host - no modules, and the load would answer 'neither model.json nor metadata.json'
        _ = _hostRoot.Host;
        // the id is the path's: a route may carry a query (a dialog under 'base' does not open without one)
        var element = route.Split('?')[0];
        CheckModuleFiles(element);
        var path = $"{prefix}/{element.RemoveHeadSlash()}/0{route[element.Length..]}";
        var dr = await _dataService.LoadAsync(path, p =>
        {
            p.Add("UserId", 99);
        });
        if (dr.View == null)
            throw new InvalidOperationException("Can't resolve action or dialog");    

        /* On '$meta' what is not a file is the platform's, and it is named by the platform's own
         * word: a procedure slot reads '$meta' (the SQL is generated), a screen slot reads '$meta'
         * where model.json names no file (generated at render; a2 meta materialize writes one).
         * One shape either way - a string where a name would be.
         */
        var meta = dr.View.IsMeta;
        return new ExpandoObject()
        {
            { "route", route },
            { "model", dr.View.CurrentModel },
            { "view", BuildResolvedPath(element, dr.View.GetRawView(false), "vxaml", meta) },
            { "template", BuildResolvedPath(element, dr.View.Template, "ts", meta) },
            { "sqlProcedures", meta ? MetaSqlProcedures(element) : BuildSqlProcedures(dr.View) },
            { "dataModel", dr.Model.BuildDataModelMeta() }
        };
    }

    /* The CLI keeps a module built into an assembly without files (Program.cs): the files are
     * there, inside the assembly, and the load would fall through to the metadata layer and
     * answer 'neither model.json nor metadata.json' - a lie.
     */
    private void CheckModuleFiles(String element)
    {
        var path = element.RemoveHeadSlash();
        if (!path.StartsWith('$'))
            return;
        var fx = path.IndexOf('/');
        var key = fx == -1 ? path[1..] : path[1..fx];
        if (_appOptions.Modules?.GetValueOrDefault(key)?.Path == ModuleInfo.NoFilesPath)
            throw new InvalidOperationException($"Module '${key}' is built into an assembly and the CLI does not read it: its addresses can be invoked and linked, its contract is not available here");
    }

    /* By the action's name, not by model.json's 'index' flag: on '$meta' nobody writes the flag,
     * the action is dispatched by name, and the metadata layer saves 'edit' and nothing else.
     */
    private static ExpandoObject MetaSqlProcedures(String route)
    {
        var action = route.TrimEnd('/').Split('/')[^1].ToLowerInvariant();
        return new ExpandoObject()
        {
            { "load", IModelBase.MetaModel },
            { "update", action == "edit" ? IModelBase.MetaModel : null }
        };
    }

    private static ExpandoObject BuildResolvedPath(String route, String? file, String ext, Boolean meta)
    {
        return new ExpandoObject()
        {
            { "route", route.NormalizePath() },
            { "file", !String.IsNullOrEmpty(file) ? $"{file}.{ext}" : meta ? IModelBase.MetaModel : null }
        };
    }
    private static ExpandoObject BuildSqlProcedures(IModelView view)
    {
        static String? canonical(String? name)
        {
            if (name == null)
                return null;
            var ix = name.IndexOf("].[");
            if (ix == -1)
                return name;
            return $"{name[1..ix]}{name[(ix + 1)..]}";
        }

        var res = new ExpandoObject() { 
            {"load",  canonical(view.LoadProcedure()) },
            {"update", view.IsIndex ? null : canonical(view.UpdateProcedure()) }
        };
        return res;
    }
}
