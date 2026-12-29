using System;
using System.Collections.Generic;
using System.Net;
using System.Security.Claims;
using System.Threading.Tasks;
using Chaptarr.Core.Test.Common;
using Chaptarr.Http.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NLog;
using NUnit.Framework;
using NzbDrone.Common.Cache;
using NzbDrone.Core.Authentication;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Notifications.Plex.PlexTv;
using AspNetAuthenticationService = Microsoft.AspNetCore.Authentication.IAuthenticationService;

namespace Chaptarr.Core.Test.Http.Authentication
{
    [TestFixture]
    public class PlexMultiUserSignInFixture
    {
        private const long OwnerId = 1234;
        private const long ReaderId = 5678;

        private PlexUserService _users;
        private List<PlexTvResourceResponse> _resources;
        private bool _resourcesFail;
        private ClaimsPrincipal _signedIn;

        [SetUp]
        public void SetUp()
        {
            _users = new PlexUserService(PlexUserServiceFixture.CreateRepository(), LogManager.GetCurrentClassLogger());
            _resources = new List<PlexTvResourceResponse> { Server("home", false) };
            _resourcesFail = false;
            _signedIn = null;
        }

        [Test]
        public async Task the_owner_signs_in_and_only_owned_servers_are_remembered()
        {
            _resources = new List<PlexTvResourceResponse>
            {
                Server("home", true),
                Server("friend", false),
                new PlexTvResourceResponse { ClientIdentifier = "phone", Provides = "client,player", Owned = true }
            };

            await SignIn(OwnerId);

            Assert.That(_signedIn?.FindFirst("identifier")?.Value, Is.EqualTo(OwnerId.ToString()));
            Assert.That(_users.HasServerAccess(OwnerId.ToString(), new[] { "home" }), Is.True);
            Assert.That(_users.HasServerAccess(OwnerId.ToString(), new[] { "friend", "phone" }), Is.False);
            Assert.That(_users.All(), Is.Empty);
        }

        [Test]
        public async Task the_owner_can_sign_in_when_the_server_lookup_fails()
        {
            _resourcesFail = true;

            await SignIn(OwnerId);

            Assert.That(_signedIn, Is.Not.Null);
        }

        [Test]
        public async Task a_shared_user_waits_for_approval_then_signs_in()
        {
            RememberHomeServer();

            Assert.That(await SignIn(ReaderId), Does.Contain("ssoError=plex_approval_pending"));
            Assert.That(_signedIn, Is.Null);

            _users.SetStatus(ReaderId, PlexUserStatus.Approved);
            Assert.That(await SignIn(ReaderId), Is.EqualTo("/"));
            Assert.That(_signedIn?.FindFirst("identifier")?.Value, Is.EqualTo(ReaderId.ToString()));
            Assert.That(_signedIn?.FindFirst("user")?.Value, Is.EqualTo("reader"));
        }

        [Test]
        public async Task a_blocked_user_is_refused()
        {
            RememberHomeServer();
            _users.RecordSignIn(ReaderId, "reader", null);
            _users.SetStatus(ReaderId, PlexUserStatus.Blocked);

            Assert.That(await SignIn(ReaderId), Does.Contain("ssoError=plex_user_blocked"));
            Assert.That(_signedIn, Is.Null);
        }

        [Test]
        public async Task an_account_without_server_access_is_refused_and_not_listed()
        {
            RememberHomeServer();
            _resources = new List<PlexTvResourceResponse> { Server("somewhere-else", true) };

            Assert.That(await SignIn(ReaderId), Does.Contain("ssoError=plex_no_server_access"));
            Assert.That(_signedIn, Is.Null);
            Assert.That(_users.All(), Is.Empty);
        }

        [Test]
        public async Task an_approved_user_who_lost_server_access_is_refused()
        {
            RememberHomeServer();
            _users.RecordSignIn(ReaderId, "reader", null);
            _users.SetStatus(ReaderId, PlexUserStatus.Approved);
            _resources.Clear();

            Assert.That(await SignIn(ReaderId), Does.Contain("ssoError=plex_no_server_access"));
            Assert.That(_signedIn, Is.Null);
        }

        [Test]
        public async Task nobody_else_gets_in_when_plex_cannot_be_checked()
        {
            Assert.That(await SignIn(ReaderId), Does.Contain("ssoError=plex_owner_servers_unknown"));

            RememberHomeServer();
            _users.RecordSignIn(ReaderId, "reader", null);
            _users.SetStatus(ReaderId, PlexUserStatus.Approved);
            _resourcesFail = true;

            Assert.That(await SignIn(ReaderId), Does.Contain("ssoError=plex_unavailable"));
            Assert.That(_signedIn, Is.Null);
        }

