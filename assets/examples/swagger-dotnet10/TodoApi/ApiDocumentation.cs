using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;

namespace TodoApi;

internal static class ApiDocumentation
{
    private const string Bearer = "Bearer";

    public static IServiceCollection AddApiDocumentation(this IServiceCollection services)
    {
        services.AddOpenApi("v1", options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = "Todo API";
                document.Info.Version = "v1";
                document.Info.Description = "Manage todos using a local Development JWT.";
                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes[Bearer] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT",
                    Description = "Paste a local test token. Writes require the TodoWriter role."
                };
                return Task.CompletedTask;
            });

            options.AddOperationTransformer(async (operation, context, cancellationToken) =>
            {
                var metadata = context.Description.ActionDescriptor.EndpointMetadata;
                var authorizations = metadata.OfType<IAuthorizeData>();
                if (!metadata.OfType<IAllowAnonymous>().Any() && authorizations.Any())
                {
                    operation.Security ??= [];
                    operation.Security.Add(new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference(Bearer, context.Document)] = []
                    });

                    operation.Responses ??= new OpenApiResponses();
                    var problemSchema = await context.GetOrCreateSchemaAsync(
                        typeof(ProblemDetails), cancellationToken: cancellationToken);
                    operation.Responses.TryAdd("401", ProblemResponse(
                        "A valid Bearer token is required.", problemSchema));
                    if (authorizations.Any(data => data.Policy == ApiAuthentication.TodoWriter))
                    {
                        operation.Responses.TryAdd("403", ProblemResponse(
                            "The authenticated caller lacks the TodoWriter role.", problemSchema));
                    }
                }

            });

            options.AddSchemaTransformer((schema, context, _) =>
            {
                if (context.JsonTypeInfo.Type == typeof(TodoInput))
                {
                    schema.Examples =
                    [
                        new JsonObject { ["title"] = "Learn Swagger UI", ["isComplete"] = false }
                    ];
                }

                return Task.CompletedTask;
            });
        });

        return services;
    }

    private static OpenApiResponse ProblemResponse(string description, IOpenApiSchema schema) => new()
    {
        Description = description,
        Content = new Dictionary<string, OpenApiMediaType>
        {
            ["application/problem+json"] = new OpenApiMediaType { Schema = schema }
        }
    };

    public static void MapApiDocumentation(this WebApplication app)
    {
        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi();
            app.UseSwaggerUI(options =>
            {
                options.DocumentTitle = "Todo API | Swagger UI";
                options.SwaggerEndpoint("../openapi/v1.json", "Todo API v1");
            });
        }
    }
}
