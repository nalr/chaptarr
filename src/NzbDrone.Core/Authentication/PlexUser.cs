using System;

namespace NzbDrone.Core.Authentication
{
    public enum PlexUserStatus
    {
        Pending = 0,
        Approved = 1,
        Blocked = 2
    }

    /// <summary>
    /// A Plex account, other than the bound owner, that has asked to sign in.
    /// </summary>
    public class PlexUser
    {
        public long Id { get; set; }
        public string Name { get; set; }
        public string Email { get; set; }
        public PlexUserStatus Status { get; set; }
        public DateTime RequestedAt { get; set; }
        public DateTime? LastSignIn { get; set; }
    }
}
