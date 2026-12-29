using System;
using System.Collections.Generic;
using System.Linq;
using Chaptarr.Core.Test.Common;
using NLog;
using NUnit.Framework;
using NzbDrone.Core.Authentication;
using NzbDrone.Core.Configuration;

namespace Chaptarr.Core.Test.Http.Authentication
{
    [TestFixture]
    public class PlexUserServiceFixture
    {
        private Dictionary<string, Config> _stored;
        private PlexUserService _service;

        [SetUp]
        public void SetUp()
        {
            _stored = new Dictionary<string, Config>();
            _service = Create();
        }

        [Test]
        public void a_new_account_waits_for_approval()
        {
            var user = _service.RecordSignIn(42, "reader", "reader@example.org");

            Assert.That(user.Status, Is.EqualTo(PlexUserStatus.Pending));
            Assert.That(user.LastSignIn, Is.Null);
            Assert.That(_service.IsApproved(42), Is.False);
        }

        [Test]
        public void a_repeated_attempt_keeps_one_entry_and_does_not_change_the_decision()
        {
            _service.RecordSignIn(42, "reader", "reader@example.org");
            _service.SetStatus(42, PlexUserStatus.Blocked);

            Assert.That(_service.RecordSignIn(42, "renamed", "reader@example.org").Status, Is.EqualTo(PlexUserStatus.Blocked));
            Assert.That(_service.All().Single().Name, Is.EqualTo("renamed"));
            Assert.That(_service.IsApproved(42), Is.False);
        }

        [Test]
        public void approval_survives_a_restart_and_removal_ends_it()
        {
            _service.RecordSignIn(42, "reader", "reader@example.org");
            Assert.That(_service.SetStatus(42, PlexUserStatus.Approved), Is.True);

            var restarted = Create();
            Assert.That(restarted.IsApproved(42), Is.True);
            Assert.That(restarted.RecordSignIn(42, "reader", "reader@example.org").LastSignIn, Is.Not.Null);
            Assert.That(restarted.Remove(42), Is.True);
            Assert.That(restarted.IsApproved(42), Is.False);
            Assert.That(Create().All(), Is.Empty);
        }

        [Test]
        public void unknown_accounts_cannot_be_approved_or_removed()
        {
            Assert.That(_service.SetStatus(42, PlexUserStatus.Approved), Is.False);
            Assert.That(_service.Remove(42), Is.False);
            Assert.That(_service.All(), Is.Empty);
        }

        [Test]
        public void server_access_requires_a_server_of_the_current_owner()
        {
            Assert.That(_service.HasServerAccess("1", new[] { "server-a" }), Is.False);

            _service.SetOwnerServers("1", new[] { "server-a", "server-b" });

            Assert.That(_service.HasServerAccess("1", new[] { "other", "server-b" }), Is.True);
            Assert.That(_service.HasServerAccess("1", new[] { "other" }), Is.False);
            Assert.That(_service.HasServerAccess("1", Array.Empty<string>()), Is.False);
            Assert.That(_service.HasServerAccess("2", new[] { "server-a" }), Is.False);
            Assert.That(_service.HasOwnerServers("2"), Is.False);
        }

        [Test]
        public void an_empty_server_answer_keeps_the_known_servers()
        {
            _service.SetOwnerServers("1", new[] { "server-a" });
            _service.SetOwnerServers("1", Array.Empty<string>());

            Assert.That(_service.HasServerAccess("1", new[] { "server-a" }), Is.True);
        }

        [Test]
        public void updating_servers_keeps_users_and_updating_users_keeps_servers()
        {
            _service.RecordSignIn(42, "reader", null);
            _service.SetOwnerServers("1", new[] { "server-a" });
            _service.SetStatus(42, PlexUserStatus.Approved);

            var restarted = Create();
            Assert.That(restarted.IsApproved(42), Is.True);
            Assert.That(restarted.HasOwnerServers("1"), Is.True);
        }

