// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Globalization;
using System.Security.Claims;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

using A2v10.Data.Interfaces;
using A2v10.Infrastructure;
using A2v10.Platform.Web;
using A2v10.Web.Identity;

namespace A2v10.Metadata.Tests;

/* Which language a request is answered in. The application's is Globalization:Locale - the culture
 * the server runs in (AppLocale); a user's own choice is the Locale claim, and 'appconfig' in it is
 * no choice. An English application whose users were stored 'uk-UA' showed keys on every screen and
 * in every MCP title.
 */
public class UserLocaleTests
{
    sealed class NoPermissions : IPermissionBag
    {
        public Task LoadPermissionBagAsync(IDbContext dbContext, String? dataSource) => Task.CompletedTask;
        public Dictionary<String, PermissionFlag> DecodePermissions(String? permissions) => [];
    }

    static WebGlobalization Globalization(String? available) =>
        new(new ConfigurationBuilder()
            .AddInMemoryCollection(available == null ? [] : [new("Globalization:AvailableLocales", available)])
            .Build());

    // the request of a signed-in user, the culture of the server being the application's
    static String RequestLocale(String? claim, String appLocale = "en-US")
    {
        List<Claim> claims = [new(WellKnownClaims.NameIdentifier, "99")];
        if (claim != null)
            claims.Add(new(WellKnownClaims.Locale, claim));
        var context = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")) };
        var user = new CurrentUser(new HttpContextAccessor { HttpContext = context }, new EphemeralDataProtectionProvider(),
            Options.Create(new AppOptions()), new NoPermissions(), Globalization(null));

        var saved = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo(appLocale);
            user.Setup(context);
            return user.Locale.Locale;
        }
        finally
        {
            CultureInfo.CurrentUICulture = saved;
        }
    }

    [Fact]
    public void Appconfig_is_the_applications_language()
    {
        Assert.Equal("en-US", RequestLocale(UserLocales.AppConfig));
        Assert.Equal("uk-UA", RequestLocale(UserLocales.AppConfig, appLocale: "uk-UA"));
    }

    [Fact]
    public void A_choice_is_the_users_whatever_the_application()
    {
        Assert.Equal("uk-UA", RequestLocale("uk-UA", appLocale: "en-US"));
    }

    [Fact]
    public void No_claim_is_the_applications_language()
    {
        Assert.Equal("en-US", RequestLocale(null));
    }

    // bin/<Configuration>/<tfm> -> the repository root
    static String SqlScript(String name) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../..", "Platform/SqlScripts", name)));

    /* The marker is written three times - here, the column's default, CreateUser's - and a user the
     * database writes alone (the seeded admin, a user created with no locale) must read as no choice.
     */
    [Fact]
    public void The_marker_is_the_columns_default_and_the_created_users()
    {
        var structure = SqlScript("a2v10_struct_simple.sql");
        var security = SqlScript("a2v10_security_simple.sql");

        Assert.Contains($"[Locale] nvarchar(32) not null constraint DF_Users_Locale2 default(N'{UserLocales.AppConfig}')", structure);
        Assert.Contains($"add constraint DF_Users_Locale2 default(N'{UserLocales.AppConfig}') for [Locale]", structure);
        Assert.Contains($"set @Locale = isnull(@Locale, N'{UserLocales.AppConfig}');", security);
        Assert.DoesNotContain("default(N'uk-UA')", structure);
        Assert.DoesNotContain("N'uk-UA'", security);
    }

    // as written in AvailableLocales: the asked culture itself, else the first of its language
    [Theory]
    [InlineData("en-GB", "en-GB")]
    [InlineData("EN-gb", "en-GB")]
    [InlineData("en-US", "en-US")]
    [InlineData("en", "en-US")]
    [InlineData("en-AU", "en-US")]
    [InlineData("uk-UA", "uk-UA")]
    [InlineData("uk", "uk-UA")]
    [InlineData("de-DE", null)]
    [InlineData("d", null)]
    public void A_culture_is_found_by_its_name_then_by_its_language(String asked, String? found)
    {
        Assert.Equal(found, Globalization("en-US, en-GB, uk-UA").IsAvailable(asked));
    }

    // two cultures of one language were one dictionary key: the host did not start
    [Fact]
    public void Two_cultures_of_one_language_are_both_offered()
    {
        Assert.Equal(["en-US", "en-GB"], Globalization("en-US,en-GB").AvailableLocales);
    }

    [Fact]
    public void Nothing_configured_offers_nothing()
    {
        var globalization = Globalization(null);

        Assert.Empty(globalization.AvailableLocales);
        Assert.Null(globalization.IsAvailable("uk-UA"));
    }
}
