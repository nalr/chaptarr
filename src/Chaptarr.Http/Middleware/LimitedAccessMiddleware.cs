using System.Threading.Tasks;
using Chaptarr.Http.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using NzbDrone.Core.Authentication;

namespace Chaptarr.Http.Middleware
{
    /// <summary>
    /// Refuses everything a limited user has not explicitly been given. Must run after authorization.
    /// </summary>
    public class LimitedAccessMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly IUserAccessService _userAccessService;

        public LimitedAccessMiddleware(RequestDelegate next, IUserAccessService userAccessService)
        {
            _next = next;
            _userAccessService = userAccessService;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            if (_userAccessService.IsLimited(context.User))
            {
                context.Items[LimitedAccessPolicy.LimitedUserItem] = true;

                var endpoint = context.GetEndpoint();

                if (endpoint != null &&
                    endpoint.Metadata.GetMetadata<IAllowAnonymous>() == null &&
                    !LimitedAccessPolicy.IsAllowed(context.Request.Method, endpoint))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsJsonAsync(new { message = "Your account is limited. Ask an administrator to do this." });

                    return;
                }
            }

            await _next(context);
        }
    }
}
