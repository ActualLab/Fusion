#if !NETFRAMEWORK
using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;

namespace ActualLab.Fusion.Tests.Server;

public static class ModelBindingTestExt
{
    public static async Task<ModelBindingResult> Bind<TModel>(
        this IModelBinder binder, string modelName, string queryString)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.QueryString = new QueryString(queryString);
        var actionContext = new ActionContext(
            httpContext,
            new RouteData(),
            new ActionDescriptor(),
            new ModelStateDictionary());
        var valueProvider = new QueryStringValueProvider(
            BindingSource.Query,
            httpContext.Request.Query,
            CultureInfo.InvariantCulture);
        var bindingContext = DefaultModelBindingContext.CreateBindingContext(
            actionContext,
            valueProvider,
            new EmptyModelMetadataProvider().GetMetadataForType(typeof(TModel)),
            bindingInfo: null,
            modelName);
        await binder.BindModelAsync(bindingContext);
        return bindingContext.Result;
    }
}
#endif
