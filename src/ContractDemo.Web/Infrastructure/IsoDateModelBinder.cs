using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ContractDemo.Web.Infrastructure;

/// <summary>
/// Binds <see cref="DateOnly"/> form and query values as <c>yyyy-MM-dd</c> only (UI-06). The default
/// binder parses whatever the culture allows, so "01/02/2027" became 2 January without a word, whatever
/// the user meant. Anything else is a field error, so the form is shown again with the value kept.
/// JSON bodies (the REST API) are bound by the JSON serializer, which is ISO 8601 already.
/// </summary>
public sealed class IsoDateModelBinder : IModelBinder
{
    public const string Format = "yyyy-MM-dd";
    public const string FormatMessage = "Enter the date as YYYY-MM-DD, for example 2026-12-13.";

    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        var name = bindingContext.ModelName;
        var value = bindingContext.ValueProvider.GetValue(name);
        if (value == ValueProviderResult.None)
        {
            return Task.CompletedTask;
        }

        bindingContext.ModelState.SetModelValue(name, value);
        var text = value.FirstValue?.Trim();
        var nullable = bindingContext.ModelType == typeof(DateOnly?);

        if (string.IsNullOrEmpty(text))
        {
            if (nullable)
            {
                bindingContext.Result = ModelBindingResult.Success(null);
            }
            else
            {
                var field = bindingContext.ModelMetadata.DisplayName ?? name;
                bindingContext.ModelState.TryAddModelError(name, $"The {field} field is required.");
            }

            return Task.CompletedTask;
        }

        if (DateOnly.TryParseExact(text, Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            bindingContext.Result = ModelBindingResult.Success(date);
        }
        else
        {
            bindingContext.ModelState.TryAddModelError(name, FormatMessage);
        }

        return Task.CompletedTask;
    }
}

/// <summary>Uses <see cref="IsoDateModelBinder"/> for every <see cref="DateOnly"/> and <see cref="Nullable{DateOnly}"/>.</summary>
public sealed class IsoDateModelBinderProvider : IModelBinderProvider
{
    private static readonly IsoDateModelBinder Binder = new();

    public IModelBinder? GetBinder(ModelBinderProviderContext context) =>
        context.Metadata.ModelType == typeof(DateOnly) || context.Metadata.ModelType == typeof(DateOnly?) ? Binder : null;
}
