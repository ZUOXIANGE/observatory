using ServiceScan.SourceGenerator;

namespace Observatory.Api.Infrastructure.Endpoints;

public static partial class EndpointRegistration
{
    [ScanForTypes(AssignableTo = typeof(IEndpoint), Handler = nameof(IEndpoint.MapEndpoint))]
    public static partial IEndpointRouteBuilder MapEndpoints(this IEndpointRouteBuilder app);
}
