using Microsoft.AspNetCore.OutputCaching;

sealed class ProductTagPolicy : IOutputCachePolicy
{
    public static string Tag(int id) => $"product:{id}";

    public ValueTask CacheRequestAsync(OutputCacheContext context, CancellationToken cancellationToken)
    {
        if (TryReadProductId(context, out var id))
        {
            context.Tags.Add(Tag(id));

            // Set the TTL before the endpoint starts writing its response.
            if (id == 3)
            {
                context.ResponseExpirationTimeSpan = TimeSpan.FromSeconds(4);
            }
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellationToken)
        => ValueTask.CompletedTask;

    public ValueTask ServeResponseAsync(OutputCacheContext context, CancellationToken cancellationToken)
        => ValueTask.CompletedTask;

    private static bool TryReadProductId(OutputCacheContext context, out int id)
        => int.TryParse(context.HttpContext.Request.RouteValues["id"]?.ToString(), out id);
}
