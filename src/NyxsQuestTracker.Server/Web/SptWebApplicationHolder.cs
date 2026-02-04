using System.Threading;
using Microsoft.AspNetCore.Builder;

namespace NyxsQuestTracker.Server.Web;

/// <summary>
/// Stores the ASP.NET <see cref="WebApplication"/> instance once it is built.
/// We use this as a reliable integration point because SPT does not provide the WebApplication directly to mods.
/// </summary>
internal static class SptWebApplicationHolder
{
    private static WebApplication? s_instance;

    public static WebApplication? Instance => Volatile.Read(ref s_instance);

    public static bool TrySet(WebApplication app)
    {
        return Interlocked.CompareExchange(ref s_instance, app, null) is null;
    }
}
