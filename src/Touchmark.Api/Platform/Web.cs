using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace Touchmark.Api.Platform;

public static class Web
{
    public static Person Me(this HttpContext http) => (Person)http.Items["me"]!;
    public static T Needs<T>(this T b, string permission) where T : IEndpointConventionBuilder { b.WithMetadata(new Needs(permission)); return b; }
    public static T IsOpen<T>(this T b) where T : IEndpointConventionBuilder { b.WithMetadata(new Open()); return b; }

    public static void UseTouchmark(this WebApplication app)
    {
        app.Use(async (http, next) =>
        {
            var h = http.Response.Headers;
            h.XContentTypeOptions = "nosniff"; h.XFrameOptions = "DENY"; h["Referrer-Policy"] = "same-origin"; h.CacheControl = "no-store";
            h.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'"; h["Cross-Origin-Resource-Policy"] = "same-origin"; h.StrictTransportSecurity = "max-age=63072000; includeSubDomains";
            try { await next(); }
            catch (Exception e) when (!http.Response.HasStarted)
            {
                var (status, code, title, detail) = e switch
                {
                    Problem p => (p.Status, p.Code, p.Title, p.Detail),
                    BadHttpRequestException b => (b.StatusCode, "BAD_REQUEST", b.StatusCode == 413 ? "This file is larger than 15 MB." : "The request could not be understood.", null),
                    JsonException => (400, "BAD_REQUEST", "The request could not be understood.", null),
                    Npgsql.PostgresException { SqlState: "23514" or "23505" or "23503" } x => (409, "REFUSED_BY_DATABASE", "The database refused this change, because it breaks a rule.", x.ConstraintName),
                    _ => (500, "UNEXPECTED", "Something unexpected happened. Nothing was changed.", (string?)null),
                };
                var reference = Convert.ToHexString(Guid.NewGuid().ToByteArray().AsSpan(0, 3));
                if (status == 500) app.Logger.LogError(e, "Reference {Reference}", reference);
                http.Response.StatusCode = status;
                await http.Response.WriteAsJsonAsync(new { type = "/problems/" + code.ToLowerInvariant().Replace('_', '-'), title, detail, status, code, reference }, Json.Options, "application/problem+json");
            }
        });
        app.UseRouting();
        app.UseRateLimiter();
        app.Use(async (http, next) =>
        {
            var end = http.GetEndpoint();
            if (end is null) throw Problem.NotFound("This address");
            // A form on another site cannot send this header, and cookies are SameSite as well.
            if (!HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method) && http.Request.Headers["X-Touchmark"] != "1") throw new Problem(403, "FOREIGN_REQUEST", "This request did not come from Touchmark.");
            if (end.Metadata.GetMetadata<Open>() is null)
            {
                var me = await http.RequestServices.GetRequiredService<Sessions>().Find(http) ?? throw new Problem(401, "SIGN_IN", "Please sign in.");
                var needs = end.Metadata.GetMetadata<Needs>() ?? throw new InvalidOperationException("Endpoint without a permission: " + end.DisplayName);
                if (!Can.For(me.Role).Contains(needs.Permission)) throw Problem.Refused($"Your role, {Modules.InvoiceService.RoleName(me.Role)}, cannot do this.");
                http.Items["me"] = me;
            }
            await next();
        });
    }
}
