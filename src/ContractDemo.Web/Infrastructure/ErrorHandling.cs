using ContractDemo.Application;
using ContractDemo.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace ContractDemo.Web.Infrastructure;

/// <summary>Maps Application/Domain exceptions to RFC 9457 problem details for the API (API-01, API-02).</summary>
public sealed class ApiExceptionFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        var (status, code, title) = context.Exception switch
        {
            ValidationException => (StatusCodes.Status400BadRequest, ErrorCodes.Validation, "One or more fields are invalid."),
            NotFoundException => (StatusCodes.Status404NotFound, ErrorCodes.NotFound, "Not found."),
            ForbiddenException e => (StatusCodes.Status403Forbidden, ErrorCodes.Forbidden, e.Message),
            ConcurrencyException e => (StatusCodes.Status412PreconditionFailed, ErrorCodes.ConcurrencyConflict, e.Message),
            DomainException e => (StatusCodes.Status409Conflict, e.Code, e.Message),
            _ => (0, string.Empty, string.Empty),
        };

        if (status == 0)
        {
            return; // Unexpected: let the global handler log it and return a generic 500.
        }

        ProblemDetails problem = context.Exception is ValidationException validation
            ? new ValidationProblemDetails(validation.Errors.ToDictionary(e => e.Key, e => e.Value)) { Title = title }
            : new ProblemDetails { Title = title };
        problem.Status = status;
        problem.Type = $"https://httpstatuses.io/{status}";
        problem.Instance = context.HttpContext.Request.Path;
        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = ActorFactory.CorrelationId(context.HttpContext);

        context.Result = new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
        context.ExceptionHandled = true;
    }

    /// <summary>
    /// The code for an error the framework produces itself, with no exception or code of ours behind it:
    /// the 401 bearer challenge, 404 for an unknown API path, 405, 415 and so on (API-02).
    /// </summary>
    public static string CodeFor(int status) => status switch
    {
        StatusCodes.Status400BadRequest => ErrorCodes.Validation,
        StatusCodes.Status401Unauthorized => ErrorCodes.Unauthenticated,
        StatusCodes.Status403Forbidden => ErrorCodes.Forbidden,
        StatusCodes.Status404NotFound => ErrorCodes.NotFound,
        StatusCodes.Status405MethodNotAllowed => ErrorCodes.MethodNotAllowed,
        StatusCodes.Status406NotAcceptable => ErrorCodes.NotAcceptable,
        StatusCodes.Status415UnsupportedMediaType => ErrorCodes.UnsupportedMediaType,
        >= 500 => ErrorCodes.ServerError,
        _ => ErrorCodes.RequestFailed,
    };

    /// <summary>Problem details for a status with no exception (401, 404 for unknown routes, 428, 429).</summary>
    public static ProblemDetails Problem(HttpContext context, int status, string code, string title)
    {
        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Type = $"https://httpstatuses.io/{status}",
            Instance = context.Request.Path,
        };
        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = ActorFactory.CorrelationId(context);
        return problem;
    }
}

/// <summary>
/// API-02: problem details returned from an action (the token 401, the 428, model-binding 400s, 415)
/// go out as application/problem+json. [Produces("application/json")] on the API controllers would
/// otherwise relabel them, so this runs after it. Results set by <see cref="ApiExceptionFilter"/>
/// skip result filters and set the content type themselves.
/// </summary>
public sealed class ProblemContentTypeAttribute : ResultFilterAttribute
{
    public const string ContentType = "application/problem+json";

    public ProblemContentTypeAttribute() => Order = int.MaxValue;

    public override void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is ObjectResult { Value: ProblemDetails } result)
        {
            result.ContentTypes.Clear();
            result.ContentTypes.Add(ContentType);
        }
    }
}

/// <summary>
/// MVC counterpart: business-rule failures on action buttons become a flash message on the contract page.
/// Forms that must re-render with field errors (create/edit) catch <see cref="ValidationException"/> themselves.
/// </summary>
public sealed class MvcExceptionFilter(ITempDataDictionaryFactory tempDataFactory) : IExceptionFilter
{
    public const string FlashError = "FlashError";
    public const string FlashSuccess = "FlashSuccess";

    public void OnException(ExceptionContext context)
    {
        switch (context.Exception)
        {
            case NotFoundException:
                context.Result = new NotFoundResult();
                break;
            case ForbiddenException:
                context.Result = new ForbidResult();
                break;
            case DomainException or ConcurrencyException or ValidationException:
                var message = context.Exception is ValidationException v
                    ? string.Join(" ", v.Errors.SelectMany(e => e.Value))
                    : context.Exception.Message;
                tempDataFactory.GetTempData(context.HttpContext)[FlashError] = message;
                var id = context.RouteData.Values["id"];
                var referer = context.HttpContext.Request.Headers.Referer.ToString();
                context.Result = Uri.TryCreate(referer, UriKind.Absolute, out var uri) && uri.Host == context.HttpContext.Request.Host.Host
                    ? new LocalRedirectResult(uri.PathAndQuery)
                    : id is not null
                        ? new RedirectToActionResult("Details", "Contracts", new { id })
                        : new RedirectToActionResult("Index", "Home", null);
                break;
            default:
                return;
        }

        context.ExceptionHandled = true;
    }
}
