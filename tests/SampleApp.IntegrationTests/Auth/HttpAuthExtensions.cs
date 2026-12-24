using System.Net;
using System.Text.RegularExpressions;

namespace SampleApp.IntegrationTests.Auth;

internal static class HttpAuthExtensions
{
    public static async Task<string> GetAntiforgeryTokenAsync(this HttpClient client, string path = "/Account/Login")
    {
        var html = await client.GetStringAsync(path);
        var match = Regex.Match(html, "<input[^>]*name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        return match.Success ? WebUtility.HtmlDecode(match.Groups[1].Value) : throw new InvalidOperationException($"No antiforgery token on {path}.");
    }

    public static async Task<HttpResponseMessage> PostLoginAsync(this HttpClient client, string userName, string password, string? returnUrl = null)
    {
        var token = await client.GetAntiforgeryTokenAsync();
        var form = new Dictionary<string, string>
        {
            ["UserName"] = userName,
            ["Password"] = password,
            ["__RequestVerificationToken"] = token,
        };
        if (returnUrl is not null)
        {
            form["ReturnUrl"] = returnUrl;
        }

        return await client.PostAsync("/Account/Login", new FormUrlEncodedContent(form));
    }

    /// <summary>Signs in and asserts that it worked, so later steps can rely on the cookie.</summary>
    public static async Task SignInAsync(this HttpClient client, string userName, string password = AuthAppFactory.Password)
    {
        var response = await client.PostLoginAsync(userName, password);
        if (response.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException($"Sign-in as a test user failed with {(int)response.StatusCode}.");
        }
    }

    public static async Task<string?> LoginErrorAsync(this HttpResponseMessage response)
    {
        var html = await response.Content.ReadAsStringAsync();
        var match = Regex.Match(html, "validation-summary-errors[^>]*>.*?<li>(.*?)</li>", RegexOptions.Singleline);
        return match.Success ? WebUtility.HtmlDecode(match.Groups[1].Value.Trim()) : null;
    }

    public static IReadOnlyList<string> SetCookies(this HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values) ? values.ToList() : new List<string>();

    public static HttpRequestMessage Json(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("Accept", "application/json");
        return request;
    }

    public static HttpRequestMessage Html(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("Accept", "text/html,application/xhtml+xml");
        return request;
    }
}
