using ContractDemo.Application;
using ContractDemo.Domain;
using ContractDemo.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ContractDemo.Web.Controllers;

/// <summary>Base for MVC controllers: cookie authentication, antiforgery (global filter), flash messages.</summary>
[Authorize]
[TypeFilter(typeof(MvcExceptionFilter))]
public abstract class WebControllerBase : Controller
{
    protected Actor Actor => HttpContext.CurrentActor();

    protected void FlashSuccess(string message) => TempData[MvcExceptionFilter.FlashSuccess] = message;

    /// <summary>Copies field errors from a Domain validation failure into ModelState, under the form's field names.</summary>
    protected static void AddErrors(ModelStateDictionary modelState, ValidationException ex, string prefix = "")
    {
        foreach (var (field, messages) in ex.Errors)
        {
            foreach (var message in messages)
            {
                modelState.AddModelError(prefix + field, message);
            }
        }
    }
}
