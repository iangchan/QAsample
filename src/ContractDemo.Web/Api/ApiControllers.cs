using ContractDemo.Application;
using ContractDemo.Domain;
using ContractDemo.Infrastructure.Identity;
using ContractDemo.Web.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ContractDemo.Web.Api;

/// <summary>Base for every API controller: bearer tokens only, no antiforgery (no cookies), problem-details errors.</summary>
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
[IgnoreAntiforgeryToken]
[TypeFilter(typeof(ApiExceptionFilter))]
[Produces("application/json")]
public abstract class ApiControllerBase : ControllerBase
{
    protected Actor Actor => HttpContext.CurrentActor();

    protected byte[]? IfMatch => ApiMapping.ParseIfMatch(Request.Headers.IfMatch.ToString());

    protected ObjectResult Problem(int status, string code, string title) =>
        new(ApiExceptionFilter.Problem(HttpContext, status, code, title)) { StatusCode = status, ContentTypes = { "application/problem+json" } };
}

[Route("api/v1/auth")]
public sealed class AuthApiController(UserManager<AppUser> users, SignInManager<AppUser> signIn, TokenService tokens, SignInAuditor auditor)
    : ApiControllerBase
{
    /// <summary>AUTH-03: exchange a user name and password for a 60-minute bearer token.</summary>
    [HttpPost("token")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.SignIn)]
    [ProducesResponseType<TokenResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Token(TokenRequest request)
    {
        var user = string.IsNullOrWhiteSpace(request.UserName) ? null : await users.FindByNameAsync(request.UserName.Trim());
        var result = user is null
            ? Microsoft.AspNetCore.Identity.SignInResult.Failed
            : await signIn.CheckPasswordSignInAsync(user, request.Password ?? string.Empty, lockoutOnFailure: !user.IsDemoAccount); // AUTH-05
        await auditor.RecordAsync(HttpContext, request.UserName ?? string.Empty, user, result);

        if (!result.Succeeded)
        {
            // AUTH-07: identical response for unknown user, wrong password, locked out and deactivated.
            return Problem(StatusCodes.Status401Unauthorized, ErrorCodes.InvalidCredentials, "Invalid user name or password.");
        }

        var token = await tokens.IssueAsync(user!);
        return Ok(new TokenResponse(token.AccessToken, "Bearer", token.ExpiresAt));
    }
}

[Route("api/v1/contracts")]
public sealed class ContractsApiController(ContractService contracts, IUserDirectory userDirectory, IClock clock) : ApiControllerBase
{
    [HttpGet]
    public async Task<PagedResponse<ContractListItem>> List(
        [FromQuery] ContractStatus[]? status,
        [FromQuery] ContractType? type,
        [FromQuery] string? counterparty,
        [FromQuery] decimal? valueMin,
        [FromQuery] decimal? valueMax,
        [FromQuery] DateOnly? startFrom,
        [FromQuery] DateOnly? startTo,
        [FromQuery] DateOnly? endFrom,
        [FromQuery] DateOnly? endTo,
        [FromQuery] string? ownerId,
        [FromQuery] bool expiringSoon,
        [FromQuery] string? q,
        [FromQuery] ContractSort sort = ContractSort.UpdatedAt,
        [FromQuery] bool? desc = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = ContractQuery.DefaultPageSize,
        CancellationToken ct = default)
    {
        var result = await contracts.SearchAsync(Actor, new ContractQuery
        {
            Statuses = status,
            ContractType = type,
            Counterparty = counterparty,
            ValueMin = valueMin,
            ValueMax = valueMax,
            StartFrom = startFrom,
            StartTo = startTo,
            EndFrom = endFrom,
            EndTo = endTo,
            OwnerId = ownerId,
            ExpiringSoon = expiringSoon,
            Q = q,
            Sort = sort,
            Descending = desc,
            Page = page,
            PageSize = pageSize,
        }, ct);

        var today = clock.Today();
        return new PagedResponse<ContractListItem>(
            result.Items.Select(c => ApiMapping.ToListItem(c, today)).ToList(), result.TotalCount, result.Page, result.PageSize, result.TotalPages);
    }

    [HttpGet("{id:guid}")]
    public async Task<ContractResponse> Get(Guid id, CancellationToken ct) => await Respond(await contracts.GetAsync(Actor, id, ct), ct);

