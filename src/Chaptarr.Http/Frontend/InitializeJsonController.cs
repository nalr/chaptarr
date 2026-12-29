using System.Globalization;
using Chaptarr.Http.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Common;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Authentication;
using NzbDrone.Core.Configuration;

namespace Chaptarr.Http.Frontend
{
    [Authorize(Policy = "UI")]
    [ApiController]
    [ApiExplorerSettings(IgnoreApi = true)]
    public class InitializeJsonController : Controller
    {
        private readonly IConfigFileProvider _configFileProvider;
        private readonly IPlexUserService _plexUserService;
        private readonly IUserAccessService _userAccessService;

        public InitializeJsonController(IConfigFileProvider configFileProvider,
                                        IPlexUserService plexUserService,
                                        IUserAccessService userAccessService)
        {
            _configFileProvider = configFileProvider;
            _plexUserService = plexUserService;
            _userAccessService = userAccessService;
        }

        [HttpGet("/initialize.json")]
        public IActionResult Index()
        {
            Response.Headers.DisableCache();

            var urlBase = _configFileProvider.UrlBase;
            var plexUserId = _userAccessService.GetPlexUserId(User);

            // Everyone but the owner gets a key of their own, so blocking them also ends API access.
            var apiKey = plexUserId.HasValue ? _plexUserService.GetApiKey(plexUserId.Value) : _configFileProvider.ApiKey;

            if (plexUserId.HasValue && apiKey == null)
            {
                return Unauthorized();
            }

            var model = new InitializeJsonResource
            {
                ApiRoot = $"{urlBase}/api/v1",
                ApiKey = apiKey,
                Role = _userAccessService.IsLimited(User) ? "limited" : "admin",
                Release = BuildInfo.Release,
                Version = BuildInfo.Version.ToString(),
                BuildTime = BuildInfo.BuildDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                InstanceName = _configFileProvider.InstanceName,
                Theme = _configFileProvider.Theme,
                Branch = _configFileProvider.Branch.ToLowerInvariant(),
                UserHash = HashUtil.AnonymousToken(),
                UrlBase = urlBase,
                IsProduction = RuntimeInfo.IsProduction
            };

            return new JsonResult(model);
        }

        private sealed class InitializeJsonResource
        {
            public string ApiRoot { get; set; }
            public string ApiKey { get; set; }
            public string Role { get; set; }
            public string Release { get; set; }
            public string Version { get; set; }
            public string BuildTime { get; set; }
            public string InstanceName { get; set; }
            public string Theme { get; set; }
            public string Branch { get; set; }
            public string UserHash { get; set; }
            public string UrlBase { get; set; }
            public bool IsProduction { get; set; }
        }
    }
}
