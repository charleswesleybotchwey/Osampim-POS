using Microsoft.AspNetCore.Http;

namespace Osampim.Shared.Results;

public static class ResultExtensions
{
    /// <summary>Maps a Result to an HTTP response using RFC 7807 problem details for failures.</summary>
    public static IResult ToHttp(this Result result, Func<IResult>? onSuccess = null)
        => result.IsSuccess ? (onSuccess?.Invoke() ?? Microsoft.AspNetCore.Http.Results.NoContent()) : Problem(result.Error);

    public static IResult ToHttp<T>(this Result<T> result, Func<T, IResult>? onSuccess = null)
        => result.IsSuccess ? (onSuccess?.Invoke(result.Value) ?? Microsoft.AspNetCore.Http.Results.Ok(result.Value)) : Problem(result.Error);

    private static IResult Problem(Error error)
    {
        var status = error.Code switch
        {
            "not_found" => StatusCodes.Status404NotFound,
            "validation" => StatusCodes.Status400BadRequest,
            "conflict" => StatusCodes.Status409Conflict,
            "forbidden" => StatusCodes.Status403Forbidden,
            "unauthorized" => StatusCodes.Status401Unauthorized,
            _ => StatusCodes.Status400BadRequest
        };
        return Microsoft.AspNetCore.Http.Results.Problem(detail: error.Message, statusCode: status, title: error.Code,
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
    }
}
