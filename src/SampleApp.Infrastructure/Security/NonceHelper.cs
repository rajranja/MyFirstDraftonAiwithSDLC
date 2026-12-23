using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace SampleApp.Infrastructure.Security;

public static class NonceHelper
{
    /// <summary>Usage: <c>&lt;script nonce="@Html.ScriptWithNonce()"&gt;</c>.</summary>
    public static IHtmlContent ScriptWithNonce(this IHtmlHelper htmlHelper)
    {
        ArgumentNullException.ThrowIfNull(htmlHelper);
        return new HtmlString(CurrentContext.GetNonce(htmlHelper.ViewContext.HttpContext));
    }

    /// <summary>For code with no <see cref="IHtmlHelper"/>. Spelling kept as in the organisation reference.</summary>
    public static HtmlString GetNounce() => new(CurrentContext.GetNonce());
}
