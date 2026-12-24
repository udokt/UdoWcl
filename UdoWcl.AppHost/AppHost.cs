var builder = DistributedApplication.CreateBuilder(args);

var db = builder.AddConnectionString("udowcldb");

var apiService = builder.AddProject<Projects.UdoWcl_ApiService>("apiservice")
    .WithHttpHealthCheck("/health")
    .WithReference(db)
    .WaitFor(db);

// The apps read these per-server URLs from configuration (environment variables on the servers);
// locally they point at the Aspire-run projects, so development never calls the production API.
var apiEndpoint = PreferHttps(apiService);

var web = builder.AddProject<Projects.UdoWcl_Web>("webfrontend")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(apiService)
    .WithEnvironment("ApiBaseUrl", apiEndpoint)
    .WaitFor(apiService);

builder.AddProject<Projects.UdoWcl_Site>("site")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(apiService)
    .WithEnvironment("ApiBaseUrl", apiEndpoint)
    .WaitFor(apiService);

apiService
    .WithEnvironment("ApiBaseUrl", apiEndpoint)
    .WithEnvironment("WebBaseUrl", PreferHttps(web));

builder.Build().Run();

static EndpointReference PreferHttps<T>(IResourceBuilder<T> resource) where T : IResourceWithEndpoints
{
    var https = resource.GetEndpoint("https");
    return https.Exists ? https : resource.GetEndpoint("http");
}
