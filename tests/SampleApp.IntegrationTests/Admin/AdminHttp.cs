using System.Net;
using SampleApp.IntegrationTests.Auth;

namespace SampleApp.IntegrationTests.Admin;

/// <summary>Small helpers shared by the admin screen tests.</summary>
internal static class AdminHttp
{
    public static async Task<HttpClient> SignedInAsync(this AuthAppFactory factory, string userName)
    {
        var client = factory.CreateHttpsClient();
        await client.SignInAsync(userName);
        return client;
    }

    /// <summary>Posts a form with a fresh antiforgery token taken from <paramref name="tokenPage"/>.</summary>
    public static async Task<HttpResponseMessage> PostFormAsync(this HttpClient client, string path, Dictionary<string, string>? form = null, string? tokenPage = null)
    {
        form ??= new Dictionary<string, string>();
        form["__RequestVerificationToken"] = await client.GetAntiforgeryTokenAsync(tokenPage ?? "/");
        return await client.PostAsync(path, new FormUrlEncodedContent(form));
    }

    /// <summary>Path of the Location header, whether the redirect was relative (MVC) or absolute (cookie middleware).</summary>
    public static string PathOf(this HttpResponseMessage response)
    {
        var location = response.Headers.Location!;
        return location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString;
    }

    public static bool IsAccessDenied(this HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.Redirect && response.PathOf() == "/Account/AccessDenied";
}
