using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace KLaniBot.Transport;

// Use case: the node server, the pairing master and the local diagnostics server start their web application here.
// The slim and default ASP.NET builders watch the working directory with all its subdirectories for appsettings.json.
// A login service starts in "/", so that watch covered the whole disk: one renamed directory with circular links
// made it list paths without end until memory ran out. This builder reads no settings files and watches nothing.
public static class ServerApplicationBuilder
{
    public static WebApplicationBuilder Create()
    {
        WebApplicationBuilder builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore();
        builder.Services.AddRoutingCore();
        builder.Logging.ClearProviders();

        return builder;
    }
}
