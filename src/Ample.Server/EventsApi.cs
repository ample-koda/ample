using Microsoft.AspNetCore.Http;

namespace Ample.Server;

/// <summary>
/// The server-sent events route (#2544, step 32). Routes.Declare keeps their registrations (the catalogue and openapi.json are made from those) and calls
/// these handlers.
/// </summary>
internal static class EventsApi
{
    /// <summary>The route /api/events. (GET /api/events)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <param name="events">The event bus.</param>
    /// <returns>A task that ends when the client goes away.</returns>
    internal static async Task Stream(ProjectSession s, HttpContext c, EventBus events)
    {
        c.Response.ContentType = "text/event-stream";
        await c.Response.WriteAsync(": connected\n\n", c.RequestAborted);
        await c.Response.Body.FlushAsync(c.RequestAborted);
        (System.Threading.Channels.ChannelReader<string> reader, IDisposable sub) = events.Subscribe();
        using (sub)
        {
            try
            {
                await foreach (string message in reader.ReadAllAsync(c.RequestAborted))
                {
                    await c.Response.WriteAsync(message, c.RequestAborted);
                    await c.Response.Body.FlushAsync(c.RequestAborted);
                }
            }
            catch (OperationCanceledException)
            {
                // The client went away.
            }
        }
    }
}