        [TestCase(PlexUserStatus.Approved, true)]
        [TestCase(PlexUserStatus.Pending, false)]
        [TestCase(PlexUserStatus.Blocked, false)]
        [TestCase(null, false)]
        public async Task an_existing_session_lasts_only_while_the_user_is_approved(PlexUserStatus? status, bool valid)
        {
            if (status.HasValue)
            {
                _users.RecordSignIn(ReaderId, "reader", null);
                _users.SetStatus(ReaderId, status.Value);
            }

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(CreateConfig());
            services.AddSingleton<IPlexUserService>(_users);
            services.AddAppAuthentication();
            var signedOut = false;
            services.AddSingleton(InterfaceProxy.Proxy<AspNetAuthenticationService>((method, _) =>
            {
                Assert.That(method.Name, Is.EqualTo(nameof(AspNetAuthenticationService.SignOutAsync)));
                signedOut = true;
                return Task.CompletedTask;
            }));
            using var provider = services.BuildServiceProvider();
            var scheme = new AuthenticationScheme("Plex", null, typeof(CookieAuthenticationHandler));
            var options = provider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(scheme.Name);
            var identity = new ClaimsIdentity(new[] { new Claim("auth_stamp", "current"), new Claim("identifier", ReaderId.ToString()) }, scheme.Name);
            var context = new CookieValidatePrincipalContext(
                new DefaultHttpContext { RequestServices = provider },
                scheme,
                options,
                new AuthenticationTicket(new ClaimsPrincipal(identity), scheme.Name));

            await options.Events.OnValidatePrincipal(context);

            Assert.That(context.Principal != null, Is.EqualTo(valid));
            Assert.That(signedOut, Is.EqualTo(!valid));
        }

        private void RememberHomeServer()
        {
            _users.SetOwnerServers(OwnerId.ToString(), new[] { "home" });
        }

        private async Task<string> SignIn(long plexUserId)
        {
            var plex = InterfaceProxy.Proxy<IPlexTvService>((method, _) => method.Name switch
            {
                nameof(IPlexTvService.CreatePin) => new PlexTvPinResponse { Id = 10, Code = "pin-code" },
                nameof(IPlexTvService.GetSignInUrl) => new PlexTvSignInUrlResponse { OauthUrl = "https://app.plex.tv/auth" },
                nameof(IPlexTvService.GetAuthToken) => "plex-token",
                nameof(IPlexTvService.GetUser) => new PlexTvUserResponse { Id = plexUserId, Username = plexUserId == OwnerId ? "owner" : "reader" },
                nameof(IPlexTvService.GetResources) => _resourcesFail ? throw new InvalidOperationException("plex.tv is down") : _resources,
                _ => throw new NotImplementedException(method.Name)
            });

            using var provider = new ServiceCollection()
                .AddSingleton(InterfaceProxy.Proxy<AspNetAuthenticationService>((method, args) =>
                {
                    Assert.That(method.Name, Is.EqualTo(nameof(AspNetAuthenticationService.SignInAsync)));
                    _signedIn = (ClaimsPrincipal)args[2];
                    return Task.CompletedTask;
                }))
                .BuildServiceProvider();

            var httpContext = new DefaultHttpContext { RequestServices = provider };
            httpContext.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.20");
            httpContext.Request.Scheme = "https";
            httpContext.Request.Host = new HostString("chaptarr.example");

            var controller = new PlexAuthenticationController(plex, _users, CreateConfig(), new CacheManager(), LogManager.GetCurrentClassLogger())
            {
                ControllerContext = new ControllerContext { HttpContext = httpContext },
                Url = InterfaceProxy.Proxy<IUrlHelper>((_, _) => true)
            };

            Assert.That(controller.Start(), Is.TypeOf<RedirectResult>());
            var cookie = httpContext.Response.Headers.SetCookie.ToString().Split(';')[0];
            httpContext.Request.Headers.Cookie = cookie;

            var result = await controller.Callback(cookie[(cookie.IndexOf('=') + 1)..]) as RedirectResult;

            Assert.That(result, Is.Not.Null);
            return result.Url;
        }

        private static PlexTvResourceResponse Server(string id, bool owned)
        {
            return new PlexTvResourceResponse { ClientIdentifier = id, Provides = "server", Owned = owned };
        }

        private static IConfigFileProvider CreateConfig()
        {
            return InterfaceProxy.Proxy<IConfigFileProvider>((method, _) => method.Name switch
            {
                "get_AuthenticationMethod" => AuthenticationType.Plex,
                "get_PlexAuthUserId" => OwnerId.ToString(),
                "get_AuthCookieStamp" => "current",
                "get_InstanceName" => "Chaptarr",
                "get_UrlBase" => string.Empty,
                _ => throw new NotImplementedException(method.Name)
            });
        }
    }
}
