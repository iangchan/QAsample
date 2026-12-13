using ContractDemo.Application;
using ContractDemo.Domain;
using ContractDemo.Web.Infrastructure;
using ContractDemo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ContractDemo.Web.Controllers;

/// <summary>User management. Web UI only: there is deliberately no API for this (RB-08, API-04).</summary>
[Route("admin/users")]
[Authorize(Roles = Roles.Admin)]
public sealed class AdminUsersController(UserAdminService admin) : WebControllerBase
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) => View(await admin.ListAsync(Actor, ct));

    [HttpGet("new")]
    public IActionResult Create() => View(new UserFormModel());

    [HttpPost("new")]
    public async Task<IActionResult> Create(UserFormModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            // CT-06: also show the service's rules, for the fields whose own checks passed.
            try
            {
                UserAdminService.Validate(ToNewUser(model));
            }
            catch (ValidationException ex)
            {
                foreach (var (field, messages) in ex.Errors.Where(e => ModelState.GetFieldValidationState(e.Key) != ModelValidationState.Invalid))
                {
                    foreach (var message in messages)
                    {
                        ModelState.AddModelError(field, message);
                    }
                }
            }

            return View(model);
        }

        try
        {
            await admin.CreateAsync(Actor, ToNewUser(model), ct);
            FlashSuccess($"User {model.UserName} created.");
            return RedirectToAction(nameof(Index));
        }
        catch (ValidationException ex)
        {
            AddErrors(ModelState, ex);
            return View(model);
        }
    }

    private static NewUser ToNewUser(UserFormModel model) =>
        new(model.UserName ?? string.Empty, model.DisplayName ?? string.Empty, model.Email ?? string.Empty, model.Password ?? string.Empty, model.Roles ?? []);

    [HttpGet("{id}")]
    public async Task<IActionResult> Edit(string id, CancellationToken ct)
    {
        var user = await admin.GetAsync(Actor, id, ct);
        return View(new UserRolesModel { User = user, Roles = [.. user.Roles], IsSelf = user.Id == Actor.UserId });
    }

    [HttpPost("{id}/roles")]
    public async Task<IActionResult> SetRoles(string id, List<string> roles, CancellationToken ct)
    {
        try
        {
            await admin.SetRolesAsync(Actor, id, roles, ct);
            FlashSuccess("Roles updated.");
        }
        catch (ValidationException ex)
        {
            TempData[MvcExceptionFilter.FlashError] = string.Join(" ", ex.Errors.SelectMany(e => e.Value));
        }

        return RedirectToAction(nameof(Edit), new { id });
    }

    [HttpPost("{id}/active")]
    public async Task<IActionResult> SetActive(string id, bool active, CancellationToken ct)
    {
        await admin.SetActiveAsync(Actor, id, active, ct);
        FlashSuccess(active ? "User reactivated." : "User deactivated.");
        return RedirectToAction(nameof(Edit), new { id });
    }
}

/// <summary>Global audit log (spec §8). Admin only, web UI only.</summary>
[Route("admin/audit")]
[Authorize(Roles = Roles.Admin)]
public sealed class AdminAuditController(UserAdminService admin) : WebControllerBase
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? entityType, string? auditAction, int page = 1, CancellationToken ct = default)
    {
        var result = await admin.AuditLogAsync(Actor, new AuditQuery { EntityType = entityType, Action = auditAction, Page = Math.Max(page, 1), PageSize = 50 }, ct);
        return View(new AuditLogViewModel { Result = result, EntityType = entityType, ActionFilter = auditAction });
    }
}
