using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Chaptarr.Api.V1;
using Chaptarr.Api.V1.Author;
using Chaptarr.Api.V1.Books;
using Chaptarr.Core.Test.Common;
using Chaptarr.Http.Authentication;
using Chaptarr.Http.Frontend;
using Chaptarr.Http.Frontend.Mappers;
using Chaptarr.Http.Middleware;
using FluentValidation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using NLog;
using NUnit.Framework;
using NzbDrone.Core.Authentication;
using NzbDrone.Core.Books;
using NzbDrone.Core.Books.Services;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.RootFolders;
using NzbDrone.SignalR;

namespace Chaptarr.Core.Test.Http.Authentication
{
    [TestFixture]
    public class LimitedAccessFixture
    {
        private const string OwnerId = "1";
        private const long ReaderId = 42;
        private const string MasterKey = "master-key";

        private PlexUserService _users;
        private AuthenticationType _method;
        private string _ownerId;
        private IConfigFileProvider _config;
        private UserAccessService _access;

        [SetUp]
        public void SetUp()
        {
            _users = new PlexUserService(PlexUserServiceFixture.CreateRepository(), LogManager.GetCurrentClassLogger());
            _users.RecordSignIn(ReaderId, "reader", null);
            _users.SetStatus(ReaderId, PlexUserStatus.Approved);
            _method = AuthenticationType.Plex;
            _ownerId = OwnerId;
            _config = InterfaceProxy.Proxy<IConfigFileProvider>((method, args) => method.Name switch
            {
                "get_PlexAuthUserId" => _ownerId,
                "get_AuthenticationMethod" => _method,
                "get_ApiKey" => MasterKey,
                "get_UrlBase" => string.Empty,
                "get_InstanceName" => "Chaptarr",
                "get_Theme" => "dark",
                "get_Branch" => "develop",
                _ => throw new NotImplementedException(method.Name)
            });
            _access = new UserAccessService(_users, _config);
        }

