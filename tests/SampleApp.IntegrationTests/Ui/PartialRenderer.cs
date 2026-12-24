using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace SampleApp.IntegrationTests.Ui;

/// <summary>Renders a compiled Razor partial outside a request so each shared partial can be tested on its own.</summary>
internal static class PartialRenderer
{
    public sealed record Result(string Html, IReadOnlyList<string> SetCookies);

    public static async Task<Result> RenderAsync<TModel>(
        IServiceProvider rootServices,
        string viewPath,
        TModel model,
        Action<ITempDataDictionary>? configureTempData = null)
    {
        using var scope = rootServices.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.Scheme = "https";
        http.Request.Host = new HostString("localhost");

        var actionContext = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var engine = scope.ServiceProvider.GetRequiredService<IRazorViewEngine>();
        var found = engine.GetView(executingFilePath: null, viewPath: viewPath, isMainPage: false);
        found.EnsureSuccessful(originalLocations: null);

        var tempData = new TempDataDictionary(http, new NullTempDataProvider());
        configureTempData?.Invoke(tempData);
        var viewData = new ViewDataDictionary<TModel>(new Microsoft.AspNetCore.Mvc.ModelBinding.EmptyModelMetadataProvider(), new ModelStateDictionary())
        {
            Model = model,
        };

        await using var writer = new StringWriter();
        var viewContext = new ViewContext(actionContext, found.View, viewData, tempData, writer, new HtmlHelperOptions());
        await found.View.RenderAsync(viewContext);

        var cookies = http.Response.Headers.SetCookie.ToArray().Select(c => c ?? string.Empty).ToList();
        return new Result(writer.ToString(), cookies);
    }

    private sealed class NullTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
        }
    }
}
