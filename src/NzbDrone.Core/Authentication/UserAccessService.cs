using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Claims;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Configuration;

namespace NzbDrone.Core.Authentication
{
    public interface IUserAccessService
    {
        /// <summary>
        /// Returns the Plex ID of a signed-in user other than the owner, or null for anyone else.
        /// </summary>
        long? GetPlexUserId(ClaimsPrincipal principal);
        bool IsLimited(ClaimsPrincipal principal);
        bool CanReceiveLiveUpdate(long? plexUserId, string messageName);
    }

    public class UserAccessService : IUserAccessService
    {
        /// <summary>
        /// Marks a session that was never the owner's, even if the owner binding is cleared later.
        /// </summary>
        public const string PlexMemberClaim = "plex_member";

        // Library changes only. Commands, health, root folders and imports can carry server details.
        private static readonly HashSet<string> LimitedLiveUpdates = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "author",
            "authorIdentity",
            "book",
            "bookfile",
            "calendar",
            "queue",
            "queue/details",
            "queue/status",
            "tag",
            "wanted/cutoff",
            "wanted/missing"
        };

        private readonly IPlexUserService _plexUserService;
        private readonly IConfigFileProvider _configFileProvider;

        public UserAccessService(IPlexUserService plexUserService, IConfigFileProvider configFileProvider)
        {
            _plexUserService = plexUserService;
            _configFileProvider = configFileProvider;
        }

        public long? GetPlexUserId(ClaimsPrincipal principal)
        {
            if (principal?.HasClaim("AuthType", AuthenticationType.Plex.ToString()) != true)
            {
                return null;
            }

            var identifier = principal.FindFirst("identifier")?.Value;
            var ownerId = _configFileProvider.PlexAuthUserId;
            var isOwner = ownerId.IsNullOrWhiteSpace()
                ? !principal.HasClaim(PlexMemberClaim, "true")
                : string.Equals(identifier, ownerId, StringComparison.Ordinal);

            if (isOwner)
            {
                return null;
            }

            // Zero is never a Plex account, so an unreadable ID ends up with no access.
            return long.TryParse(identifier, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;
        }

        public bool IsLimited(ClaimsPrincipal principal)
        {
            var id = GetPlexUserId(principal);

            return id.HasValue && _plexUserService.FindApproved(id.Value)?.Role != PlexUserRole.Admin;
        }

        public bool CanReceiveLiveUpdate(long? plexUserId, string messageName)
        {
            if (!plexUserId.HasValue)
            {
                return true;
            }

            // Looked up for every message: a connection can outlive an approval or a role.
            var user = _plexUserService.FindApproved(plexUserId.Value);

            return user != null && (user.Role == PlexUserRole.Admin || LimitedLiveUpdates.Contains(messageName ?? string.Empty));
        }
    }
}
