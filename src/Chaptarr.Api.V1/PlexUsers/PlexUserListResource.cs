using System;
using System.Collections.Generic;
using NzbDrone.Core.Authentication;

namespace Chaptarr.Api.V1.PlexUsers
{
    public class PlexUserListResource
    {
        public bool PlexLoginEnabled { get; set; }
        public string OwnerName { get; set; }

        /// <summary>
        /// False until the owner has signed in once and Chaptarr knows which Plex servers to check.
        /// </summary>
        public bool ServersKnown { get; set; }

        /// <summary>
        /// True when people on the local network skip sign-in, which also skips roles.
        /// </summary>
        public bool LocalAccessUnrestricted { get; set; }
        public List<PlexUserResource> Users { get; set; }
    }

    public class PlexUserResource
    {
        public long Id { get; set; }
        public string Name { get; set; }
        public string Email { get; set; }
        public PlexUserStatus Status { get; set; }
        public PlexUserRole Role { get; set; }
        public DateTime RequestedAt { get; set; }
        public DateTime? LastSignIn { get; set; }
    }
}
