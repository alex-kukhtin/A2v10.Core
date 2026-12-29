// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Identity;

using A2v10.Web.Identity;

namespace A2v10.Identity.UI;

internal static class CreateUserExtensions
{
	/* A user created by an admin. The address is checked here, once, and not by RequireUniqueEmail, which
	 * would check it on every later update too. The refusal is Identity's own, code and text.
	 */
	public static Task<IdentityResult> CreateWithEmailAsync(this UserManager<AppUser<Int64>> manager, AppUser<Int64> user, String? password = null)
	{
		// the attribute lets null through
		if (user.Email == null || !new EmailAddressAttribute().IsValid(user.Email))
			return Task.FromResult(IdentityResult.Failed(manager.ErrorDescriber.InvalidEmail(user.Email)));
		return password != null ? manager.CreateAsync(user, password) : manager.CreateAsync(user);
	}
}
