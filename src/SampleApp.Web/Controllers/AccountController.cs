using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SampleApp.Core.Security;
using SampleApp.Web.Models;
using SampleApp.Web.Security;

namespace SampleApp.Web.Controllers;

public class AccountController : Controller
{
    private const string GenericFailureMessage = "Invalid user name or password.";

    private readonly IUserAuthenticator _authenticator;
    private readonly ILogger<AccountController> _logger;

    public AccountController(IUserAuthenticator authenticator, ILogger<AccountController> logger)
    {
        _authenticator = authenticator;
        _logger = logger;
    }

    // Anonymous on purpose: a user must be able to reach the sign-in form.
    [AllowAnonymous]
    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToLocal(returnUrl);
        }

        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [AllowAnonymous]
    [HttpPost]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            model.Password = string.Empty;
            return View(model);
        }

        var result = await _authenticator.AuthenticateAsync(model.UserName, model.Password, cancellationToken);
        if (!result.Succeeded)
        {
            // One message for every failure so the page never reveals which accounts exist, are inactive or are locked.
            _logger.LogWarning("A sign-in attempt failed");
            ModelState.AddModelError(string.Empty, GenericFailureMessage);
            model.Password = string.Empty;
            return View(model);
        }

        var user = result.User!;
        var identity = new ClaimsIdentity(
            new[]
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                new Claim(ClaimTypes.Name, user.UserName),
                new Claim(ClaimTypes.Role, user.Role.ToString()),
                new Claim(AppClaims.DisplayName, user.DisplayName),
            },
            CookieAuthenticationDefaults.AuthenticationScheme);

        // Nothing from the anonymous session (including the script nonce) carries over into the signed-in session.
        HttpContext.Session.Clear();
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = false });

        _logger.LogInformation("User {UserId} signed in", user.Id);
        return RedirectToLocal(model.ReturnUrl);
    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        HttpContext.Session.Clear();
        return RedirectToAction(nameof(Login));
    }

    // Anonymous so the redirect target of a forbidden request cannot itself bounce to sign-in in a loop.
    [AllowAnonymous]
    [HttpGet]
    public IActionResult AccessDenied()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return View("Error", new ErrorViewModel
        {
            StatusCode = StatusCodes.Status403Forbidden,
            Heading = "Access denied",
            Message = "You do not have permission to view this page.",
        });
    }

    private IActionResult RedirectToLocal(string? returnUrl) =>
        Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction("Index", "Home");
}
