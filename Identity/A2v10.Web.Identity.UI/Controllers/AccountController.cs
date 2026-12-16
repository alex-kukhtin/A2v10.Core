// Copyright © 2015-2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using System.Linq;
using System.Dynamic;
using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;

using A2v10.Data.Interfaces;
using A2v10.Infrastructure;
using A2v10.Web.Identity;
using System.IO;

namespace A2v10.Identity.UI;

//TODO: remove LOCAL REDIRECT from REGISTER & INVITE POST actions
// like InitPassword 


[Route("account/[action]")]
[ApiExplorerSettings(IgnoreApi = true)]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
[AllowAnonymous]
public class AccountController(
	SignInManager<AppUser<Int64>> _signInManager, 
	UserManager<AppUser<Int64>> _userManager,
    IAntiforgery _antiforgery, IDbContext _dbContext,
    IApplicationTheme _appTheme, IAppMailService _mailService, ILocalizer _localizer,
    IConfiguration _configuration, IAppTenantManager _appTenantManager, 
	ILogger<AccountController> _logger, UrlEncoder _urlEncoder,
    IDataProtectionProvider protectionProvider,
	ICurrentUser _currentUser,
	IAppCodeProvider _appCodeProvider,
    IOptions<AppUserStoreOptions<Int64>> userStoreOptions,
	IOptions<AppOptions> appOptions,
	IOAuthConsent? _oauthConsent = null /* registered by the MCP package; without it there is no consent screen */) : Controller
{
    private readonly IDataProtector _protector = protectionProvider.CreateProtector("Login");
	private readonly AppUserStoreOptions<Int64> _userStoreOptions = userStoreOptions.Value;
	private readonly AppOptions _appOptions = appOptions.Value;

    private Boolean IsMultiTenant => _userStoreOptions.MultiTenant ?? false;
	private String? CatalogDataSource => _userStoreOptions.DataSource;
	private String? SecuritySchema => _userStoreOptions.SecuritySchema;


    void RemoveAllCookies()
	{
		foreach (var key in Request.Cookies.Keys)
			Response.Cookies.Delete(key);
	}
	void RemoveAntiforgeryCookie()
	{
		foreach (var key in Request.Cookies.Keys.Where(x => x.Contains("Antiforgery") || x.Contains("UserLocale")))
			Response.Cookies.Delete(key);
	}

	void RemoveNonAntiforgeryCookies()
	{
		foreach (var key in Request.Cookies.Keys.Where(x => !x.Contains("Antiforgery") && !x.Contains("UserLocale")))
			Response.Cookies.Delete(key);
	}

	Task UpdateUserLoginAsync(Int64 userId)
	{
		var prms = new ExpandoObject()
		{
			{ "Id", userId },
			{ "LastLoginHost", Request.Host.Host }
		};
		return _dbContext.ExecuteExpandoAsync(CatalogDataSource, $"[{SecuritySchema}].[UpdateUserLogin]", prms);
	}

	private async Task<IActionResult?> SingleExternalAuthenticationSchemesAsync(String[]? splitted)
	{
		if (splitted == null)
			return null;
        var availableSchemes = await _signInManager.GetExternalAuthenticationSchemesAsync();
        foreach (var scheme in splitted.Where(s => s != "Local"))
		{
			if (!availableSchemes.Any(s => s.Name == scheme))
				throw new InvalidOperationException($"External Authentication Scheme '{scheme}' not found");
		}
		if (splitted.Length == 1)
		{
			var scheme = splitted[0];
			if (availableSchemes.Any(s => s.Name == scheme))
			{
                var redirectUrl = Url.ActionLink("loginexternal");
                var loginInfo = _signInManager.ConfigureExternalAuthenticationProperties(scheme, redirectUrl);
                return new ChallengeResult(scheme, loginInfo);
            }
        }
		return null;
    }

	async Task<AppTitleModel?> LoadTitleAsync()
	{
        using var stream = _appCodeProvider.FileStreamRO("menu.json", true);
        if (stream == null)
	        return await _dbContext.LoadAsync<AppTitleModel>(CatalogDataSource, "a2sys.[AppTitle.Load]");

        using var sr = new StreamReader(stream);
        var txt = await sr.ReadToEndAsync();
        txt = _localizer.Localize(null, txt, false);
        if (txt == null)
            return null;
		var rdr = new Utf8JsonReader(Encoding.UTF8.GetBytes(txt));
		while (rdr.Read())
		{
            if (rdr.TokenType == JsonTokenType.PropertyName
                && rdr.GetString() == "appTitle"
                && rdr.Read()
                && rdr.TokenType == JsonTokenType.String)
            {
                return new AppTitleModel() { AppTitle = rdr.GetString() };
            }
        }
		return new AppTitleModel();
	}

	[HttpPost]
	public async Task<IActionResult> DarkMode([FromQuery] String theme)
	{
		var isAuth = User?.Identity?.IsAuthenticated;
		if (!isAuth.HasValue || !isAuth.Value)
			throw new InvalidOperationException("Invalid Request");
		var appUser = await _userManager.FindByIdAsync(User!.Identity.GetUserId<Int64>().ToString()) ??
			throw new InvalidOperationException("User not found");
		appUser.Theme = theme; // Dark/Light/Auto	
        appUser.Flags = UpdateFlags.Theme;
		await _userManager.UpdateAsync(appUser);
        await _signInManager.RefreshSignInAsync(appUser);
        return Ok();
    }

    [HttpGet]
	public async Task<IActionResult> OpenIdLogin(String provider)
	{
		var availableSchemes = await _signInManager.GetExternalAuthenticationSchemesAsync();
		var scheme = availableSchemes.FirstOrDefault(x => x.Name == provider) 
			?? throw new InvalidOperationException($"Provider {provider} not found");
		var redirectUrl = Url.ActionLink("loginexternal");
		var loginInfo = _signInManager.ConfigureExternalAuthenticationProperties(scheme.Name, redirectUrl);
		return new ChallengeResult(scheme.Name, loginInfo);
	}

	[HttpGet]
	public async Task<IActionResult> Login(String returnUrl)
	{
		_logger.LogInformation("Login");

		RemoveNonAntiforgeryCookies();

		var providers = _configuration.GetValue<String>("Identity:Providers")?.Split(',');

		var external = await SingleExternalAuthenticationSchemesAsync(providers);
		if (external != null)
			return external;

        var m = new LoginViewModel()
		{
			Title = await LoadTitleAsync(),
			Theme = _appTheme.MakeTheme(),
			RequestToken = _antiforgery.GetAndStoreTokens(HttpContext).RequestToken,
			LoginProviders = providers != null ? String.Join(',', providers) : "Local",
			ReturnUrl = returnUrl
		};
        return View(_appOptions.Framework.ViewName("Login"), m);
	}

	/*
			* CHANGE PHONE NUMBER
		var user = await _userManager.FindByNameAsync(model.Login);
		user.PhoneNumber = "PHONENUMBER";
        var token = await _userManager.GenerateChangePhoneNumberTokenAsync(user, "PHONENUMBER");
		var verified = await _userManager.VerifyChangePhoneNumberTokenAsync(user, token, "PHONENUMBER");
		await _userManager.ChangePhoneNumberAsync(user, "PHONENUMBER", token);
		//
		/* refresh claims!
		var user = await _userManager.FindByNameAsync(model.Login);
		await _userManager.AddClaimAsync(user, new System.Security.Claims.Claim("Organization", "234563"));
		// sign in again!
		await _signInManager.SignInAsync(user);
			* LICENSE MANAGER
			* _licenseManager.LoadModules()	
	 */

	[HttpPost]
	public async Task<IActionResult> Login([FromForm] LoginViewModel model)
	{
		try
		{
			var isValid = await _antiforgery.IsRequestValidAsync(HttpContext);

			if (!isValid)
				return new JsonResult(JsonResponse.Error("AntiForgery"));

			if (model.Login == null || model.Password == null)
				return new JsonResult(JsonResponse.Error("Failed"));

			var user = await _userManager.FindByNameAsync(model.Login);
			if (user == null || user.IsEmpty)
				return new JsonResult(JsonResponse.Error("Failed"));
			if (!user.EmailConfirmed)
				return new JsonResult(JsonResponse.Error("EmailNotConfirmed"));

			/* The first password is set before the user is in: PasswordSignInAsync issues the cookie,
			 * and with it the change page was a suggestion - '/' opened on the old password.
			 */
			if (user.SetPassword)
			{
				var check = await _signInManager.CheckPasswordSignInAsync(user, model.Password, lockoutOnFailure: true);
				if (!check.Succeeded)
					return new JsonResult(JsonResponse.Error(check.ToString()));
				var changePasswordToken = await _userManager.GeneratePasswordResetTokenAsync(user);
				var token = GetInitPasswordToken(user, changePasswordToken, model.ReturnUrl);
				return new JsonResult(JsonResponse.Redirect($"/account/initpassword?token={token}"));
			}

			var result = await _signInManager.PasswordSignInAsync(model.Login, model.Password, model.IsPersistent, lockoutOnFailure: true);
			if (result.Succeeded)
			{
				await UpdateUserLoginAsync(user.Id);
				RemoveAntiforgeryCookie();
				return new JsonResult(JsonResponse.Redirect(ReturnUrls.LocalOrRoot(Url, model.ReturnUrl)));
			}
			else if (result.RequiresTwoFactor)
			{
				return new JsonResult(JsonResponse.Redirect($"/account/twofactor?login={_urlEncoder.Encode(model.Login ?? String.Empty)}&returnUrl={_urlEncoder.Encode(model.ReturnUrl ?? "/")}"));
			}
			else
			{
				return new JsonResult(JsonResponse.Error(result.ToString()));
			}
		} 
		catch (Exception ex) 
		{
            return new JsonResult(JsonResponse.Error(ex));
        }
    }


	[HttpGet]
	[Registration]
	public async Task<IActionResult> Register()
	{
		RemoveNonAntiforgeryCookies();
		var m = new RegisterViewModel()
		{
			Title = await LoadTitleAsync(),
			Theme = _appTheme.MakeTheme(),
			RequestToken = _antiforgery.GetAndStoreTokens(HttpContext).RequestToken
		};
		return View(_appOptions.Framework.ViewName("Register"), m);
	}

	async Task SendConfirmCode(AppUser<Int64> user)
	{
		if (user.UserName == null)
			throw new InvalidOperationException();

		String emailConfirmCode = await _userManager.GenerateTwoFactorTokenAsync(user, TokenOptions.DefaultEmailProvider);
		String emailConfirmLink = await _userManager.GenerateEmailConfirmationTokenAsync(user);

		var token = _protector.Protect($"{user.Id}\t{emailConfirmLink}");

		var callbackUrl = Url.ActionLink("confirmemail", "account", new { token });

		String subject = _localizer.Localize("@[ConfirmEMail]") ??
			throw new InvalidOperationException("ConfirmEMail body not found");
		String body = _localizer.Localize("@[ConfirmEMailBody]") ??
			throw new InvalidOperationException("ConfirmEMailBody body not found");
		body = body.Replace("{0}", emailConfirmCode)
			.Replace("{1}", callbackUrl);

		await _mailService.SendAsync(user.UserName, subject, body);
	}

	[HttpPost]
	[Registration]
	public async Task<IActionResult> Register([FromForm] RegisterViewModel model)
	{
		try
		{
			var isValid = await _antiforgery.IsRequestValidAsync(HttpContext);
			if (!isValid)
				return new JsonResult(JsonResponse.Error("AntiForgery"));

			if (model.Password == null || model.Login == null)
				return new JsonResult(JsonResponse.Error("Failed"));
			var user = new AppUser<Int64>()
			{
				UserName = model.Login,
				PersonName = model.PersonName,
				Email = model.Login,
				PhoneNumber = model.Phone,
                Locale = _currentUser.Locale.Locale,
            };

			if (IsMultiTenant)
				user.Tenant = -1; // tenant will be created

			var result = await _userManager.CreateAsync(user, model.Password);
			if (result.Succeeded)
			{
				RemoveAntiforgeryCookie();
				await SendConfirmCode(user);
				var tok = _protector.Protect(user.UserName);
				return LocalRedirect($"/account/confirmcode?token={tok}");
				/*
				var token = await _userManager.GenerateTwoFactorTokenAsync(user, TokenOptions.DefaultPhoneProvider);
				var user2 = await _userManager.FindByNameAsync(user.UserName)
					?? throw new InvalidOperationException("Internal error");
				var verified = await _userManager.VerifyTwoFactorTokenAsync(user2, TokenOptions.DefaultPhoneProvider, token);
				await _userStore.SetPhoneNumberConfirmedAsync(user, true, new CancellationToken());
				*/
			}
			else
			{
				// "DuplicateUserName", "DuplicateEmail", 
				if (result.Errors.Any(e => e.Code == "DuplicateUserName"))
					return new JsonResult(JsonResponse.Error("DuplicateUserName"));
				return new JsonResult(JsonResponse.Error(String.Join(", ", result.Errors.Select(x => x.Description))));
			}
		}
		catch (Exception tex)
		{
			return new JsonResult(JsonResponse.Error(tex));
		}
	}

	[HttpGet]
	public async Task<IActionResult> ForgotPassword()
	{
		RemoveNonAntiforgeryCookies();
		var m = new SimpleIdentityViewModel()
		{
			Title = await LoadTitleAsync(),
			Theme = _appTheme.MakeTheme(),
			RequestToken = _antiforgery.GetAndStoreTokens(HttpContext).RequestToken
		};
		return View(_appOptions.Framework.ViewName("ForgotPassword"), m);
	}

	/* One letter per account a minute: the flood stops, the user has the first code anyway. In the
	 * process, not the database: the aim is to stop a flood, not to count - per instance on a scale-out,
	 * cleared by a restart. Swept on every request, so only the last minute is held.
	 */
	static readonly TimeSpan ResetMailInterval = TimeSpan.FromMinutes(1);
	static readonly ConcurrentDictionary<Int64, DateTime> _resetMailSent = new();

	static Boolean ResetMailAllowed(Int64 userId)
	{
		var now = DateTime.UtcNow;
		// by the pair: an entry written again since it was read is not removed
		foreach (var entry in _resetMailSent)
			if (now - entry.Value >= ResetMailInterval)
				_resetMailSent.TryRemove(entry);
		return _resetMailSent.TryAdd(userId, now);
	}

    [HttpPost]
    public async Task<IActionResult> ForgotPassword([FromForm] ForgotPasswordViewModel model)
    {
        try
        {
            var isValid = await _antiforgery.IsRequestValidAsync(HttpContext);
            if (!isValid)
                return new JsonResult(JsonResponse.Error("AntiForgery"));

            if (model.Login == null)
                return new JsonResult(JsonResponse.Error("Failed"));
            var user = await _userManager.FindByNameAsync(model.Login);

            if (user == null || !user.EmailConfirmed || user.UserName == null)
                return new JsonResult(JsonResponse.Ok("Success"));

			if (!user.ChangePasswordEnabled)
                return new JsonResult(JsonResponse.Error("NotAllowed"));

			// the same Success: an answer of its own would tell, by two requests, that the account exists
			if (!ResetMailAllowed(user.Id))
				return new JsonResult(JsonResponse.Ok("Success"));

            String code = await _userManager.GenerateTwoFactorTokenAsync(user, TokenOptions.DefaultEmailProvider);

            String subject = _localizer.Localize(null, "@[ResetPassword]") ??
	            throw new InvalidOperationException("ConfirmEMail body not found");

			String body = _localizer.Localize(null, "@[ResetPasswordBody]") ??
                throw new InvalidOperationException("ResetPasswordBody body not found");
                body = body.Replace("{0}", code);

            await _mailService.SendAsync(user.UserName, subject, body);
			_logger.LogInformation("A letter has been sent to {user}", user.UserName);

			return new JsonResult(JsonResponse.Ok("Success"));
        }
        catch (Exception tex)
        {
            return new JsonResult(JsonResponse.Error(tex));
        }
    }

    [HttpPost]
    public async Task<IActionResult> CheckForgotPasswordCode(ForgotPasswordCodeViewModel model)
    {
        var isValid = await _antiforgery.IsRequestValidAsync(HttpContext);
        if (!isValid)
            return new JsonResult(JsonResponse.Error("AntiForgery"));
        if (model.Login == null)
            return new JsonResult(JsonResponse.Error("Failed"));
        var user = await _userManager.FindByNameAsync(model.Login);
        if (user == null)
            return new JsonResult(JsonResponse.Error("Failed"));
        var result = await EmailCodes.VerifyAsync(_userManager, user, model.Code);
        if (result)
            return new JsonResult(JsonResponse.Ok());
        else
            return new JsonResult(JsonResponse.Error("InvalidCode"));
    }

	[HttpPost]
	public async Task<IActionResult> ResetPassword(ForgotPasswordChangeViewModel model)
	{
		try
		{
            var isValid = await _antiforgery.IsRequestValidAsync(HttpContext);
            if (!isValid)
                return new JsonResult(JsonResponse.Error("AntiForgery"));
            if (model.Login == null)
                return new JsonResult(JsonResponse.Error("Failed"));
            var user = await _userManager.FindByNameAsync(model.Login);
            if (user == null)
                return new JsonResult(JsonResponse.Error("Failed"));
            var result = await EmailCodes.VerifyAsync(_userManager, user, model.Code);
            if (!result)
                return new JsonResult(JsonResponse.Error("Failed"));
			var changePasswordToken = await _userManager.GeneratePasswordResetTokenAsync(user);
			var identityResult = await _userManager.ResetPasswordAsync(user, changePasswordToken, model.Password);
			if (identityResult.Succeeded)
				return new JsonResult(JsonResponse.Redirect("/account/login"));
            return new JsonResult(JsonResponse.Error(String.Join(", ", identityResult.Errors.Select(x => x.Description))));
        }
        catch (Exception ex)
		{
            return new JsonResult(JsonResponse.Error(ex));
        }
    }

    [HttpGet]
    public async Task<IActionResult> Invite(String token, String user)
    {
		var appuser = await _userManager.FindByNameAsync(user);
		if (appuser == null || appuser.IsEmpty)
			return NotFound();
		if (token == null)
            return NotFound();
        var verified = await _userManager.VerifyUserTokenAsync(appuser, _userManager.Options.Tokens.EmailConfirmationTokenProvider, UserManager<AppUser<Int64>>.ConfirmEmailTokenPurpose, token);
		if (!verified)
            return NotFound();
        var m = new InviteViewModel()
		{
			Login = user,
			Title = await LoadTitleAsync(),
			Theme = _appTheme.MakeTheme(),
			Token = token,
            RequestToken = _antiforgery.GetAndStoreTokens(HttpContext).RequestToken
        };
        return View(_appOptions.Framework.ViewName("Invite"), m);
    }

    [HttpPost]
    public async Task<IActionResult> Invite([FromForm] InviteViewModel model)
    {
        try
        {
            var isValid = await _antiforgery.IsRequestValidAsync(HttpContext);
            if (!isValid)
                return new JsonResult(JsonResponse.Error("AntiForgery"));

            if (model.Password == null || model.Login == null || model.Token == null)
                return new JsonResult(JsonResponse.Error("Failed"));

            var user = await _userManager.FindByNameAsync(model.Login);
			if (user == null || user.IsEmpty)
                return new JsonResult(JsonResponse.Error("Failed"));

            var confirmResult = await _userManager.ConfirmEmailAsync(user, model.Token);
            if (!confirmResult.Succeeded)
                return new JsonResult(JsonResponse.Error(String.Join(", ", confirmResult.Errors.Select(x => x.Description))));

            var changePasswordToken = await _userManager.GeneratePasswordResetTokenAsync(user);
            var resetPasswordResult = await _userManager.ResetPasswordAsync(user, changePasswordToken, model.Password);
            if (!resetPasswordResult.Succeeded)
                return new JsonResult(JsonResponse.Error(String.Join(", ", resetPasswordResult.Errors.Select(x => x.Description))));

            user.PersonName = model.PersonName;
            user.PhoneNumber = model.Phone;
            user.Flags = UpdateFlags.PersonName | UpdateFlags.PhoneNumber;

            var updateResult = await _userManager.UpdateAsync(user);
            if (!updateResult.Succeeded)
                return new JsonResult(JsonResponse.Error(String.Join(", ", updateResult.Errors.Select(x => x.Description))));

            await _signInManager.SignInAsync(user, isPersistent: true);
            RemoveAntiforgeryCookie();

			await UpdateUserLoginAsync(user.Id);

			return LocalRedirect("/");
        }
        catch (Exception tex)
        {
            return new JsonResult(JsonResponse.Error(tex));
        }
    }

    private async Task DoLogout()
	{
		await _signInManager.SignOutAsync();
		RemoveAllCookies();
	}

	[HttpGet]
	[HttpPost]
	public async Task<IActionResult> Logout()
	{
		await DoLogout();
		return LocalRedirect("/");
	}

	[HttpGet]
	[HttpPost]
	public Task<IActionResult> Logoff()
	{
		return Logout();
	}


	[HttpPost]
	public async Task<IActionResult> Logout2()
	{
		await DoLogout();
		var providers = _configuration.GetValue<String>("Identity:Providers")?.Split(',');
		if (providers != null && providers.Length == 1 && providers[0] != "Local")
			return Content("{\"showLogOut\":true}", MimeTypes.Application.Json);
		return Content("{}", MimeTypes.Application.Json);
	}

	[HttpGet]
	[AllowAnonymous]
	public async Task<IActionResult> LoggedOut()
	{
		var vm = new SimpleIdentityViewModel()
		{
			Title = await LoadTitleAsync(),
			Theme = _appTheme.MakeTheme()
		};
		return View(vm);
	}

	[Authorize]
    [AllowAnonymous]
    [HttpPost]
	public async Task<IActionResult> ChangePassword([FromForm] ChangePasswordViewModel model)
	{
		try
		{
			if (User.Identity == null || User.Identity.Name == null)
				throw new InvalidOperationException("User not found");

			if (model.OldPassword == null || model.NewPassword == null)
				throw new InvalidOperationException("Invalid model");

			//if (User.Identity.IsUserOpenId())
			//throw new SecurityException("Invalid User type (openId?)");

			var user = await _userManager.FindByNameAsync(User.Identity.Name)
				?? throw new InvalidOperationException("User not found");

			if (!user.ChangePasswordEnabled)
				throw new InvalidOperationException("ChangePasswordNotAllowed");

			var ir = await _userManager.ChangePasswordAsync(user, model.OldPassword, model.NewPassword);
			if (ir.Succeeded)
				return new JsonResult(JsonResponse.Ok(String.Empty));
			else
				return new JsonResult(JsonResponse.Error(String.Join(", ", ir.Errors.Select(e => e.Code))));
		}
		catch (Exception ex)
		{
			return new JsonResult(JsonResponse.Error(ex));
		}
	}

	[HttpGet]
	public async Task<IActionResult> License()
	{
		var m = new SimpleIdentityViewModel()
		{
			Title = await LoadTitleAsync(),
			Theme = _appTheme.MakeTheme()
		};
		return View(m);
	}

	[HttpGet]
	[Registration]
	public async Task<IActionResult> ConfirmCode([FromQuery] String? Token)
	{
		if (Token == null)
			return LocalRedirect("/account/login");
		var email = _protector.Unprotect(Token);
		var m = new ConfirmCodeViewModel()
		{
			Email = email,
			Token = Token,
			Title = await LoadTitleAsync(),
			Theme = _appTheme.MakeTheme(),
			RequestToken = _antiforgery.GetAndStoreTokens(HttpContext).RequestToken
		};
		return View(_appOptions.Framework.ViewName("ConfirmCode"), m);
	}

	[HttpPost]
	[Registration]
	public async Task<IActionResult> ConfirmCode([FromForm] ConfirmCodeViewModel model)
	{
		try
		{
			var isValid = await _antiforgery.IsRequestValidAsync(HttpContext);

			if (!isValid)
				return new JsonResult(JsonResponse.Error("AntiForgery"));
			if (String.IsNullOrEmpty(model.Token))
				return new JsonResult(JsonResponse.Error("Failed"));

			var userName = _protector.Unprotect(model.Token);
			if (userName != model.Email)
				return new JsonResult(JsonResponse.Error("Failed"));
			var user = await _userManager.FindByNameAsync(userName);

			if (user == null)
				return new JsonResult(JsonResponse.Error("Failed"));

			if (user.EmailConfirmed)
				return new JsonResult(JsonResponse.Error("AlreadyConfirmed"));

			var verified = await EmailCodes.VerifyAsync(_userManager, user, model.Code?.Trim());
			if (!verified)
				return new JsonResult(JsonResponse.Error("InvalidConfirmCode"));

			await _appTenantManager.RegisterUserComplete(user.Id);
			await _signInManager.SignInAsync(user, isPersistent: true);
			return LocalRedirect("/");
		}
		catch (Exception ex)
		{
			return new JsonResult(JsonResponse.Error(ex));
		}
	}

	[HttpGet]
	[Registration]
	[ActionName("confirmemail")]
	public async Task<IActionResult> ConfirmEmail([FromQuery] String Token)
	{
		try
		{
			var tok = _protector.Unprotect(Token).Split('\t');
			var user = await _userManager.FindByIdAsync(tok[0]);
			if (user == null || user.IsEmpty)
				return NotFound();
			if (user.EmailConfirmed)
				return LocalRedirect("/");
			var verified = await _userManager.VerifyUserTokenAsync(user,
					_userManager.Options.Tokens.EmailConfirmationTokenProvider,
					UserManager<AppUser<Int64>>.ConfirmEmailTokenPurpose,
				tok[1]);
			if (verified)
			{
				await _appTenantManager.RegisterUserComplete(user.Id);
				await _signInManager.SignInAsync(user, isPersistent:true); 
				return LocalRedirect("/");
			}
			return NotFound();
		} 
		catch (Exception ex)
		{
			return NotFound(ex.Message);
		}
	}

	private async Task<IActionResult> Error(String message)
	{
		var model = new ErrorViewModel()
		{
			Title = await LoadTitleAsync(),
			Theme = _appTheme.MakeTheme(),
			RequestToken = _antiforgery.GetAndStoreTokens(HttpContext).RequestToken,
			Message = message	
		};
		return View("Error", model);
	}

	/* OAuth consent: the browser arrives from the authorization server's /authorize already signed in,
	 * and leaves by the redirect the server builds. The screen knows nothing of the protocol.
	 */
	[HttpGet]
	public async Task<IActionResult> Consent([FromQuery] String? request)
	{
		if (_oauthConsent == null)
			return NotFound();
		var info = request != null ? _oauthConsent.Read(request) : null;
		if (info == null || User.Identity?.IsAuthenticated != true)
			return await Error("The authorization request is damaged or expired");
		var m = new ConsentViewModel()
		{
			Title = await LoadTitleAsync(),
			Theme = _appTheme.MakeTheme(),
			RequestToken = _antiforgery.GetAndStoreTokens(HttpContext).RequestToken,
			Request = request,
			ClientName = info.ClientName ?? info.RedirectHost,
			RedirectHost = info.RedirectHost,
			IsLoopback = info.IsLoopback
		};
		return View(m);
	}

	[HttpPost]
	public async Task<IActionResult> Consent([FromForm] String? request, [FromForm] String? decision)
	{
		if (_oauthConsent == null)
			return NotFound();
		if (!await _antiforgery.IsRequestValidAsync(HttpContext))
			return await Error("AntiForgery");
		String? redirect = null;
		if (request != null && User.Identity?.IsAuthenticated == true)
			redirect = decision == "allow" ? await _oauthConsent.ApproveAsync(request, User) : _oauthConsent.Deny(request);
		return redirect != null ? Redirect(redirect) : await Error("The authorization request is damaged or expired");
	}

	/* The provider's email finds the account on the first external sign-in, and its second factor
	 * stands for ours (bypassTwoFactor). Both hold only while the email is the owner's: Google gives a
	 * verified one; Microsoft only on one tenant - on '/common/' any tenant's admin writes any address
	 * into 'mail' (nOAuth). The host configures that, see Web.Site Startup. Later sign-ins find the
	 * account by the provider's key, never by email.
	 */
	[HttpGet]
	[ActionName("loginexternal")]
    [AllowAnonymous]
    public async Task<IActionResult> LoginExternal([FromQuery] String? remoteError = null)
	{
		// https://github.com/dotnet/aspnetcore/blob/2728435cacd711dfebf0f7ea1a531752631329f2/src/Identity/UI/src/Areas/Identity/Pages/V5/Account/ExternalLogin.cshtml.cs
		/*
		 * Create user: UserName, Email, EmailConfirmed, IsExternalUser ??
		 */

		if (!String.IsNullOrEmpty(remoteError))
			return await Error(remoteError);

        var info = await _signInManager.GetExternalLoginInfoAsync();
		if (info == null)
			return await Error($"Invalid external login info");

		var email = info.Principal.Identity.GetClaimValue<String>(WellKnownClaims.OAuthEmail)
			?? throw new InvalidOperationException("Email not found");

		var user = await _userManager.FindByLoginAsync(info.LoginProvider, info.ProviderKey);
		if (user == null || user.IsEmpty)
		{
			// not found by login, try to create external login
			user = await _userManager.FindByNameAsync(email);
			if (user == null || user.IsEmpty)
			{
				return await Error($"User '{email}' is not registered in the system. Contact your administrator.");
			}
			if (user.IsBlocked)
				return await Error($"User '{email}' is blocked. Contact your administrator.");
			await _userManager.AddLoginAsync(user, new UserLoginInfo(info.LoginProvider, info.ProviderKey, null));
        }


        // check user name
        var name = info.Principal.Identity.GetClaimValue<String>(WellKnownClaims.Name);
        if (name != user.PersonName)
        {
            user.PersonName = name;
            user.Flags |= UpdateFlags.PersonName;
            await _userManager.UpdateAsync(user);
        }

		if (user.IsBlocked)
		{
			return await Error($"User '{email}' is blocked. Contact your administrator.");
		}

		var result = await _signInManager.ExternalLoginSignInAsync(info.LoginProvider, info.ProviderKey, isPersistent: false, bypassTwoFactor: true);

		if (!result.Succeeded)
			return await Error($"Invalid login for {email}");

		return Redirect("/");
	}

    private String GetInitPasswordToken(AppUser<Int64> user, String token, String? returnUrl)
    {
		var tokenData = new InitPasswordModel(
			UserId: user.Id,
			Token: token,
			Time: DateTime.UtcNow,
			ReturnUrl: returnUrl);
        var dataBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(tokenData));
        var protectedData = _protector.Protect(dataBytes);
		return WebEncoders.Base64UrlEncode(protectedData);
    }


	InitPasswordModel GetModelFromToken(String token)
	{
		var byteData = WebEncoders.Base64UrlDecode(token);
		var data = _protector.Unprotect(byteData);
		var strJson = Encoding.UTF8.GetString(data);
		var result = JsonSerializer.Deserialize<InitPasswordModel>(strJson)
			?? throw new InvalidOperationException("Token is null");
		return result;
	}

	[HttpGet]
	public async Task<IActionResult> InitPassword([FromQuery] String? token)
	{
		_logger.LogInformation("InitPassword");

        if (token == null)
			return NotFound();
		try
		{
			var model = GetModelFromToken(token);

			// Time is when the token was issued: its age, not its distance to now
			if (DateTime.UtcNow - model.Time > TimeSpan.FromMinutes(5))
				return NotFound();

			var user = await _userManager.FindByIdAsync(model.UserId.ToString())
				?? throw new InvalidOperationException("User not found");

			if (!user.SetPassword)
				return NotFound();

			var vm = new InitPasswordViewModel()
			{
				Title = await LoadTitleAsync(),
				Theme = _appTheme.MakeTheme(),
				Login = user.UserName,
				Token = token,
				RequestToken = _antiforgery.GetAndStoreTokens(HttpContext).RequestToken
			};
			return View(_appOptions.Framework.ViewName("InitPassword"), vm);
		}
		catch (Exception)
		{
			RemoveAllCookies();
			return NotFound();
		}
	}

	[HttpPost]
	public async Task<IActionResult> InitPassword([FromForm] InitPasswordViewModel model)
	{
		var isValid = await _antiforgery.IsRequestValidAsync(HttpContext);

		if (!isValid)
			return new JsonResult(JsonResponse.Error("AntiForgery"));

		try
		{
			var initPwd = GetModelFromToken(model.Token);

			var user = await _userManager.FindByIdAsync(initPwd.UserId.ToString())
				?? throw new InvalidOperationException("User not found");

			if (!user.SetPassword)
				throw new InvalidOperationException("Invalid user");

			var identityResult = await _userManager.ResetPasswordAsync(user, initPwd.Token, model.Password);

			if (identityResult.Succeeded)
			{
				var llprms = new ExpandoObject()
				{
					{ "Id", user.Id },
					{ "Set", false }
				};
				await _dbContext.ExecuteExpandoAsync(CatalogDataSource, $"[{SecuritySchema}].[User.SetSetPassword]", llprms);
				RemoveAntiforgeryCookie();
				// not signed in yet (Login): in with the new password, back where the login was going - an OAuth authorize too
				var login = initPwd.ReturnUrl != null ? $"/account/login?returnUrl={_urlEncoder.Encode(initPwd.ReturnUrl)}" : "/account/login";
				return new JsonResult(JsonResponse.Redirect(login));
			}
			else
				return new JsonResult(JsonResponse.Error(String.Join(", ", identityResult.Errors.Select(e => e.Description))));
		}
		catch (Exception ex) 
		{
			return new JsonResult(JsonResponse.Error(ex));
		}
	}

	[HttpGet]
	public async Task<IActionResult> TwoFactor([FromQuery] String login, [FromQuery] String? returnUrl)
	{
		_logger.LogInformation("TwoFactor");

		if (String.IsNullOrEmpty(login))
			throw new InvalidOperationException("Login is null");

		/* The page is the second step of a login that has passed the password, so the 2FA cookie it
		 * set decides, and the login in the URL must be that user - as the POST checks. A store answers
		 * an unknown login with an empty user, not null: by the URL alone the page showed a known
		 * account's name and '' for an unknown one. No cookie, or another user - one answer, the login.
		 */
		var twoFactorUser = await _signInManager.GetTwoFactorAuthenticationUserAsync();
		var user = await _userManager.FindByNameAsync(login);
		if (twoFactorUser == null || user == null || user.IsEmpty || user.Id != twoFactorUser.Id)
			return LocalRedirect("/account/login");

		var vm = new TwoFactorViewModel()
		{
			Title = await LoadTitleAsync(),
			Theme = _appTheme.MakeTheme(),
			Login = user.UserName ?? String.Empty,
			ReturnUrl = returnUrl, // the login's, back to the POST; LocalOrRoot checks it there
			RequestToken = _antiforgery.GetAndStoreTokens(HttpContext).RequestToken
		};
		return View(_appOptions.Framework.ViewName("TwoFactor"), vm);
	}

	// https://github.com/chsakell/aspnet-core-identity/blob/master/AspNetCoreIdentity/Controllers/TwoFactorAuthenticationController.cs
	[HttpPost]
	public async Task<IActionResult> TwoFactor([FromForm] TwoFactorViewModel model)
	{
		var isValid = await _antiforgery.IsRequestValidAsync(HttpContext);

		if (!isValid)
			return new JsonResult(JsonResponse.Error("AntiForgery"));

		try
		{
			var user = await _userManager.FindByNameAsync(model.Login)
				?? throw new InvalidOperationException("User not found");

			/* The 2FA cookie decides who signs in; the form's Login is a second copy of that fact.
			 * Verify it, never prefer it: two tabs started under two logins would otherwise let the
			 * code of the one sign in the other, under a login the screen never showed.
			 */
			var twoFactorUser = await _signInManager.GetTwoFactorAuthenticationUserAsync()
				?? throw new InvalidOperationException("No two-factor sign-in: not started or expired");

			if (user.Id != twoFactorUser.Id)
				return new JsonResult(JsonResponse.Error("Failed"));

			// VERIFY TWO FACTOR CODE
			var twoFactorResult = await _userManager.VerifyTwoFactorTokenAsync(user, _userManager.Options.Tokens.AuthenticatorTokenProvider, model.Code);

			_logger.LogInformation("Two Factor Result: {twoFactorResult}", twoFactorResult.ToString());

			var signInResult = await _signInManager.TwoFactorAuthenticatorSignInAsync(model.Code, model.IsPersistent, true);
			if (signInResult.Succeeded)
			{
				await UpdateUserLoginAsync(user.Id);
				RemoveAntiforgeryCookie();
				return new JsonResult(JsonResponse.Redirect(ReturnUrls.LocalOrRoot(Url, model.ReturnUrl)));
			}
			else
				return new JsonResult(JsonResponse.Error("InvalidCode"));
		}
		catch (Exception ex)
		{
			return new JsonResult(JsonResponse.Error(ex));
		}
	}
}

