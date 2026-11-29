namespace Observatory.Api.Contracts;

public static class BusinessCodes
{
    public const string Ok = "OK";
    public const string InvalidRequest = "COMMON_400";
    public const string Unauthorized = "AUTH_401";
    public const string AccountLocked = "AUTH_423";
    public const string Forbidden = "AUTH_403";
    public const string TenantForbidden = "TENANT_403";
    public const string NotFound = "COMMON_404";
    public const string Conflict = "COMMON_409";
    public const string RateLimited = "COMMON_429";
    public const string QueryRejected = "QUERY_422";
    public const string QueryShapeRequired = "QUERY_400";
    public const string InternalError = "COMMON_500";
}

public sealed record OperationResult<T>(bool IsSuccess, string Code, string Message, T? Value)
{
    public static OperationResult<T> Success(T value, string message = "ok") =>
        new(true, BusinessCodes.Ok, message, value);

    public static OperationResult<T> Failure(string code, string message) =>
        new(false, code, message, default);

    public static OperationResult<T> Failure(string code, string message, T value) =>
        new(false, code, message, value);
}

public sealed record ApiEnvelope<T>(string Code, string Msg, T? Data)
{
    public static ApiEnvelope<T> From(OperationResult<T> result) =>
        new(result.Code, result.Message, result.Value);
}

