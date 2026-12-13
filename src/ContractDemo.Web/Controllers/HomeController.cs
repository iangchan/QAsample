using ContractDemo.Application;
using ContractDemo.Domain;
using ContractDemo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ContractDemo.Web.Controllers;

public sealed class HomeController(ContractService contracts, NotificationService notifications) : WebControllerBase
{
    private const int DashboardRows = 5;

    /// <summary>
    /// Dashboard (spec §9.3, UI-05): the contracts waiting on me, each list's first few with its
    /// total and a link to all of them, and what's expiring soon.
    /// </summary>
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var actor = Actor;

        Task<PagedResult<Contract>> Search(ContractQuery q) => contracts.SearchAsync(actor, q with { PageSize = DashboardRows }, ct);

        async Task<PagedResult<Contract>?> Queue(ContractQueue queue, bool oldestFirst) =>
            actor.IsInRole(ContractQueues.RequiredRole(queue))
                ? await Search(new ContractQuery { Queue = queue, Sort = ContractSort.UpdatedAt, Descending = !oldestFirst })
                : null;

        // Drafts newest first (what I was just working on); review and approval oldest first (a queue).
        var drafts = await Queue(ContractQueue.MyDrafts, oldestFirst: false);
        var review = await Queue(ContractQueue.Review, oldestFirst: true);
        var approval = await Queue(ContractQueue.Approval, oldestFirst: true);
        var expiring = await Search(new ContractQuery { ExpiringSoon = true, Sort = ContractSort.EndDate });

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
