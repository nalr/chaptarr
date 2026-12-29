using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Chaptarr.Http.Frontend.Mappers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Chaptarr.Http.Authentication
{
    /// <summary>
    /// Everything a limited user may reach. Anything not listed is refused, including endpoints added later.
    /// </summary>
    public static class LimitedAccessPolicy
    {
        public const string LimitedUserItem = "ChaptarrLimitedUser";

        private static readonly Regex ParameterRegex = new Regex(@"\{[^}]*\}", RegexOptions.Compiled);

        // Route parameters are written as {}.
        public static readonly IReadOnlySet<string> AllowedRoutes = new HashSet<string>(StringComparer.Ordinal)
        {
            // Application shell. Files are checked again by mapper type.
            "GET ",
            "GET {}",
            "GET initialize.json",
            "GET api",
            "GET api/v1/config/ui",
            "GET api/v1/customfilter",
            "GET api/v1/indexerflag",
            "GET api/v1/language",
            "GET api/v1/language/{}",
            "GET api/v1/localization",
            "GET api/v1/system/status",
            "GET api/v1/tag",

            // Live updates. Messages are filtered per connection.
            "GET signalr/messages",
            "POST signalr/messages",
            "DELETE signalr/messages",
            "POST signalr/messages/negotiate",

            // Browse
            "GET api/v1/author",
            "GET api/v1/author/{}",
            "GET api/v1/author/{}/size/{}",
            "GET api/v1/book",
            "GET api/v1/book/buckets",
            "GET api/v1/book/ids",
            "GET api/v1/book/paged",
            "GET api/v1/book/shelf",
            "GET api/v1/book/shelf/authors",
            "GET api/v1/book/{}",
            "GET api/v1/book/{}/overview",
            "GET api/v1/book/{}/siblings",
            "GET api/v1/bookfile",
            "GET api/v1/bookfile/{}",
            "GET api/v1/calendar",
            "GET api/v1/calendar/{}",
            "GET api/v1/edition",
            "GET api/v1/library/search",
            "GET api/v1/mediacover/author/{}/{}",
            "GET api/v1/mediacover/book/{}/{}",
            "GET api/v1/mediacover/books/{}/{}",
            "GET api/v1/mediacover/{}/{}",
            "GET api/v1/queue",
            "GET api/v1/queue/details",
            "GET api/v1/queue/status",
            "GET api/v1/series",
            "GET api/v1/series/{}",
            "GET api/v1/series/{}/narrators",
            "GET api/v1/series/{}/variants",
            "GET api/v1/wanted/cutoff",
            "GET api/v1/wanted/cutoff/{}",
            "GET api/v1/wanted/missing",
            "GET api/v1/wanted/missing/{}",
            "GET feed/v1/calendar/chaptarr.ics",
            "GET feed/v1/calendar/readarr.ics",

            // Search for and add authors and books. The writes also carry [LimitedAdd].
            // Adding a series is left out: it stops monitoring the other books of its authors.
            "GET api/v1/author/lookup",
            "GET api/v1/book/lookup",
            "GET api/v1/metadataprofile",
            "GET api/v1/metadataprofile/{}",
            "GET api/v1/qualityprofile",
            "GET api/v1/qualityprofile/{}",
            "GET api/v1/rootfolder",
            "GET api/v1/search",
            "GET api/v1/series/lookup",
            "POST api/v1/author/import",
            "POST api/v1/book"
        };

        public static bool IsAllowed(string method, Endpoint endpoint)
        {
            return endpoint is RouteEndpoint route && AllowedRoutes.Contains(GetKey(method, route.RoutePattern.RawText));
        }

        /// <summary>
        /// Backups and logs are served by the same catch-all route as the application itself.
        /// </summary>
        public static bool IsAllowed(IMapHttpRequestsToDisk mapper)
        {
            return mapper is HtmlMapperBase or StaticResourceMapper or MediaCoverMapper or MediaCoverProxyMapper or
                FaviconMapper or ManifestMapper or BrowserConfig or RobotsTxtMapper;
        }

        public static string GetKey(string method, string routeTemplate)
        {
            var verb = HttpMethods.IsHead(method) ? HttpMethods.Get : method.ToUpperInvariant();

            return $"{verb} {ParameterRegex.Replace(routeTemplate ?? string.Empty, "{}").Trim('/').ToLowerInvariant()}";
        }

        public static bool IsLimitedUser(this HttpContext context)
        {
            return context?.Items.ContainsKey(LimitedUserItem) == true;
        }
    }
}
