using ContractDemo.Application;
using ContractDemo.Domain;
using ContractDemo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ContractDemo.Web.Controllers;

public sealed class HomeController(ContractService contracts, NotificationService notifications) : WebControllerBase
{
    private const int DashboardRows = 5;

    /// <summary>Dashboard: my drafts, work waiting for me, expiring soon (spec §9.3).</summary>
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var actor = Actor;

        Task<PagedResult<Contract>> Search(ContractQuery q) => contracts.SearchAsync(actor, q with { PageSize = DashboardRows }, ct);

        var drafts = actor.IsInRole(Roles.Author)
            ? (await Search(new ContractQuery { Statuses = [ContractStatus.Draft], OwnerId = actor.UserId })).Items
            : [];
        var review = actor.IsInRole(Roles.Reviewer)
            ? (await Search(new ContractQuery { Statuses = [ContractStatus.InReview], Sort = ContractSort.UpdatedAt, Descending = false })).Items
            : null;
        var approval = actor.IsInRole(Roles.Approver)
            ? (await Search(new ContractQuery { Statuses = [ContractStatus.PendingApproval], Sort = ContractSort.UpdatedAt, Descending = false })).Items
            : null;
        var expiring = (await Search(new ContractQuery { ExpiringSoon = true, Sort = ContractSort.EndDate })).Items;

        return View(new DashboardViewModel
        {
            DisplayName = actor.DisplayName,
            MyDrafts = drafts,
            AwaitingReview = review,
            AwaitingApproval = approval,
            ExpiringSoon = expiring,
            UnreadNotifications = await notifications.UnreadCountAsync(actor, ct),
        });
    }

    [AllowAnonymous]
    [Route("status/{code:int}")]
    public IActionResult Status(int code)
    {
        ViewData["StatusCode"] = code;
        return View("StatusCode");
    }

    [AllowAnonymous]
    [Route("error")]
    public IActionResult Error()
    {
        ViewData["StatusCode"] = 500;
        return View("StatusCode");
    }
}
