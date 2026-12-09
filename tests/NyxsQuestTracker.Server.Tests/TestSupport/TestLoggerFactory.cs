using System.Reflection;
using SPTarkov.Common.Models.Logging;

namespace NyxsQuestTracker.Server.Tests.TestSupport;

internal static class TestLoggerFactory
{
    internal static ISptLogger<T> Create<T>() where T : class
        => DispatchProxy.Create<ISptLogger<T>, NoopLoggerProxy>();

    internal static ISptLogger<T> CreateThrowing<T>() where T : class
        => DispatchProxy.Create<ISptLogger<T>, ThrowingLoggerProxy>();

#pragma warning disable CA1852 // DispatchProxy requires an unsealed proxy base type.
    private class NoopLoggerProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.ReturnType != typeof(void) && targetMethod?.ReturnType.IsValueType == true
                ? Activator.CreateInstance(targetMethod.ReturnType)
                : null;
    }

    private class ThrowingLoggerProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => throw new InvalidOperationException("logger unavailable");
    }
#pragma warning restore CA1852
}
