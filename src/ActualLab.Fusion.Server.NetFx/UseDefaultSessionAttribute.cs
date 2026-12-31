using System.Net.Http;
using System.Web.Http.Controllers;
using System.Web.Http.Filters;
using ActualLab.Fusion.Authentication;

namespace ActualLab.Fusion.Server;

/// <summary>
/// A Web API action filter that replaces default sessions in
/// <see cref="ISessionCommand"/> arguments with the resolved session.
/// </summary>
public sealed class UseDefaultSessionAttribute : ActionFilterAttribute
{
    public override void OnActionExecuting(HttpActionContext actionContext)
    {
        if (actionContext.Request.Method != HttpMethod.Post)
            return;
        foreach (var (_, argument) in actionContext.ActionArguments) {
            if (argument is ISessionCommand command && command.Session.IsDefault()) {
                // GetAppServices returns the root resolver, which never has a session
                var services = actionContext.Request.GetDependencyScope();
                var sessionResolver = services.GetRequiredService<ISessionResolver>();
                command.UseDefaultSession(sessionResolver);
            }
        }
    }
}
