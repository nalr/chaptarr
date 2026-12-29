using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Configuration;

namespace NzbDrone.Core.Authentication
{
    public interface IPlexUserService
    {
        List<PlexUser> All();

        /// <summary>
        /// Remembers which Plex servers the owner has, so other accounts can be checked against them.
        /// </summary>
        void SetOwnerServers(string ownerId, IEnumerable<string> serverIds);
        bool HasOwnerServers(string ownerId);
        bool HasServerAccess(string ownerId, IEnumerable<string> serverIds);

        /// <summary>
        /// Records a sign-in attempt. An account seen for the first time is added as pending.
        /// </summary>
        PlexUser RecordSignIn(long id, string name, string email);
        bool IsApproved(long id);

        /// <summary>
        /// Returns the user only while they are approved.
        /// </summary>
        PlexUser FindApproved(long id);
        PlexUser FindApprovedByApiKey(string apiKey);

        /// <summary>
        /// Returns the approved user's own API key, creating it on first use.
        /// </summary>
        string GetApiKey(long id);
        bool SetStatus(long id, PlexUserStatus status);
        bool SetRole(long id, PlexUserRole role);
        bool Remove(long id);
    }

    public class PlexUserService : IPlexUserService
    {
        // Kept in the Config table rather than a table of its own, so no schema version is consumed.
        internal const string ConfigKey = "plexauthusers";

        private readonly IConfigRepository _repository;
        private readonly Logger _logger;
        private readonly object _lock = new object();

        private PlexUserState _state;

        public PlexUserService(IConfigRepository repository, Logger logger)
        {
            _repository = repository;
            _logger = logger;
        }

        public List<PlexUser> All()
        {
            lock (_lock)
            {
                return Load().Users.Select(Copy).ToList();
            }
        }

        public void SetOwnerServers(string ownerId, IEnumerable<string> serverIds)
        {
            var ids = Normalize(serverIds);

            // An empty answer is more likely a Plex hiccup than an owner without servers. Keep what we know.
            if (ownerId.IsNullOrWhiteSpace() || ids.Count == 0)
            {
                return;
            }

            lock (_lock)
            {
                var state = Load();
                if (state.OwnerId == ownerId && state.ServerIds.SequenceEqual(ids))
                {
                    return;
                }

                Save(new PlexUserState { OwnerId = ownerId, ServerIds = ids, Users = state.Users });
            }
        }

        public bool HasOwnerServers(string ownerId)
        {
            lock (_lock)
            {
                return OwnerServers(ownerId).Any();
            }
        }

        public bool HasServerAccess(string ownerId, IEnumerable<string> serverIds)
        {
            var ids = Normalize(serverIds);

            lock (_lock)
            {
                return OwnerServers(ownerId).Intersect(ids, StringComparer.OrdinalIgnoreCase).Any();
            }
        }

        public PlexUser RecordSignIn(long id, string name, string email)
        {
            lock (_lock)
            {
                var now = DateTime.UtcNow;
                var users = Load().Users.Select(Copy).ToList();
                var user = users.SingleOrDefault(u => u.Id == id);

                if (user == null)
                {
                    user = new PlexUser { Id = id, Status = PlexUserStatus.Pending, RequestedAt = now };
                    users.Add(user);
                }

                user.Name = name;
                user.Email = email;

                if (user.Status == PlexUserStatus.Approved)
                {
                    user.LastSignIn = now;
                }

                SaveUsers(users);

                return Copy(user);
            }
        }

        public bool IsApproved(long id)
        {
            return FindApproved(id) != null;
        }

        public PlexUser FindApproved(long id)
        {
            lock (_lock)
            {
                var user = Load().Users.SingleOrDefault(u => u.Id == id && u.Status == PlexUserStatus.Approved);

                return user == null ? null : Copy(user);
            }
        }

