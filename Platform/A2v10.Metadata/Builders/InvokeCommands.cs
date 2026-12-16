// Copyright © 2025 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Dynamic;
using System.Threading.Tasks;

using A2v10.Infrastructure;

namespace A2v10.Metadata;

internal partial class BaseModelBuilder
{
    /* What the layer runs by name, as data: the dispatch reads it, and so does the check that refuses a
     * command of one of these names written in model.json (IAppRuntimeBuilder.ServesCommand) - one list.
     */
    private static readonly Dictionary<String, Func<BaseModelBuilder, ExpandoObject?, Task<IInvokeResult>>> _commands =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["apply"] = (b, prms) => b.PostAsync(prms),
            ["post"] = (b, prms) => b.PostAsync(prms),
            ["unapply"] = (b, prms) => b.UnPostAsync(prms),
            ["unpost"] = (b, prms) => b.UnPostAsync(prms),
            ["fill"] = (b, prms) => b.FillAsync(prms),
            ["fetch"] = (b, prms) => b._sqlBuilder.FetchAsync(prms),
            ["lookup"] = (b, prms) => b._sqlBuilder.LookupAsync(prms),
            ["fetchfolder"] = (b, prms) => b._sqlBuilder.FetchFolderAsync(prms),
            ["deletefolder"] = (b, prms) => b._sqlBuilder.DeleteFolderAsync(prms)
        };

    private const String UniqueSuffix = ".unique";

    internal static Boolean Serves(String command) =>
        _commands.ContainsKey(command) || command.EndsWith(UniqueSuffix, StringComparison.OrdinalIgnoreCase);

    public Task<IInvokeResult> InvokeAsync(IModelCommand cmd, String command, ExpandoObject? prms)
    {
        if (_commands.TryGetValue(command, out var run))
            return run(this, prms);
        if (command.EndsWith(UniqueSuffix, StringComparison.OrdinalIgnoreCase))
            return _sqlBuilder.CheckUniqueAsync(prms, command.Split('.')[0]);
        throw IModelBuilder.NotHere(command, Path);
    }

    // a document posts; anything else is refused as every builder refuses what it does not serve
    private Task<IInvokeResult> PostAsync(ExpandoObject? prms)
    {
        if (!Table.IsDocument)
            throw IModelBuilder.NotHere("post", Path);
        return _sqlBuilder.PostDocumentAsync(prms);
    }

    private Task<IInvokeResult> FillAsync(ExpandoObject? prms)
    {
        if (!Table.IsDocument)
            throw IModelBuilder.NotHere("fill", Path);
        return _sqlBuilder.FillDocumentAsync(prms);
    }

    private Task<IInvokeResult> UnPostAsync(ExpandoObject? prms)
    {
        if (!Table.IsDocument)
            throw IModelBuilder.NotHere("unpost", Path);
        return _sqlBuilder.UnPostDocumentAsync(prms);
    }
}
