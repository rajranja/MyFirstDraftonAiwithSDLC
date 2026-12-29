using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SampleApp.Core.Admin;
using SampleApp.Core.Domain;
using SampleApp.Web.Models;
using SampleApp.Web.Security;

namespace SampleApp.Web.Controllers;

[Route("Admin/Users")]
[Authorize(Policy = PolicyNames.ManageSystem)]
public sealed class AdminUsersController : Controller
{
    private const string PasswordMessage = "Password must be 8 to 128 characters.";
    private const string SaveFailedMessage = "The user could not be saved. Check the values and try again.";

    private readonly IUserAdminService _users;

    public AdminUsersController(IUserAdminService users) => _users = users;

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await _users.ListAsync(cancellationToken));

    [HttpGet("Create")]
    public IActionResult Create() => View(new UserFormModel());

    [HttpPost("Create")]
    public async Task<IActionResult> Create(UserFormModel form, CancellationToken cancellationToken)
    {
        var userName = form.UserName?.Trim() ?? string.Empty;
        if (userName.Length > 0 && !UserInputRules.IsValidUserName(userName))
        {
            ModelState.AddModelError(nameof(form.UserName), "User name must be 3 to 50 characters: letters, digits, dots, underscores and hyphens.");
        }

        ValidateRole(form);
        if (string.IsNullOrEmpty(form.Password))
        {
            ModelState.AddModelError(nameof(form.Password), "Enter a password.");
        }
        else if (!UserInputRules.IsValidPassword(form.Password))
        {
            ModelState.AddModelError(nameof(form.Password), PasswordMessage);
        }

        if (!ModelState.IsValid)
        {
            return View(form);
        }

        var outcome = await _users.CreateAsync(new UserCreateInput(userName, form.DisplayName!, form.Role!.Value, form.Password!, form.IsActive), cancellationToken);
        if (outcome.Result == AdminResult.Duplicate)
        {
            ModelState.AddModelError(nameof(form.UserName), "A user with this name already exists.");
            return View(form);
        }

        if (!outcome.Succeeded)
        {
            ModelState.AddModelError(string.Empty, SaveFailedMessage);
            return View(form);
        }

        TempData["Success"] = $"User '{userName}' created.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("{id:int}/Edit")]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var user = await _users.GetAsync(id, cancellationToken);
        if (user is null)
        {
            return NotFound();
        }

        SetFixedFields(user);
        return View(new UserFormModel { DisplayName = user.DisplayName, Role = user.Role, IsActive = user.IsActive });
    }

    [HttpPost("{id:int}/Edit")]
    public async Task<IActionResult> Edit(int id, UserFormModel form, CancellationToken cancellationToken)
    {
        var user = await _users.GetAsync(id, cancellationToken);
        if (user is null)
        {
            return NotFound();
        }

        // The user name is fixed after creation: whatever the browser posts for it is ignored.
        ModelState.Remove(nameof(form.UserName));
        SetFixedFields(user);
        ValidateRole(form);
        if (!string.IsNullOrWhiteSpace(form.Password) && !UserInputRules.IsValidPassword(form.Password))
        {
            ModelState.AddModelError(nameof(form.Password), PasswordMessage);
        }

        if (!ModelState.IsValid)
        {
            return View(form);
        }

        var result = await _users.UpdateAsync(id, new UserUpdateInput(form.DisplayName!, form.Role!.Value, form.IsActive, form.Password), User.GetUserId(), cancellationToken);
        switch (result)
        {
            case AdminResult.Success:
                TempData["Success"] = $"User '{user.UserName}' saved.";
                return RedirectToAction(nameof(Index));
            case AdminResult.NotFound:
                return NotFound();
            case AdminResult.OwnAccount:
                ModelState.AddModelError(nameof(form.IsActive), "You cannot deactivate your own account.");
                return View(form);
            case AdminResult.LastActiveAdmin:
                ModelState.AddModelError(string.Empty, "At least one active administrator is required. This change would leave none.");
                return View(form);
            default:
                ModelState.AddModelError(string.Empty, SaveFailedMessage);
                return View(form);
        }
    }

    [HttpPost("{id:int}/Delete")]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var user = await _users.GetAsync(id, cancellationToken);
        if (user is null)
        {
            return NotFound();
        }

        var result = await _users.DeleteAsync(id, User.GetUserId(), cancellationToken);
        switch (result)
        {
            case AdminResult.Success:
                TempData["Success"] = $"User '{user.UserName}' deleted.";
                break;
            case AdminResult.OwnAccount:
                TempData["Error"] = "You cannot delete your own account.";
                break;
            case AdminResult.LastActiveAdmin:
                TempData["Error"] = $"User '{user.UserName}' is the last active administrator and cannot be deleted.";
                break;
            case AdminResult.InUse:
                TempData["Error"] = $"User '{user.UserName}' has recorded activity and cannot be deleted. Deactivate the account instead.";
                break;
            case AdminResult.NotFound:
                return NotFound();
            default:
                TempData["Error"] = $"User '{user.UserName}' could not be deleted.";
                break;
        }

        return RedirectToAction(nameof(Index));
    }

    private void SetFixedFields(UserListItem user)
    {
        ViewData["UserId"] = user.Id;
        ViewData["UserName"] = user.UserName;
    }

    private void ValidateRole(UserFormModel form)
    {
        if (form.Role is { } role && !Enum.IsDefined(role))
        {
            ModelState.AddModelError(nameof(form.Role), "Choose a role.");
        }
    }
}
