// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq;
using System.Threading.Tasks;

using A2v10.Infrastructure;
using A2v10.Xaml;
using A2v10.Xaml.DynamicRendrer;

namespace A2v10.Metadata;

/* The second dispatch on the endpoint's type, beside ModelBuilderFactory's: that one knows what an
 * endpoint serves, this one how its page is drawn. A type with no arm here is refused by name.
 */
internal class XamlPageRenderer(IServiceProvider _serviceProvider, DatabaseMetadataProvider _metadataProvider) : IPageRenderer
{
    public async Task<String> RenderPageAsync(PageRequest request)
    {
        UIElement page = request.Endpoint switch
        {
            NormalEndpointMetadata endpoint => EndpointPage(endpoint, request),
            ReportEndpointMetadata report => ReportPage.Create(report, request.PlatformUrl.Query ?? []).CreatePage(),
            TagEndpointMetadata => new XamlTagsBuilder().RenderSettingsDialog(),
            AttachmentEndpointMetadata => new XamlAttachmentsBuilder().RenderIndexDialog(),
            OperationEndpointMetadata => new XamlOperationsBuilder().RenderBrowseDialog(),
            UserEndpointMetadata => new XamlOperationsBuilder().RenderUsersDialog(),
            UserAdminEndpointMetadata users => await UsersPageAsync(users, request),
            ProfilePageEndpointMetadata => await ProfilePageAsync(request),
            var other => throw new NotSupportedException($"{other.Path}: no page for {other.GetType().Name}")
        };

        if (page is ISupportPlatformUrl supportPlatformUrl)
            supportPlatformUrl.SetPlatformUrl(request.PlatformUrl);

        var rri = new DynamicRenderPageInfo()
        {
            RootId = $"el{Guid.NewGuid()}",
            Page = page,
            ModelView = request.View,
            PlatformUrl = request.PlatformUrl,
            Model = request.Model,
            Template = request.Template
        };
        return await new DynamicRenderer(_serviceProvider).RenderPage(rri);
    }

    // written as the runtime would draw it, so the first diff after an edit reads
    public String ViewText(NormalEndpointMetadata endpoint, String action) =>
        XamlTextBulder.GetXaml(new XamlBuilder(endpoint, endpoint.PlatformUrl(action)).CreateXamlContainer(action));

    /* The BAKED FORMS, written as text: a shape nothing renders (a set, a numbering) has none. A
     * report's page with no picks - the first open. Written as text too, although nothing serves a
     * report page as text: the keys of the page are read from it (LocalizationValidator).
     *
     * And the transactions dialog of a document that posts: no form, drawn from 'post' on the
     * same condition as its button (CommandXaml) - left out, its tabs were in no text and their
     * keys were never read.
     */
    public IReadOnlyList<String> PageTexts(EndpointMetadata endpoint) => endpoint switch
    {
        NormalEndpointMetadata normal => [.. normal.Forms.Keys.Select(action => ViewText(normal, action)),
            .. normal.Declaration.Posts().Any() ? [ViewText(normal, Constants.Trans.Action)] : Array.Empty<String>()],
        ReportEndpointMetadata report => [XamlTextBulder.GetXaml(ReportPage.Create(report, new ExpandoObject()).CreatePage())],
        _ => throw new NotSupportedException($"{endpoint.Path}: no pages to build for {endpoint.GetType().Name}")
    };

    // the slots are the profile's card editors, bound under its model as the load sends them (SqlBuilderProfile)
    async Task<UIElement> ProfilePageAsync(PageRequest request)
    {
        var profile = await _metadataProvider.ProfileEndpointAsync(request.DataSource);
        var slots = profile == null ? [] : new XamlBuilder(profile, request.PlatformUrl).SlotEditors();
        return new XamlProfileBuilder(_serviceProvider).Page(slots);
    }

    // the action is checked by the builder before the load; the card has a tab per dimension of app.json 'boundary'
    async Task<UIElement> UsersPageAsync(UserAdminEndpointMetadata endpoint, PageRequest request)
    {
        var xaml = new XamlUsersBuilder(endpoint.Path);
        return request.PlatformUrl.Action.ToLowerInvariant() switch
        {
            UserAdminEndpointMetadata.IndexAction => xaml.IndexPage(),
            UserAdminEndpointMetadata.EditAction => xaml.EditDialog(await _metadataProvider.BoundaryAsync(request.DataSource)),
            UserAdminEndpointMetadata.CreateAction => xaml.CreateDialog(),
            _ => xaml.PasswordDialog()
        };
    }

    UIElement EndpointPage(NormalEndpointMetadata endpoint, PageRequest request)
    {
        // written in model.json, the file; absent, generated - see CLAUDE.md, "Two files in one folder"
        var rawView = request.View.GetRawView(false);
        if (!String.IsNullOrEmpty(rawView))
            return new CodeLoader(_serviceProvider).LoadPage(request.View, rawView);

        var action = request.PlatformUrl.Action.ToLowerInvariant();
        /* The print page is not cached: it depends on '?Form=', which the cache key does not
         * carry - keyed by action, the first blank opened answered for every other.
         */
        if (action == Constants.Print.Action)
            return new XamlBuilder(endpoint, request.PlatformUrl).CreateXamlContainer(action);
        return _metadataProvider.GetOrAddArtifact(request.DataSource, endpoint, action, () =>
        {
            /* Initialized before it is shared: every request renders this one object, and a form
             * other threads could see half-initialized would be initialized by all of them at once.
             */
            var form = new XamlBuilder(endpoint, request.PlatformUrl).CreateXamlContainer(action);
            form.InitComplete();
            return form;
        });
    }
}
