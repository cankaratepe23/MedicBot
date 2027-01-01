namespace MedicBot.Harness;

/// <summary>An answer that claims a length it does not have, like a file that is far too large to send in a test.</summary>
internal sealed class ClaimedLengthResult(IResult inner, long length) : IResult
{
    public Task ExecuteAsync(HttpContext context)
    {
        context.Response.ContentLength = length;
        return inner.ExecuteAsync(context);
    }
}

internal static class ClaimedLengthExtensions
{
    public static IResult WithLength(this IResult result, long length) => new ClaimedLengthResult(result, length);
}
