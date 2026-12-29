using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NzbDrone.Core.Authentication;
using NzbDrone.Core.Configuration;

namespace Chaptarr.Http.Authentication
{
    public class ApiKeyAuthenticationOptions : AuthenticationSchemeOptions
    {
        public const string DefaultScheme = "API Key";

        public string Scheme => DefaultScheme;
        public string AuthenticationType = DefaultScheme;

        public string HeaderName { get; set; }
        public string QueryName { get; set; }
    }

    public class ApiKeyAuthenticationHandler : AuthenticationHandler<ApiKeyAuthenticationOptions>
    {
        private readonly string _apiKey;
        private readonly byte[] _apiKeyBytes;
        private readonly IConfigFileProvider _config;

        public ApiKeyAuthenticationHandler(IOptionsMonitor<ApiKeyAuthenticationOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder,
            IConfigFileProvider config)
            : base(options, logger, encoder)
        {
            _config = config;
            _apiKey = config.ApiKey;
            _apiKeyBytes = Encoding.UTF8.GetBytes(_apiKey ?? string.Empty);
        }

        private string ParseApiKey()
        {
            // Prefer header-based secrets over query string (URLs are easier to leak via logs/history/proxies).
            if (Request.Headers.TryGetValue(Options.HeaderName, out var headerValue))
            {
                var apiKey = headerValue.FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(apiKey))
                {
                    return apiKey;
                }
            }

            if (Request.Headers.TryGetValue("Authorization", out var authorizationValue))
            {
                var authorization = authorizationValue.FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(authorization))
                {
                    const string bearerPrefix = "Bearer ";
                    if (authorization.StartsWith(bearerPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        var token = authorization.Substring(bearerPrefix.Length).Trim();
                        if (!string.IsNullOrWhiteSpace(token))
                        {
                            return token;
                        }
                    }
                }
            }

            // Backward compatible: query-string token support.
            if (Request.Query.TryGetValue(Options.QueryName, out var queryValue))
            {
                return queryValue.FirstOrDefault();
            }

            return null;
        }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var providedApiKey = ParseApiKey();

            if (string.IsNullOrWhiteSpace(providedApiKey))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var providedBytes = Encoding.UTF8.GetBytes(providedApiKey);
            if (providedBytes.Length == _apiKeyBytes.Length &&
                CryptographicOperations.FixedTimeEquals(providedBytes, _apiKeyBytes))
            {
                var claims = new List<Claim>
                {
                    new Claim("ApiKey", "true")
                };

                var identity = new ClaimsIdentity(claims, Options.AuthenticationType);
                var identities = new List<ClaimsIdentity> { identity };
                var principal = new ClaimsPrincipal(identities);
                var ticket = new AuthenticationTicket(principal, Options.Scheme);

                return Task.FromResult(AuthenticateResult.Success(ticket));
            }

            return Task.FromResult(AuthenticatePlexUser(providedApiKey));
        }

        private AuthenticateResult AuthenticatePlexUser(string providedApiKey)
        {
            // Personal keys belong to Plex sign-in and stop working when it is turned off.
            if (_config.AuthenticationMethod != AuthenticationType.Plex)
            {
                return AuthenticateResult.NoResult();
            }

            var user = Context.RequestServices?.GetService<IPlexUserService>()?.FindApprovedByApiKey(providedApiKey);
            if (user == null)
            {
                return AuthenticateResult.NoResult();
            }

            // No role claim: the role is looked up per request, so a change applies immediately.
            var claims = new List<Claim>
            {
                new Claim("ApiKey", "true"),
                new Claim("user", user.Name ?? string.Empty),
                new Claim("identifier", user.Id.ToString(CultureInfo.InvariantCulture)),
                new Claim("AuthType", AuthenticationType.Plex.ToString()),
                new Claim(UserAccessService.PlexMemberClaim, "true")
            };

            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Options.AuthenticationType, "user", "identifier"));

            return AuthenticateResult.Success(new AuthenticationTicket(principal, Options.Scheme));
        }

        protected override Task HandleChallengeAsync(AuthenticationProperties properties)
        {
            Response.StatusCode = 401;
            return Task.CompletedTask;
        }

        protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
        {
            Response.StatusCode = 403;
            return Task.CompletedTask;
        }
    }
}
