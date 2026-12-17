namespace ContractDemo.Domain;

/// <summary>Stable machine-readable error codes (spec API-02).</summary>
public static class ErrorCodes
{
    public const string Validation = "validation.failed";
    public const string InvalidTransition = "contract.invalid_transition";
    public const string SeparationOfDuties = "contract.separation_of_duties";
    public const string AlreadyDecided = "contract.already_decided";
    public const string EndDatePassed = "contract.end_date_passed";
    public const string RenewalNotAllowed = "contract.renewal_not_allowed";
    public const string NotFound = "resource.not_found";
    public const string Forbidden = "auth.forbidden";
    public const string ConcurrencyConflict = "resource.modified";
    public const string PreconditionRequired = "resource.precondition_required";
    public const string InvalidCredentials = "auth.invalid_credentials";
    public const string LastAdmin = "user.last_admin";
    public const string SelfModification = "user.self_modification";
    public const string DemoAccount = "user.demo_account";

    // Errors the web framework produces itself (no token, unknown path, wrong content type, …).
    public const string Unauthenticated = "auth.unauthenticated";
    public const string MethodNotAllowed = "request.method_not_allowed";
    public const string NotAcceptable = "request.not_acceptable";
    public const string UnsupportedMediaType = "request.unsupported_media_type";
    public const string RequestFailed = "request.failed";
    public const string ServerError = "server.error";
}

/// <summary>A business rule was violated (HTTP 409).</summary>
public class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>One or more fields failed validation (HTTP 400). Carries every failure at once (CT-06).</summary>
public class ValidationException : Exception
{
    public ValidationException(IReadOnlyDictionary<string, string[]> errors)
        : base("One or more fields are invalid.")
    {
        Errors = errors;
    }

    public ValidationException(string field, string message)
        : this(new Dictionary<string, string[]> { [field] = [message] })
    {
    }

    public IReadOnlyDictionary<string, string[]> Errors { get; }
}

/// <summary>Collects field errors so validation can report all of them together.</summary>
public sealed class ValidationErrors
{
    private readonly Dictionary<string, List<string>> _errors = new(StringComparer.Ordinal);

    public bool Any => _errors.Count > 0;

    public void Add(string field, string message)
    {
        if (!_errors.TryGetValue(field, out var list))
        {
            list = [];
            _errors[field] = list;
        }

        list.Add(message);
    }

    public void ThrowIfAny()
    {
        if (Any)
        {
            throw new ValidationException(_errors.ToDictionary(e => e.Key, e => e.Value.ToArray(), StringComparer.Ordinal));
        }
    }
}
