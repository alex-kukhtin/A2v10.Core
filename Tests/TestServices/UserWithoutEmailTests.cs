// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Dynamic;
using System.Reflection;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using A2v10.Data.Interfaces;
using A2v10.Identity.UI;
using A2v10.Infrastructure;
using A2v10.Web.Identity;

namespace TestServices;

/* The platform's own registration and store, the database alone is a stub: what is under test is the
 * default identity options against a user the external sign-in created, with no Email.
 */
[TestClass]
[TestCategory("User without Email")]
public class UserWithoutEmailTests
{
	// one user in the "database"; public and not sealed: DispatchProxy derives from it
	public class Db : DispatchProxy
	{
		public String UserName { get; set; } = String.Empty;
		public List<(String Procedure, Object? Args)> Executed { get; } = [];

		protected override Object? Invoke(MethodInfo? method, Object?[]? args)
		{
			var procedure = args![1]!.ToString()!;
			if (method!.Name == nameof(IDbContext.LoadAsync))
				return Task.FromResult<AppUser<Int64>?>(procedure.Contains("FindUserById") || procedure.Contains("FindUserByName")
					? new AppUser<Int64>() { Id = 1, UserName = UserName, EmailConfirmed = true, SecurityStamp = "stamp" }
					: null);
			Executed.Add((procedure, args[2]));
			return method.ReturnType == typeof(Task) ? Task.CompletedTask
				: throw new NotSupportedException(method.Name);
		}
	}

	private sealed class SignIn(UserManager<AppUser<Int64>> manager, IHttpContextAccessor accessor,
		IUserClaimsPrincipalFactory<AppUser<Int64>> factory, IOptions<IdentityOptions> options,
		ILogger<SignInManager<AppUser<Int64>>> logger, IAuthenticationSchemeProvider schemes,
		IUserConfirmation<AppUser<Int64>> confirmation)
		: SignInManager<AppUser<Int64>>(manager, accessor, factory, options, logger, schemes, confirmation)
	{
		public override Task RefreshSignInAsync(AppUser<Int64> user) => Task.CompletedTask;
	}

	private static (IServiceProvider Services, Db Db) Host(String userName)
	{
		var context = DispatchProxy.Create<IDbContext, Db>();
		var db = (Db)(Object)context;
		db.UserName = userName;

		var services = new ServiceCollection();
		services.AddLogging();
		services.AddHttpContextAccessor();
		services.AddDataProtection();
		services.AddAuthentication();
		services.AddOptions<AppUserStoreOptions<Int64>>();
		services.AddPlatformIdentityCore<Int64>();
		services.AddControllers().AddDefaultIdentityUI();
		services.AddScoped<SignInManager<AppUser<Int64>>, SignIn>();
		services.AddSingleton(context);
		services.AddSingleton<ICurrentUser>(new TestUser([]));
		return (services.BuildServiceProvider().CreateScope().ServiceProvider, db);
	}

	[TestMethod]
	[DataRow("user@example.com")]
	[DataRow("admin")]
	public async Task The_theme_is_written(String userName)
	{
		var (services, db) = Host(userName);

		await services.GetRequiredService<IAppUserProfile>().SetPersonalAsync(null, null, UserTheme.Dark);

		var (procedure, args) = db.Executed.Single();
		StringAssert.Contains(procedure, "User.UpdateParts");
		Assert.AreEqual(UserTheme.Dark, ((ExpandoObject)args!).Get<String>("Theme"));
	}

	[TestMethod]
	public async Task The_locale_handler_writes_through_the_profile()
	{
		var (services, db) = Host("user@example.com");

		await new SetLocaleHandler(services).InvokeAsync(new ExpandoObject() { { "Locale", "uk-UA" } });

		Assert.AreEqual("uk-UA", ((ExpandoObject)db.Executed.Single().Args!).Get<String>("Locale"));
	}

	// the option checked it before; a login that is no address could not sign in on the login page
	[TestMethod]
	public async Task An_admin_cannot_create_a_login_that_is_no_address()
	{
		var (services, db) = Host("other@example.com");
		var user = new ExpandoObject() { { "UserName", "ivan" }, { "Password", "123456" } };

		var ex = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
			new CreateUserHandler(services).InvokeAsync(new ExpandoObject() { { "User", user } }));

		StringAssert.Contains(ex.Message, "ivan");
		Assert.IsEmpty(db.Executed);
	}
}