        [Test]
        public void an_unreadable_list_approves_nobody()
        {
            _stored[PlexUserService.ConfigKey] = new Config { Key = PlexUserService.ConfigKey, Value = "{broken" };

            Assert.That(Create().IsApproved(42), Is.False);
            Assert.That(Create().All(), Is.Empty);
        }

        [Test]
        public void a_failed_write_does_not_approve_anyone()
        {
            _service.RecordSignIn(42, "reader", null);
            var service = new PlexUserService(InterfaceProxy.Proxy<IConfigRepository>((method, args) =>
                method.Name == nameof(IConfigRepository.Get) ? _stored[(string)args[0]] : throw new InvalidOperationException("disk full")),
                LogManager.GetCurrentClassLogger());

            Assert.Catch(() => service.SetStatus(42, PlexUserStatus.Approved));
            Assert.That(service.IsApproved(42), Is.False);
        }

        [Test]
        public void users_are_limited_until_made_administrator()
        {
            _service.RecordSignIn(42, "reader", null);
            _service.SetStatus(42, PlexUserStatus.Approved);
            Assert.That(_service.FindApproved(42).Role, Is.EqualTo(PlexUserRole.Limited));

            Assert.That(_service.SetRole(42, PlexUserRole.Admin), Is.True);
            Assert.That(Create().FindApproved(42).Role, Is.EqualTo(PlexUserRole.Admin));
            Assert.That(_service.RecordSignIn(42, "reader", null).Role, Is.EqualTo(PlexUserRole.Admin));
            Assert.That(_service.SetRole(43, PlexUserRole.Admin), Is.False);
        }

        [Test]
        public void a_list_saved_without_roles_makes_everyone_limited()
        {
            _stored[PlexUserService.ConfigKey] = new Config { Key = PlexUserService.ConfigKey, Value = "{\"users\":[{\"id\":42,\"name\":\"reader\",\"status\":\"approved\"}]}" };

            Assert.That(Create().FindApproved(42).Role, Is.EqualTo(PlexUserRole.Limited));
        }

        [Test]
        public void each_approved_user_has_a_key_that_blocking_revokes_for_good()
        {
            foreach (var id in new long[] { 42, 43 })
            {
                _service.RecordSignIn(id, "reader", null);
                Assert.That(_service.GetApiKey(id), Is.Null, "A pending user has no key");
                _service.SetStatus(id, PlexUserStatus.Approved);
            }

            var key = _service.GetApiKey(42);
            Assert.That(key, Has.Length.EqualTo(32));
            Assert.That(_service.GetApiKey(43), Is.Not.EqualTo(key));
            Assert.That(Create().GetApiKey(42), Is.EqualTo(key));
            Assert.That(_service.FindApprovedByApiKey(key).Id, Is.EqualTo(42));
            Assert.That(_service.FindApprovedByApiKey(null), Is.Null);
            Assert.That(_service.FindApprovedByApiKey(key + "0"), Is.Null);

            _service.SetStatus(42, PlexUserStatus.Blocked);
            Assert.That(_service.FindApprovedByApiKey(key), Is.Null);

            _service.SetStatus(42, PlexUserStatus.Approved);
            Assert.That(_service.FindApprovedByApiKey(key), Is.Null);
            Assert.That(_service.GetApiKey(42), Is.Not.EqualTo(key));
        }

        private PlexUserService Create()
        {
            return new PlexUserService(CreateRepository(_stored), LogManager.GetCurrentClassLogger());
        }

        internal static IConfigRepository CreateRepository(Dictionary<string, Config> stored = null)
        {
            stored ??= new Dictionary<string, Config>();

            return InterfaceProxy.Proxy<IConfigRepository>((method, args) => method.Name switch
            {
                nameof(IConfigRepository.Get) => stored.GetValueOrDefault((string)args[0]),
                nameof(IConfigRepository.Upsert) => stored[(string)args[0]] = new Config { Key = (string)args[0], Value = (string)args[1] },
                _ => throw new NotImplementedException(method.Name)
            });
        }
    }
}
