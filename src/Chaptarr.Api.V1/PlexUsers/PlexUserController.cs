using System;
using System.Linq;
using Chaptarr.Http;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.Authentication;
using NzbDrone.Core.Configuration;

namespace Chaptarr.Api.V1.PlexUsers
{
    [V1ApiController]
    public class PlexUserController : Controller
    {
        private readonly IPlexUserService _plexUserService;
        private readonly IConfigFileProvider _configFileProvider;

        public PlexUserController(IPlexUserService plexUserService, IConfigFileProvider configFileProvider)
        {
            _plexUserService = plexUserService;
            _configFileProvider = configFileProvider;
        }

        [HttpGet]
        public PlexUserListResource GetPlexUsers()
        {
            return new PlexUserListResource
            {
                PlexLoginEnabled = _configFileProvider.AuthenticationMethod == AuthenticationType.Plex,
                OwnerName = _configFileProvider.PlexAuthUsername,
                ServersKnown = _plexUserService.HasOwnerServers(_configFileProvider.PlexAuthUserId),
                LocalAccessUnrestricted = _configFileProvider.AuthenticationRequired == AuthenticationRequiredType.DisabledForLocalAddresses,
                Users = _plexUserService.All()
                    .OrderBy(u => u.Status)
                    .ThenBy(u => u.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(u => new PlexUserResource
                    {
                        Id = u.Id,
                        Name = u.Name,
                        Email = u.Email,
                        Status = u.Status,
                        Role = u.Role,
                        RequestedAt = u.RequestedAt,
                        LastSignIn = u.LastSignIn
                    })
                    .ToList()
            };
        }

        [HttpPost("{id:long}/approve")]
        public IActionResult Approve(long id)
        {
            return _plexUserService.SetStatus(id, PlexUserStatus.Approved) ? Ok(new { }) : NotFound();
        }

        [HttpPost("{id:long}/block")]
        public IActionResult Block(long id)
        {
            return _plexUserService.SetStatus(id, PlexUserStatus.Blocked) ? Ok(new { }) : NotFound();
        }

        [HttpPost("{id:long}/makeadmin")]
        public IActionResult MakeAdmin(long id)
        {
            return _plexUserService.SetRole(id, PlexUserRole.Admin) ? Ok(new { }) : NotFound();
        }

        [HttpPost("{id:long}/makelimited")]
        public IActionResult MakeLimited(long id)
        {
            return _plexUserService.SetRole(id, PlexUserRole.Limited) ? Ok(new { }) : NotFound();
        }

        [HttpDelete("{id:long}")]
        public IActionResult Remove(long id)
        {
            return _plexUserService.Remove(id) ? Ok(new { }) : NotFound();
        }
    }
}
