using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Authentication;

namespace NzbDrone.SignalR
{
    public class SignalRMessageBroadcaster : IBroadcastSignalRMessage
    {
        private readonly IHubContext<MessageHub> _hubContext;
        private readonly IUserAccessService _userAccessService;

        public SignalRMessageBroadcaster(IHubContext<MessageHub> hubContext, IUserAccessService userAccessService)
        {
            _hubContext = hubContext;
            _userAccessService = userAccessService;
        }

        public async Task BroadcastMessage(SignalRMessage message)
        {
            // Named recipients rather than All: a connection gets nothing until the hub knows whose it is.
            var recipients = MessageHub.GetConnections()
                .GroupBy(connection => connection.Value, connection => connection.Key)
                .Where(user => _userAccessService.CanReceiveLiveUpdate(user.Key, message.Name))
                .SelectMany(user => user)
                .ToList();

            if (recipients.Count > 0)
            {
                await _hubContext.Clients.Clients(recipients).SendAsync("receiveMessage", message);
            }
        }

        public bool IsConnected => MessageHub.IsConnected;
    }

    public class MessageHub : Hub
    {
        private const int MaxConnections = 100;

        // The value is the Plex ID of a user other than the owner, or null for full access.
        private static readonly Dictionary<string, long?> _connections = new Dictionary<string, long?>();

        private readonly IUserAccessService _userAccessService;

        public MessageHub(IUserAccessService userAccessService)
        {
            _userAccessService = userAccessService;
        }

        internal static List<KeyValuePair<string, long?>> GetConnections()
        {
            lock (_connections)
            {
                return _connections.ToList();
            }
        }

        public static bool IsConnected
        {
            get
            {
                lock (_connections)
                {
                    return _connections.Count != 0;
                }
            }
        }

        public override async Task OnConnectedAsync()
        {
            var accepted = false;
            var plexUserId = _userAccessService.GetPlexUserId(Context.User);

            lock (_connections)
            {
                if (_connections.Count < MaxConnections)
                {
                    accepted = true;
                    _connections[Context.ConnectionId] = plexUserId;
                }
            }

            if (!accepted)
            {
                Context.Abort();
                return;
            }

            var message = new SignalRMessage
            {
                Name = "version",
                Body = new
                {
                    Version = BuildInfo.Version.ToString()
                }
            };

            await Clients.Caller.SendAsync("receiveMessage", message);
            await base.OnConnectedAsync();
        }

        public override async Task OnDisconnectedAsync(Exception exception)
        {
            lock (_connections)
            {
                _connections.Remove(Context.ConnectionId);
            }

            await base.OnDisconnectedAsync(exception);
        }
    }
}
