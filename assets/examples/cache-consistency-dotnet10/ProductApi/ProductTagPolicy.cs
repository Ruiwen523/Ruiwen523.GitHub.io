using Microsoft.AspNetCore.OutputCaching;

internal sealed class ProductTagPolicy : IOutputCachePolicy
{
    public static string Tag(int id) => $"product:{id}";

    public ValueTask CacheRequestAsync(OutputCacheContext context, CancellationToken cancellationToken)
    {
        if (int.TryParse(context.HttpContext.Request.RouteValues["id"]?.ToString(), out var id))
        {
            context.Tags.Add(Tag(id));
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellationToken)
        => ValueTask.CompletedTask;

    public ValueTask ServeResponseAsync(OutputCacheContext context, CancellationToken cancellationToken)
        => ValueTask.CompletedTask;
}
