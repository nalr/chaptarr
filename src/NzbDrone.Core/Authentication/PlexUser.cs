using System;

namespace NzbDrone.Core.Authentication
{
    public enum PlexUserStatus
    {
        Pending = 0,
        Approved = 1,
        Blocked = 2
    }

    public enum PlexUserRole
    {
        // The default, so an entry without a role never becomes an administrator.
        Limited = 0,
        Admin = 1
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
        public PlexUserRole Role { get; set; }

        /// <summary>
        /// This user's own API key. The browser gets it instead of the master key.
        /// </summary>
        public string ApiKey { get; set; }
        public DateTime RequestedAt { get; set; }
        public DateTime? LastSignIn { get; set; }
    }
}
