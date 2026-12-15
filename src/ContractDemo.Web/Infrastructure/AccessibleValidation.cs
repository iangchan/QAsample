using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace ContractDemo.Web.Infrastructure;

/// <summary>
/// Ties each field's server-side error to the field, so a screen reader announces the error with
/// the field (spec UI-02). ASP.NET's own helpers only colour the field and show the message beside
/// it. These give the message an id, and mark a field that has an error with aria-invalid and an
/// aria-describedby pointing at its message. Fields without an error are left as they are.
/// </summary>
internal static class AccessibleValidation
{
    public static string FieldName(ViewContext viewContext, ModelExpression field) =>
        viewContext.ViewData.TemplateInfo.GetFullHtmlFieldName(field.Name);

    /// <summary>The id of a field's error message, e.g. "StartDate-error".</summary>
    public static string ErrorId(string fieldName) => $"{TagBuilder.CreateSanitizedId(fieldName, "_")}-error";

    public static bool HasErrors(ViewContext viewContext, string fieldName) =>
        viewContext.ViewData.ModelState.TryGetValue(fieldName, out var entry) && entry.Errors.Count > 0;
}

/// <summary>Marks an input, select or textarea whose value was refused (aria-invalid, aria-describedby).</summary>
[HtmlTargetElement("input", Attributes = ForAttribute)]
[HtmlTargetElement("select", Attributes = ForAttribute)]
[HtmlTargetElement("textarea", Attributes = ForAttribute)]
public sealed class InvalidFieldTagHelper : TagHelper
{
    private const string ForAttribute = "asp-for";

    /// <summary>After the built-in helpers for these elements (order -1000), which write the rest of the element.</summary>
    public override int Order => 1000;

    [HtmlAttributeName(ForAttribute)]
    public ModelExpression For { get; set; } = default!;

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = default!;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        var name = AccessibleValidation.FieldName(ViewContext, For);
        if (!AccessibleValidation.HasErrors(ViewContext, name))
        {
            return;
        }

        output.Attributes.SetAttribute("aria-invalid", "true");
        var errorId = AccessibleValidation.ErrorId(name);
        var existing = output.Attributes.TryGetAttribute("aria-describedby", out var attribute) ? attribute.Value?.ToString() : null;
        output.Attributes.SetAttribute("aria-describedby", string.IsNullOrWhiteSpace(existing) ? errorId : $"{existing} {errorId}");
    }
}

/// <summary>Gives a field's error message (asp-validation-for) the id its field points to.</summary>
[HtmlTargetElement("span", Attributes = ForAttribute)]
public sealed class ValidationMessageIdTagHelper : TagHelper
{
    private const string ForAttribute = "asp-validation-for";

    public override int Order => 1000;

    [HtmlAttributeName(ForAttribute)]
    public ModelExpression For { get; set; } = default!;

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = default!;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        if (!output.Attributes.ContainsName("id"))
        {
            output.Attributes.SetAttribute("id", AccessibleValidation.ErrorId(AccessibleValidation.FieldName(ViewContext, For)));
        }
    }
}
