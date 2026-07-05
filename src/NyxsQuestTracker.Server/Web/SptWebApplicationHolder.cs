using System.Threading;
using Microsoft.AspNetCore.Builder;

namespace NyxsQuestTracker.Server.Web;

// SPT does not pass WebApplication to mods directly; the capture patch stores it here once built.
internal static class SptWebApplicationHolder
{
    private static WebApplication? s_instance;

    public static WebApplication? Instance => Volatile.Read(ref s_instance);

    public static bool TrySet(WebApplication app)
    {
        return Interlocked.CompareExchange(ref s_instance, app, null) is null;
    }
}