        public PlexUser FindApprovedByApiKey(string apiKey)
        {
            if (apiKey.IsNullOrWhiteSpace())
            {
                return null;
            }

            var provided = Encoding.UTF8.GetBytes(apiKey);

            lock (_lock)
            {
                var user = Load().Users.FirstOrDefault(u => u.Status == PlexUserStatus.Approved &&
                    u.ApiKey.IsNotNullOrWhiteSpace() &&
                    CryptographicOperations.FixedTimeEquals(provided, Encoding.UTF8.GetBytes(u.ApiKey)));

                return user == null ? null : Copy(user);
            }
        }

        public string GetApiKey(long id)
        {
            lock (_lock)
            {
                var users = Load().Users.Select(Copy).ToList();
                var user = users.SingleOrDefault(u => u.Id == id && u.Status == PlexUserStatus.Approved);

                if (user == null)
                {
                    return null;
                }

                if (user.ApiKey.IsNullOrWhiteSpace())
                {
                    user.ApiKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
                    SaveUsers(users);
                }

                return user.ApiKey;
            }
        }

        public bool SetStatus(long id, PlexUserStatus status)
        {
            lock (_lock)
            {
                var users = Load().Users.Select(Copy).ToList();
                var user = users.SingleOrDefault(u => u.Id == id);

                if (user == null)
                {
                    return false;
                }

                user.Status = status;

                if (status != PlexUserStatus.Approved)
                {
                    // Approving someone again must not revive a key they may have kept.
                    user.ApiKey = null;
                }

                SaveUsers(users);

                return true;
            }
        }

        public bool SetRole(long id, PlexUserRole role)
        {
            lock (_lock)
            {
                var users = Load().Users.Select(Copy).ToList();
                var user = users.SingleOrDefault(u => u.Id == id);

                if (user == null)
                {
                    return false;
                }

                user.Role = role;
                SaveUsers(users);

                return true;
            }
        }

        public bool Remove(long id)
        {
            lock (_lock)
            {
                var users = Load().Users.Select(Copy).ToList();

                if (users.RemoveAll(u => u.Id == id) == 0)
                {
                    return false;
                }

                SaveUsers(users);

                return true;
            }
        }

        private IEnumerable<string> OwnerServers(string ownerId)
        {
            var state = Load();

            // Servers recorded for a previous owner say nothing about the current one.
            return ownerId.IsNotNullOrWhiteSpace() && state.OwnerId == ownerId
                ? state.ServerIds
                : Enumerable.Empty<string>();
        }

        private PlexUserState Load()
        {
            if (_state != null)
            {
                return _state;
            }

            var stored = _repository.Get(ConfigKey)?.Value;
            PlexUserState state = null;

            if (stored.IsNotNullOrWhiteSpace() && !Json.TryDeserialize(stored, out state))
            {
                // Fail closed: nobody but the owner is approved until the list is rebuilt.
                _logger.Error("The stored Plex user list could not be read. Plex users must be approved again.");
            }

            state ??= new PlexUserState();
            state.ServerIds ??= new List<string>();
            state.Users ??= new List<PlexUser>();
            _state = state;

            return _state;
        }

        private void SaveUsers(List<PlexUser> users)
        {
            var state = Load();
            Save(new PlexUserState { OwnerId = state.OwnerId, ServerIds = state.ServerIds, Users = users });
        }

        private void Save(PlexUserState state)
        {
            // Persist first so a failed write never leaves memory granting something the database does not.
            _repository.Upsert(ConfigKey, state.ToJson());
            _state = state;
        }

        private static List<string> Normalize(IEnumerable<string> serverIds)
        {
            return (serverIds ?? Enumerable.Empty<string>())
                .Where(id => id.IsNotNullOrWhiteSpace())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();
        }

        private static PlexUser Copy(PlexUser user)
        {
            return new PlexUser
            {
                Id = user.Id,
                Name = user.Name,
                Email = user.Email,
                Status = user.Status,
                Role = user.Role,
                ApiKey = user.ApiKey,
                RequestedAt = user.RequestedAt,
                LastSignIn = user.LastSignIn
            };
        }

        private class PlexUserState
        {
            public string OwnerId { get; set; }
            public List<string> ServerIds { get; set; } = new List<string>();
            public List<PlexUser> Users { get; set; } = new List<PlexUser>();
        }
    }
}
