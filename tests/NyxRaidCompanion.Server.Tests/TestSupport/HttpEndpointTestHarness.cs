using System;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace NyxRaidCompanion.Server.Tests.TestSupport;

internal static class HttpEndpointTestHarness
{
    internal static DefaultHttpContext CreateGetContext(IServiceProvider? services = null, string? queryString = null)
        => CreateHttpContext(services, HttpMethods.Get, "", queryString);

    internal static DefaultHttpContext CreateJsonPostContext(IServiceProvider services, string json)
        => CreateHttpContext(services, HttpMethods.Post, "", bodyJson: json);

    internal static DefaultHttpContext CreateHttpContext(
        IServiceProvider? services,
        string method,
        string path,
        string? queryString = null,
        string? bodyJson = null)
    {
        var context = new DefaultHttpContext();
        if (services is not null)
        {
            context.RequestServices = services;
        }

        context.Request.Method = method;
        context.Request.Path = path;
        if (!string.IsNullOrEmpty(queryString))
        {
            context.Request.QueryString = new QueryString(queryString);
        }

        if (bodyJson is not null)
        {
            var bytes = Encoding.UTF8.GetBytes(bodyJson);
            SetJsonBody(context, bytes, bytes.Length);
        }

        context.Response.Body = new MemoryStream();
        return context;
    }

    internal static JsonDocument ReadResponseJson(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return JsonDocument.Parse(context.Response.Body);
    }

    internal static DefaultHttpContext CreateJsonPostContext(byte[] body, long? contentLength)
    {
        var context = CreateHttpContext(null, HttpMethods.Post, "");
        SetJsonBody(context, body, contentLength);
        return context;
    }

    private static void SetJsonBody(HttpContext context, byte[] body, long? contentLength)
    {
        context.Request.ContentType = "application/json";
        context.Request.ContentLength = contentLength;
        context.Request.Body = new MemoryStream(body);
    }

    internal static string ReadResponseBody(HttpContext context)
    {
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body, Encoding.UTF8, leaveOpen: true);
        return reader.ReadToEnd();
    }
}
