using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace GrifballWebApp.Server;

/// <summary>
/// The OpenAPI document asks for a token on the operations that require sign-in ([Authorize] and no [AllowAnonymous],
/// the action's or its controller's), not on every one. There is no fallback authorization policy, so the others are public.
/// </summary>
public sealed class BearerSecurityOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var metadata = context.ApiDescription.ActionDescriptor.EndpointMetadata;
        if (!metadata.OfType<IAuthorizeData>().Any() || metadata.OfType<IAllowAnonymous>().Any())
            return;

        // The name is case-sensitive: one the document doesn't define is written as {}, no sign-in needed.
        operation.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", context.Document)] = [] }];
    }
}