    [HttpPost]
    public async Task<IActionResult> Create(ContractRequest request, CancellationToken ct)
    {
        var contract = await contracts.CreateAsync(Actor, request.ToDetails(), ct);
        var body = await Respond(contract, ct);
        return CreatedAtAction(nameof(Get), new { id = contract.Id }, body);
    }

    /// <summary>CT-05: requires If-Match with the ETag from GET. Missing → 428, stale → 412.</summary>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, ContractRequest request, CancellationToken ct)
    {
        if (IfMatch is null)
        {
            return Problem(StatusCodes.Status428PreconditionRequired, ErrorCodes.PreconditionRequired, "An If-Match header with the contract's ETag is required.");
        }

        return Ok(await Respond(await contracts.UpdateAsync(Actor, id, request.ToDetails(), IfMatch, ct), ct));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await contracts.DeleteAsync(Actor, id, IfMatch, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/submit")]
    public async Task<ContractResponse> Submit(Guid id, CancellationToken ct) =>
        await Respond(await contracts.SubmitAsync(Actor, id, IfMatch, ct), ct);

    [HttpPost("{id:guid}/return")]
    public async Task<ContractResponse> Return(Guid id, CommentRequest request, CancellationToken ct) =>
        await Respond(await contracts.ReturnAsync(Actor, id, request.Comment ?? string.Empty, IfMatch, ct), ct);

    [HttpPost("{id:guid}/forward")]
    public async Task<ContractResponse> Forward(Guid id, [FromBody] CommentRequest? request, CancellationToken ct) =>
        await Respond(await contracts.ForwardAsync(Actor, id, request?.Comment, IfMatch, ct), ct);

    [HttpPost("{id:guid}/approve")]
    public async Task<ContractResponse> Approve(Guid id, [FromBody] CommentRequest? request, CancellationToken ct) =>
        await Respond(await contracts.ApproveAsync(Actor, id, request?.Comment, IfMatch, ct), ct);

    [HttpPost("{id:guid}/reject")]
    public async Task<ContractResponse> Reject(Guid id, CommentRequest request, CancellationToken ct) =>
        await Respond(await contracts.RejectAsync(Actor, id, request.Comment ?? string.Empty, IfMatch, ct), ct);

    [HttpPost("{id:guid}/terminate")]
    public async Task<ContractResponse> Terminate(Guid id, TerminateRequest request, CancellationToken ct) =>
        await Respond(await contracts.TerminateAsync(Actor, id, request.Reason ?? string.Empty, IfMatch, ct), ct);

    [HttpPost("{id:guid}/renew")]
    public async Task<ContractResponse> Renew(Guid id, RenewRequest request, CancellationToken ct) =>
        await Respond(await contracts.RenewAsync(Actor, id, request.NewEndDate, IfMatch, ct), ct);

    [HttpGet("{id:guid}/audit")]
    public async Task<PagedResponse<AuditEntryResponse>> Audit(Guid id, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 100)
        {
            throw new ValidationException("page", "Page must be 1 or more and page size 1–100.");
        }

        var result = await contracts.GetHistoryAsync(Actor, id, page, pageSize, ct);
        return new PagedResponse<AuditEntryResponse>(
            result.Items.Select(a => new AuditEntryResponse(a.Id, a.Timestamp, a.ActorUserId, a.ActorDisplayName, a.Action, a.Changes, a.CorrelationId)).ToList(),
            result.TotalCount, result.Page, result.PageSize, result.TotalPages);
    }

    private async Task<ContractResponse> Respond(Contract contract, CancellationToken ct)
    {
        var names = await userDirectory.DisplayNamesAsync(ApiMapping.UserIds(contract), ct);
        Response.Headers.ETag = ApiMapping.ETag(contract.RowVersion);
        return ApiMapping.ToResponse(contract, contracts.PermissionsFor(Actor, contract), names, clock.Today());
    }
}

[Route("api/v1/notifications")]
public sealed class NotificationsApiController(NotificationService notifications) : ApiControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<NotificationResponse>> List([FromQuery] bool unreadOnly, CancellationToken ct) =>
        (await notifications.ListAsync(Actor, unreadOnly, ct))
            .Select(n => new NotificationResponse(n.Id, n.ContractId, n.Type, n.Message, n.CreatedAt, n.ReadAt))
            .ToList();

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken ct)
    {
        await notifications.MarkReadAsync(Actor, id, ct);
        return NoContent();
    }
}
