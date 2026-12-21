using ContractDemo.Application;
using ContractDemo.Domain;
using ContractDemo.Web.Infrastructure;
using ContractDemo.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace ContractDemo.Web.Controllers;

/// <summary>Contract screens. Every action calls the same <see cref="ContractService"/> use cases as the API (ARCH-01).</summary>
public sealed class ContractsController(ContractService contracts, IUserDirectory userDirectory, IClock clock) : WebControllerBase
{
    /// <summary>The search form's labels, to say which filter a value couldn't be read for.</summary>
    private static readonly Dictionary<string, string> FilterLabels = new(StringComparer.Ordinal)
    {
        [nameof(ContractFilter.ValueMin)] = "Minimum Value",
        [nameof(ContractFilter.ValueMax)] = "Maximum Value",
        [nameof(ContractFilter.StartFrom)] = "Starts on or After",
        [nameof(ContractFilter.StartTo)] = "Starts on or Before",
        [nameof(ContractFilter.EndFrom)] = "Ends on or After",
        [nameof(ContractFilter.EndTo)] = "Ends on or Before",
        [nameof(ContractFilter.Page)] = "Page",
        [nameof(ContractFilter.PageSize)] = "Page Size",
    };

    public async Task<IActionResult> Index([FromQuery] ContractFilter filter, CancellationToken ct)
    {
        // A filter value that couldn't be read is left out of the search. Its error goes in the box above
        // the list, so name the filter: "Ends on or Before: Enter the date as YYYY-MM-DD, ...".
        foreach (var (key, label) in FilterLabels)
        {
            if (ModelState.TryGetValue(key, out var entry) && entry.Errors.Count > 0)
            {
                var message = entry.Errors[0].ErrorMessage is { Length: > 0 } m && m.StartsWith("Enter the date", StringComparison.Ordinal) ? m : "Enter a number.";
                entry.Errors.Clear();
                entry.Errors.Add($"{label}: {message}");
            }
        }

        filter.ApplyStatusChanges();
        PagedResult<Contract> result;
        try
        {
            result = await contracts.SearchAsync(Actor, filter.ToQuery(Actor.UserId), ct);
        }
        catch (ValidationException ex)
        {
            // Show the errors beside the form, which keeps what the user typed so they can fix
            // it, and list the contracts as if the invalid parts weren't there.
            AddErrors(ModelState, ex);
            filter.Page = 1;
            filter.PageSize = ContractQuery.DefaultPageSize;
            var invalid = ex.Errors.Keys;
            var query = filter.ToQuery(Actor.UserId);
            result = await contracts.SearchAsync(Actor, query with
            {
                ValueMin = invalid.Contains(nameof(ContractQuery.ValueMin)) ? null : query.ValueMin,
                ValueMax = invalid.Contains(nameof(ContractQuery.ValueMin)) ? null : query.ValueMax,
                StartFrom = invalid.Contains(nameof(ContractQuery.StartFrom)) ? null : query.StartFrom,
                StartTo = invalid.Contains(nameof(ContractQuery.StartFrom)) ? null : query.StartTo,
                EndFrom = invalid.Contains(nameof(ContractQuery.EndFrom)) ? null : query.EndFrom,
                EndTo = invalid.Contains(nameof(ContractQuery.EndFrom)) ? null : query.EndTo,
            }, ct);
        }

        var names = await userDirectory.DisplayNamesAsync(result.Items.Select(c => c.OwnerId), ct);
        var owners = await userDirectory.UsersInRoleAsync(Actor.OrganizationId, Roles.Author, ct);
        var queues = Enum.GetValues<ContractQueue>().Where(q => Actor.IsInRole(ContractQueues.RequiredRole(q))).ToList();
        return View(new ContractListViewModel
        {
            Result = result,
            Filter = filter,
            UserNames = names,
            Today = clock.Today(),
            Owners = owners,
            Queues = queues,
        });
    }

    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var contract = await contracts.GetAsync(Actor, id, ct);
        var permissions = contracts.PermissionsFor(Actor, contract);
        var history = permissions.CanViewHistory ? await contracts.GetHistoryAsync(Actor, id, 1, 100, ct) : null;
        var userIds = Api.ApiMapping.UserIds(contract).Concat(history?.Items.Where(h => h.ActorUserId is not null).Select(h => h.ActorUserId!) ?? []);
        return View(new ContractDetailsViewModel
        {
            Contract = contract,
            Permissions = permissions,
            UserNames = await userDirectory.DisplayNamesAsync(userIds, ct),
            Today = clock.Today(),
            History = history,
        });
    }

    [HttpGet]
    public IActionResult Create()
    {
        var start = clock.Today().AddDays(7);
        return View(new ContractFormModel { StartDate = start, EndDate = start.AddYears(1) });
    }

    [HttpPost]
    public async Task<IActionResult> Create(ContractFormModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            AddFieldRuleErrors(model);
            return View(model);
        }

        try
        {
            var contract = await contracts.CreateAsync(Actor, model.ToDetails(), ct);
            FlashSuccess($"{contract.ReferenceNumber} created as a draft.");
            return RedirectToAction(nameof(Details), new { id = contract.Id });
        }
        catch (ValidationException ex)
        {
            AddErrors(ModelState, ex);
            return View(model);
        }
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var contract = await contracts.GetAsync(Actor, id, ct);
        if (!contracts.PermissionsFor(Actor, contract).CanEdit)
        {
            return Forbid();
        }

        return View(ContractFormModel.From(contract));
    }

    [HttpPost]
    public async Task<IActionResult> Edit(Guid id, ContractFormModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            AddFieldRuleErrors(model);
            return View(model);
        }

        try
        {
            var contract = await contracts.UpdateAsync(Actor, id, model.ToDetails(), Version(model.RowVersion), ct);
            FlashSuccess("Changes saved.");
            return RedirectToAction(nameof(Details), new { id = contract.Id });
        }
        catch (ValidationException ex)
        {
            AddErrors(ModelState, ex);
            return View(model);
        }
        catch (ConcurrencyException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return View(model);
        }
    }

    /// <summary>
    /// CT-06: every broken field is reported at once. When the form's own checks (required, lengths,
    /// date format) already failed, the contract rules (CT-02, CT-03) are still run, and their errors
    /// added for the fields that don't have one yet, so the user doesn't fix the form in rounds.
    /// A rule that compares the two dates is skipped if either date didn't bind.
    /// </summary>
    private void AddFieldRuleErrors(ContractFormModel model)
    {
        try
        {
            model.ToDetails().Normalized().Validate();
        }
        catch (ValidationException ex)
        {
            var datesBound = !HasError(nameof(model.StartDate)) && !HasError(nameof(model.EndDate));
            foreach (var (field, messages) in ex.Errors)
            {
                if (HasError(field) || (field == nameof(model.EndDate) && !datesBound))
                {
                    continue;
                }

                foreach (var message in messages)
                {
                    ModelState.AddModelError(field, message);
                }
            }
        }

        bool HasError(string field) => ModelState.TryGetValue(field, out var entry) && entry.Errors.Count > 0;
    }

    [HttpPost]
    public async Task<IActionResult> Delete(Guid id, string? rowVersion, CancellationToken ct)
    {
        await contracts.DeleteAsync(Actor, id, Version(rowVersion), ct);
        FlashSuccess("Draft deleted.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public Task<IActionResult> Submit(Guid id, string? rowVersion, CancellationToken ct) =>
        Act(id, "Submitted for review.", () => contracts.SubmitAsync(Actor, id, Version(rowVersion), ct));

    [HttpPost]
    public Task<IActionResult> Return(Guid id, string? comment, string? rowVersion, CancellationToken ct) =>
        Act(id, "Returned to the author for changes.", () => contracts.ReturnAsync(Actor, id, comment ?? string.Empty, Version(rowVersion), ct));

    [HttpPost]
    public Task<IActionResult> Forward(Guid id, string? comment, string? rowVersion, CancellationToken ct) =>
        Act(id, "Forwarded for approval.", () => contracts.ForwardAsync(Actor, id, comment, Version(rowVersion), ct));

    [HttpPost]
    public Task<IActionResult> Approve(Guid id, string? comment, string? rowVersion, CancellationToken ct) =>
        Act(id, "Approval recorded.", () => contracts.ApproveAsync(Actor, id, comment, Version(rowVersion), ct));

    [HttpPost]
    public Task<IActionResult> Reject(Guid id, string? comment, string? rowVersion, CancellationToken ct) =>
        Act(id, "Rejected and returned to Draft.", () => contracts.RejectAsync(Actor, id, comment ?? string.Empty, Version(rowVersion), ct));

    [HttpPost]
    public Task<IActionResult> Terminate(Guid id, string? reason, string? rowVersion, CancellationToken ct) =>
        Act(id, "Contract terminated.", () => contracts.TerminateAsync(Actor, id, reason ?? string.Empty, Version(rowVersion), ct));

    [HttpPost]
    public async Task<IActionResult> Renew(Guid id, DateOnly? newEndDate, string? rowVersion, CancellationToken ct)
    {
        // A date not in YYYY-MM-DD (UI-06) or no date at all: say so, rather than renewing to a date
        // the user didn't mean or blaming the date for not being after the current end date.
        if (newEndDate is not { } date)
        {
            TempData[MvcExceptionFilter.FlashError] = "Enter the new end date as YYYY-MM-DD, for example 2027-12-31.";
            return RedirectToAction(nameof(Details), new { id });
        }

        return await Act(id, "Contract renewed.", () => contracts.RenewAsync(Actor, id, date, Version(rowVersion), ct));
    }

    /// <summary>
    /// Lifecycle buttons: run the use case, then back to the contract. Failures become a flash message (MvcExceptionFilter).
    /// Returning or rejecting a contract makes it a Draft again, which only its owner can see (RB-04), so the
    /// Reviewer or Approver goes to their dashboard instead of a "Not found" page (UI-07).
    /// </summary>
    private async Task<IActionResult> Act(Guid id, string success, Func<Task<Contract>> action)
    {
        var contract = await action();
        if (ContractService.CanView(Actor, contract))
        {
            FlashSuccess(success);
            return RedirectToAction(nameof(Details), new { id });
        }

        FlashSuccess($"{contract.ReferenceNumber}: {success} It's a draft with its owner again, so it's no longer visible to you.");
        return RedirectToAction(nameof(HomeController.Index), "Home");
    }

    private static byte[]? Version(string? rowVersion) => Api.ApiMapping.ParseIfMatch(rowVersion);
}

public sealed class NotificationsController(NotificationService notifications) : WebControllerBase
{
    public async Task<IActionResult> Index(CancellationToken ct) => View(await notifications.ListAsync(Actor, unreadOnly: false, ct));

    [HttpPost]
    public async Task<IActionResult> MarkRead(Guid id, Guid? contractId, CancellationToken ct)
    {
        await notifications.MarkReadAsync(Actor, id, ct);
        return contractId is { } c ? RedirectToAction("Details", "Contracts", new { id = c }) : RedirectToAction(nameof(Index));
    }
}