        [Test]
        public void only_the_owner_administrators_and_non_plex_sign_ins_have_full_access()
        {
            Assert.That(_access.IsLimited(PlexPrincipal(OwnerId, false)), Is.False);
            Assert.That(_access.IsLimited(new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("ApiKey", "true") }, "API Key"))), Is.False);
            Assert.That(_access.IsLimited(PlexPrincipal("42")), Is.True);

            _users.SetRole(ReaderId, PlexUserRole.Admin);
            Assert.That(_access.IsLimited(PlexPrincipal("42")), Is.False);

            _users.SetRole(ReaderId, PlexUserRole.Limited);
            Assert.That(_access.IsLimited(PlexPrincipal("42")), Is.True, "A role change must apply to a session that is already open");

            _users.SetRole(ReaderId, PlexUserRole.Admin);
            _users.SetStatus(ReaderId, PlexUserStatus.Blocked);
            Assert.That(_access.IsLimited(PlexPrincipal("42")), Is.True, "A blocked administrator has no access left");
            Assert.That(_access.IsLimited(PlexPrincipal("not-a-number")), Is.True);
        }

        [Test]
        public void clearing_the_owner_binding_does_not_promote_other_users()
        {
            _ownerId = string.Empty;

            Assert.That(_access.IsLimited(PlexPrincipal("42")), Is.True);
            Assert.That(_access.IsLimited(PlexPrincipal(OwnerId, false)), Is.False);
        }

        [TestCase("GET", "api/v1/author/{authorId:int}", true)]
        [TestCase("HEAD", "api/v1/Author", true)]
        [TestCase("POST", "api/v1/Book", true)]
        [TestCase("GET", "/{**path:regex(^(?!(api|feed)(/|$)).*)}", true)]
        [TestCase("DELETE", "api/v1/author/{id:int}", false)]
        [TestCase("DELETE", "api/v1/bookfile/bulk", false)]
        [TestCase("PUT", "api/v1/book/{id:int}", false)]
        [TestCase("POST", "api/v1/command", false)]
        [TestCase("POST", "api/v1/series/add", false)]
        [TestCase("GET", "api/v1/config/host", false)]
        [TestCase("GET", "api/v1/indexer", false)]
        [TestCase("GET", "api/v1/plexuser", false)]
        [TestCase("POST", "api/v1/plexuser/{id:long}/makeadmin", false)]
        [TestCase("GET", "api/v1/an-endpoint-added-later", false)]
        public async Task limited_users_only_reach_listed_endpoints(string method, string route, bool allowed)
        {
            Assert.That(await Reaches(method, route, PlexPrincipal("42")), Is.EqualTo(allowed));
            Assert.That(await Reaches(method, route, PlexPrincipal(OwnerId, false)), Is.True);

            _users.SetRole(ReaderId, PlexUserRole.Admin);
            Assert.That(await Reaches(method, route, PlexPrincipal("42")), Is.True);
        }

        [Test]
        public async Task limited_users_can_still_reach_anonymous_endpoints()
        {
            Assert.That(await Reaches("GET", "logout", PlexPrincipal("42"), new AllowAnonymousAttribute()), Is.True);
        }

        [Test]
        public void every_listed_api_route_exists_and_the_writes_are_known()
        {
            using var contract = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "openapi.json")));
            var published = contract.RootElement.GetProperty("paths").EnumerateObject()
                .SelectMany(path => path.Value.EnumerateObject().Select(verb => LimitedAccessPolicy.GetKey(verb.Name, path.Name)))
                .ToHashSet();
            var api = LimitedAccessPolicy.AllowedRoutes.Where(route => route.Contains(" api/") || route.Contains(" feed/")).ToList();

            Assert.That(api.Where(route => !published.Contains(route)), Is.Empty);
            Assert.That(api.Where(route => !route.StartsWith("GET ")), Is.EquivalentTo(new[] { "POST api/v1/author/import", "POST api/v1/book" }));
            Assert.That(typeof(AuthorController).GetMethod(nameof(AuthorController.ImportAuthor)).IsDefined(typeof(LimitedAddAttribute), false), Is.True);
            Assert.That(typeof(BookController).GetMethods().Single(m => m.Name == nameof(BookController.AddBook)).IsDefined(typeof(LimitedAddAttribute), false), Is.True);
        }

        [Test]
        public void only_backups_and_logs_are_refused_as_files()
        {
            var refused = typeof(IMapHttpRequestsToDisk).Assembly.GetTypes()
                .Where(type => !type.IsAbstract && typeof(IMapHttpRequestsToDisk).IsAssignableFrom(type))
                .Where(type => !LimitedAccessPolicy.IsAllowed((IMapHttpRequestsToDisk)RuntimeHelpers.GetUninitializedObject(type)));

            Assert.That(refused, Is.EquivalentTo(new[] { typeof(BackupFileMapper), typeof(LogFileMapper), typeof(UpdateLogFileMapper) }));
        }

        [Test]
        public void a_limited_user_cannot_download_a_backup()
        {
            var mapper = InterfaceProxy.Proxy<IMapHttpRequestsToDisk>((method, args) => method.Name switch
            {
                nameof(IMapHttpRequestsToDisk.CanHandle) => true,
                nameof(IMapHttpRequestsToDisk.GetResponse) => new OkResult(),
                _ => throw new NotImplementedException(method.Name)
            });
            var controller = new StaticResourceController(new[] { mapper }, LogManager.GetCurrentClassLogger())
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };

            Assert.That(controller.Index("backup/manual/chaptarr.zip"), Is.InstanceOf<OkResult>());

            controller.HttpContext.Items[LimitedAccessPolicy.LimitedUserItem] = true;
            Assert.That((controller.Index("backup/manual/chaptarr.zip") as StatusCodeResult)?.StatusCode, Is.EqualTo(403));
        }

        [Test]
        public void the_browser_only_gets_the_master_key_for_the_owner()
        {
            Assert.That(Initialize(PlexPrincipal(OwnerId, false)), Is.EqualTo((MasterKey, "admin")));

            var limited = Initialize(PlexPrincipal("42"));
            Assert.That(limited, Is.EqualTo((_users.GetApiKey(ReaderId), "limited")));
            Assert.That(limited.Key, Is.Not.EqualTo(MasterKey));

            _users.SetRole(ReaderId, PlexUserRole.Admin);
            Assert.That(Initialize(PlexPrincipal("42")), Is.EqualTo((limited.Key, "admin")));

            _users.SetStatus(ReaderId, PlexUserStatus.Blocked);
            Assert.That(CreateInitialize(PlexPrincipal("42")).Index(), Is.InstanceOf<UnauthorizedResult>());
        }

        [Test]
        public async Task a_personal_key_works_only_while_approved_and_plex_sign_in_is_on()
        {
            var key = _users.GetApiKey(ReaderId);

            var result = await Authenticate(key);
            Assert.That(result.Succeeded, Is.True);
            Assert.That(_access.IsLimited(result.Principal), Is.True);
            Assert.That(_access.IsLimited((await Authenticate(MasterKey)).Principal), Is.False);
            Assert.That((await Authenticate("wrong")).Succeeded, Is.False);

            _method = AuthenticationType.Forms;
            Assert.That((await Authenticate(key)).Succeeded, Is.False);
            _method = AuthenticationType.Plex;

            _users.SetStatus(ReaderId, PlexUserStatus.Blocked);
            Assert.That((await Authenticate(key)).Succeeded, Is.False);
        }

        [Test]
        public async Task live_updates_follow_the_current_role()
        {
            var owner = await Connect("limited-access-owner", PlexPrincipal(OwnerId, false));
            var reader = await Connect("limited-access-reader", PlexPrincipal("42"));

            try
            {
                Assert.That(await Recipients("rootfolder"), Is.EqualTo(new[] { "limited-access-owner" }));
                Assert.That(await Recipients("command"), Is.EqualTo(new[] { "limited-access-owner" }));
                Assert.That(await Recipients("book"), Is.EquivalentTo(new[] { "limited-access-owner", "limited-access-reader" }));

                _users.SetRole(ReaderId, PlexUserRole.Admin);
                Assert.That(await Recipients("command"), Is.EquivalentTo(new[] { "limited-access-owner", "limited-access-reader" }));

                _users.SetStatus(ReaderId, PlexUserStatus.Blocked);
                Assert.That(await Recipients("book"), Is.EqualTo(new[] { "limited-access-owner" }));
            }
            finally
            {
                await owner.OnDisconnectedAsync(null);
                await reader.OnDisconnectedAsync(null);
            }
        }

        [Test]
        public void adding_accepts_only_configured_root_folders()
        {
            Assert.DoesNotThrow(() => Add(new AuthorImportResource { RootFolder = "/books" }));
            Assert.Throws<ValidationException>(() => Add(new AuthorImportResource { RootFolder = "/etc" }));
            Assert.Throws<ValidationException>(() => Add(new AuthorImportResource { RootFolder = "not a path" }));
            Assert.Throws<ValidationException>(() => Add(new AuthorImportResource { RootFolder = "/books", EbookRootFolderPath = "/etc" }));
            Assert.Throws<ValidationException>(() => Add(new BookResource { Author = new AuthorResource { AudiobookRootFolderPath = "/etc" } }));
            Assert.DoesNotThrow(() => Add(new AuthorImportResource { RootFolder = "/etc" }, limited: false));
        }

        [Test]
        public void adding_a_book_cannot_change_one_that_exists()
        {
            var book = new BookResource
            {
                Id = 7,
                MediaType = "ebook",
                Monitored = false,
                EbookMonitored = false,
                AddOptions = new AddBookOptions { MonitorBook = false },
                Author = new AuthorResource { Path = "/etc", EbookFolder = "/etc", AudiobookFolder = "/etc", AddOptions = new AddAuthorOptions { Monitor = MonitorTypes.None } }
            };

            Add(book);

            Assert.That(book.Id, Is.Zero);
            Assert.That(book.Author.AddOptions.AudiobookMonitor, Is.EqualTo(MonitorTypes.None));

            // Checked after mapping, because the mapper replaces MonitorBook.
            var model = book.ToModel();
            Assert.That(model.AddOptions.MonitorBook, Is.True);
            Assert.That(model.EbookMonitored, Is.True);
            Assert.That(model.Author.Path, Is.Null);
            Assert.That(model.Author.AudiobookPath, Is.Null);
            Assert.That(model.Author.EbookPath, Is.Null);

            var bare = new BookResource();
            Add(bare);
            Assert.That(bare.Author.AddOptions.EbookMonitor, Is.EqualTo(MonitorTypes.SpecificBook));
        }

        [Test]
        public void an_existing_author_is_refused_only_when_asked()
        {
            var author = new NzbDrone.Core.Books.Author();

            Assert.Throws<ValidationException>(() => AuthorLibraryService.ThrowIfExistingAuthorRejected(author, new MonitoringConfig { RejectExistingAuthor = true }));
            Assert.DoesNotThrow(() => AuthorLibraryService.ThrowIfExistingAuthorRejected(null, new MonitoringConfig { RejectExistingAuthor = true }));
            Assert.DoesNotThrow(() => AuthorLibraryService.ThrowIfExistingAuthorRejected(author, new MonitoringConfig()));
            Assert.DoesNotThrow(() => AuthorLibraryService.ThrowIfExistingAuthorRejected(author, null));
        }

        private static ClaimsPrincipal PlexPrincipal(string id, bool member = true)
        {
            var claims = new List<Claim> { new Claim("AuthType", "Plex"), new Claim("identifier", id) };

            if (member)
            {
                claims.Add(new Claim(UserAccessService.PlexMemberClaim, "true"));
            }

            return new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies", "user", "identifier"));
        }

        private async Task<bool> Reaches(string method, string route, ClaimsPrincipal user, params object[] metadata)
        {
            var reached = false;
            var middleware = new LimitedAccessMiddleware(_ =>
            {
                reached = true;
                return Task.CompletedTask;
            }, _access);
            var context = new DefaultHttpContext { User = user, RequestServices = new ServiceCollection().BuildServiceProvider() };
            context.Request.Method = method;
            context.SetEndpoint(new RouteEndpoint(_ => Task.CompletedTask, RoutePatternFactory.Parse(route), 0, new EndpointMetadataCollection(metadata), route));

            await middleware.InvokeAsync(context);

            Assert.That(context.Response.StatusCode, Is.EqualTo(reached ? 200 : 403));

            return reached;
        }

        private InitializeJsonController CreateInitialize(ClaimsPrincipal user)
        {
            return new InitializeJsonController(_config, _users, _access)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
            };
        }

        private (string Key, string Role) Initialize(ClaimsPrincipal user)
        {
            using var json = JsonDocument.Parse(JsonSerializer.Serialize(((JsonResult)CreateInitialize(user).Index()).Value));

            return (json.RootElement.GetProperty("ApiKey").GetString(), json.RootElement.GetProperty("Role").GetString());
        }

        private async Task<AuthenticateResult> Authenticate(string key)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(_config);
            services.AddSingleton<IPlexUserService>(_users);
            services.AddAuthentication().AddApiKey("API", options =>
            {
                options.HeaderName = "X-Api-Key";
                options.QueryName = "apikey";
            });

            using var provider = services.BuildServiceProvider();
            var context = new DefaultHttpContext { RequestServices = provider };
            context.Request.Headers["X-Api-Key"] = key;

            return await context.AuthenticateAsync("API");
        }

        private async Task<MessageHub> Connect(string id, ClaimsPrincipal user)
        {
            var caller = InterfaceProxy.Proxy<ISingleClientProxy>((method, args) => Task.CompletedTask);
            var hub = new MessageHub(_access)
            {
                Context = new StubCallerContext(id, user),
                Clients = InterfaceProxy.Proxy<IHubCallerClients>((method, args) => caller)
            };

            await hub.OnConnectedAsync();

            return hub;
        }

        private async Task<List<string>> Recipients(string messageName)
        {
            var recipients = new List<string>();
            var client = InterfaceProxy.Proxy<IClientProxy>((method, args) => Task.CompletedTask);
            var clients = InterfaceProxy.Proxy<IHubClients>((method, args) =>
            {
                Assert.That(method.Name, Is.EqualTo("Clients"));
                recipients.AddRange((IReadOnlyList<string>)args[0]);
                return client;
            });
            var context = InterfaceProxy.Proxy<IHubContext<MessageHub>>((method, args) => clients);

            await new SignalRMessageBroadcaster(context, _access).BroadcastMessage(new SignalRMessage { Name = messageName });

            return recipients;
        }

        private static void Add(object resource, bool limited = true)
        {
            var roots = InterfaceProxy.Proxy<IRootFolderService>((method, args) =>
                method.Name == nameof(IRootFolderService.All) ? new List<RootFolder> { new RootFolder { Path = "/books" } } : throw new NotImplementedException(method.Name));
            var http = new DefaultHttpContext { RequestServices = new ServiceCollection().AddSingleton(roots).BuildServiceProvider() };

            if (limited)
            {
                http.Items[LimitedAccessPolicy.LimitedUserItem] = true;
            }

            new LimitedAddAttribute().OnActionExecuting(new ActionExecutingContext(
                new ActionContext(http, new RouteData(), new ActionDescriptor()),
                new List<IFilterMetadata>(),
                new Dictionary<string, object> { ["resource"] = resource },
                null));
        }

        private sealed class StubCallerContext : HubCallerContext
        {
            public StubCallerContext(string connectionId, ClaimsPrincipal user)
            {
                ConnectionId = connectionId;
                User = user;
            }

            public override string ConnectionId { get; }
            public override string UserIdentifier => null;
            public override ClaimsPrincipal User { get; }
            public override IDictionary<object, object> Items { get; } = new Dictionary<object, object>();
            public override IFeatureCollection Features { get; } = new FeatureCollection();
            public override CancellationToken ConnectionAborted => CancellationToken.None;

            public override void Abort()
            {
            }
        }
    }
}
