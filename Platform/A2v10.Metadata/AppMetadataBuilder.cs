// Copyright © 2025-2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Dynamic;
using System.Threading.Tasks;

using A2v10.Data.Interfaces;
using A2v10.Infrastructure;

namespace A2v10.Metadata;

/* Eight entry points, one shape each: get the builder, ask it. The factory decides what kind of
 * builder that is, and the builder decides whether it serves the question - so nothing here knows
 * the kinds of endpoint, and nothing here constructs a builder. Which is why the service provider
 * is gone from this class: it was only ever here to 'new' three of them.
 */
internal class AppMetadataBuilder(
    DatabaseMetadataProvider _metadataProvider,
    IModelBuilderFactory _modelBuilderFactory) : IAppRuntimeBuilder
{
    public bool IsAutoSupported => false;
    public Boolean IsMetaSupported => true;
    public Task<Boolean> UseGrantsAsync() => _metadataProvider.UseGrantsAsync();

    public String MetadataScripts(String minify)
    {
        return "";
        /*
        return $"""
            <script type="text/javascript" src="/scripts/meta/a2v10spreadsheet.{minify}js?v={_appVersion.AppVersion}"></script>
            """;
        */
    }
    public String MetadataStyles(String minify)
    {
        return "";
        /*
        return $"""
            <link rel="stylesheet" href="/css/meta/a2v10spreadsheet.{minify}css?v={_appVersion.AppVersion}">
            """;
        */
    }

    public async Task<IAppRuntimeResult> RenderAsync(IPlatformUrl platformUrl, IModelView view, bool isReload)
    {
        await _metadataProvider.CheckDeployAsync(view.DataSource);

        var iBuilder = await _modelBuilderFactory.BuildAsync(platformUrl, view);
        return await iBuilder.RenderAsync(view, isReload);
    }

    public async Task<ExpandoObject> SaveAsync(IPlatformUrl platformUrl, IModelView view, ExpandoObject data, ExpandoObject savePrms)
    {
        await _metadataProvider.CheckDeployAsync(view.DataSource);
        var iBuilder = await _modelBuilderFactory.BuildAsync(platformUrl, view);
        return await iBuilder.SaveModelAsync(data, savePrms);
    }

    public async Task DbRemoveAsync(IPlatformUrl platformUrl, IModelView view, String? propName, ExpandoObject execPrms)
    {
        // not only for symmetry: the referrers the remove checks are read from the deployed seed
        await _metadataProvider.CheckDeployAsync(view.DataSource);
        var iBuilder = await _modelBuilderFactory.BuildAsync(platformUrl, view);
        await iBuilder.DbRemoveAsync(propName, execPrms);
    }

    public async Task<IInvokeResult> InvokeAsync(IPlatformUrl platformUrl, String command, IModelCommand cmd, ExpandoObject? prms)
    {
        await _metadataProvider.CheckDeployAsync(cmd.DataSource);
        var iBuilder = await _modelBuilderFactory.BuildAsync(platformUrl, cmd);
        return await iBuilder.InvokeAsync(cmd, command, prms);
    }
    public Boolean ServesCommand(String command) => BaseModelBuilder.Serves(command);

    public Task<IDataModel> ExecuteCommandAsync(IModelCommand command, ExpandoObject parameters)
    {
        throw new NotSupportedException(
            "A model.json command of type 'auto' is not supported on a metadata endpoint: the layer has no procedures to run");
    }

    public async Task<IDataModel> ExpandAsync(IPlatformUrl platformUrl, IModelView view, ExpandoObject execPrms)
    {
        await _metadataProvider.CheckDeployAsync(view.DataSource);
        var iBuilder = await _modelBuilderFactory.BuildAsync(platformUrl, view);
        return await iBuilder.ExpandAsync(execPrms);
    }
    public async Task<ExpandoObject> LoadLazyAsync(IPlatformUrl platformUrl, IModelView view)
    {
        await _metadataProvider.CheckDeployAsync(view.DataSource);
        var iBuilder = await _modelBuilderFactory.BuildAsync(platformUrl, view);
        var dm = await  iBuilder.LoadLazyModelAsync();
        return dm.Root;
    }

    // the answer for the model.json the reader synthesizes - the endpoint's own; no source: that model.json has none
    public async Task<EndpointDescriptor?> DescribeAsync(String path)
    {
        if (!_metadataProvider.HasEndpoint(path))
            return null;
        var (schema, table) = DatabaseMetadataProvider.ParsePath(path);
        var endpoint = await _metadataProvider.GetEndpointAsync(null, schema, table);
        var editIsPage = endpoint is NormalEndpointMetadata data && data.Forms.ContainsKey(Constants.FormNames.Edit)
            ? data.EditIsPage : (Boolean?)null;
        return new EndpointDescriptor(endpoint.RequireBase, endpoint.Blobs, editIsPage);
    }
}
