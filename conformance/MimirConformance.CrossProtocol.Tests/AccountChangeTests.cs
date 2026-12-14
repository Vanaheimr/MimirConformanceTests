/*
 * Copyright (c) 2010-2026 GraphDefined GmbH <achim.friedland@graphdefined.com>
 * This file is part of Vanaheimr Mimir Conformance Tests <https://www.github.com/Vanaheimr/MimirConformanceTests>
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

#region Usings

using System.Net;
using System.Diagnostics;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.CrossProtocol.Tests
{

    /// <summary>
    /// PLAN §4.4, L3: what the administrator changes counts for every protocol
    /// at once - "Every request looks up the login and the mounts anew: a grant
    /// taken away counts at once" (Mimir README) - and the throttle of wrong
    /// passwords is one, whichever protocol they come over ("Signing in is HTTP
    /// Basic, for every client - with the same throttle as every other
    /// sign-in"). Each test gets a target of its own.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithWebDav))]
    public sealed class AccountChangeTests(String TargetName) : CrossProtocolTestBase(TargetName)
    {

        protected override Boolean TargetPerTest => true;

        private void NeedsAdministration()
            => Require(TargetFeatures.Administration);


        #region The administrator's changes, over WebDAV

        [Test(Description = "A grant taken away counts at once over WebDAV: bob, who read /teams/sales through @family, finds it gone - 404, as a mount he may not see - and /dav/ no longer lists /teams.")]
        public async Task AGrantTakenAway_CountsAtOnce_OverWebDav()
        {

            NeedsAdministration();
            using var bob = Target.Basic(Bob);

            Assert.That(await DavStatus(bob, "/teams/sales/q4.txt"), Is.EqualTo(207), "before");

            await Target.Administration!.Grant("/teams/sales", "@family", ScenarioAccess.None);

            Assert.That(await DavStatus(bob, "/teams/sales/q4.txt"), Is.EqualTo(404), "after");

            var root = await bob.PropFind("/", Collection: true, Depth: "1", MimirDav.DAV + "resourcetype");
            Assert.That(root.Hrefs, Does.Not.Contain("/dav/teams/"));

        }

        [Test(Description = "A grant given counts at once over WebDAV: carol may PUT into /readonly as soon as she is granted rw.")]
        public async Task AGrantGiven_CountsAtOnce_OverWebDav()
        {

            NeedsAdministration();
            using var carol = Target.Basic(Carol);

            var file = "/readonly/" + Unique("granted");

            Assert.That(await carol.DavPut(file, Scenario.SmallText), Is.EqualTo(HttpStatusCode.Forbidden), "before");

            await Target.Administration!.Grant("/readonly", "carol", ScenarioAccess.Write);

            Assert.That(await carol.DavPut(file, Scenario.SmallText), Is.EqualTo(HttpStatusCode.Created), "after");

        }

        [Test(Description = "Read only once more: alice's grant of /teams/sales turned down to r - her next WebDAV PUT there is 403, her reads go on.")]
        public async Task AGrantTurnedDown_CountsAtOnce_OverWebDav()
        {

            NeedsAdministration();
            using var alice = Target.Basic(Alice);

            Assert.That(await alice.DavPut("/teams/sales/" + Unique("before"), Scenario.SmallText), Is.EqualTo(HttpStatusCode.Created), "before");

            await Target.Administration!.Grant("/teams/sales", "alice", ScenarioAccess.Read);

            Assert.That(await alice.DavPut("/teams/sales/" + Unique("after"), Scenario.SmallText), Is.EqualTo(HttpStatusCode.Forbidden), "after");
            Assert.That(await DavStatus(alice, "/teams/sales/q4.txt"), Is.EqualTo(207), "reading goes on");

        }

        [Test(Description = "A new password counts at once over WebDAV: the old one is 401, the new one signs in.")]
        public async Task ANewPassword_CountsAtOnce_OverWebDav()
        {

            NeedsAdministration();

            using (var old = Target.Basic(Bob))
                Assert.That(await DavStatus(old, "/", Collection: true), Is.EqualTo(207), "before");

            await Target.Administration!.SetPassword(Bob.Login, "bob-the-new-password");

            using (var old = Target.Basic(Bob))
                Assert.That(await DavStatus(old, "/", Collection: true), Is.EqualTo(401), "the old password");

            using (var fresh = Target.Basic(Bob.Login, "bob-the-new-password"))
                Assert.That(await DavStatus(fresh, "/", Collection: true), Is.EqualTo(207), "the new password");

        }

        [Test(Description = "A login removed is locked out of WebDAV at once (401).")]
        public async Task ARemovedLogin_IsLockedOut_OfWebDav()
        {

            NeedsAdministration();
            using var bob = Target.Basic(Bob);

            Assert.That(await DavStatus(bob, "/", Collection: true), Is.EqualTo(207), "before");

            await Target.Administration!.RemoveLogin(Bob.Login);

            Assert.That(await DavStatus(bob, "/", Collection: true), Is.EqualTo(401), "after");

        }

        #endregion

        #region One throttle

        private static void AssertBlocked(Int32 Status, Stopwatch SinceLastFailure, String What)
        {

            if (Status is 200 or 207 && SinceLastFailure.Elapsed > TimeSpan.FromSeconds(1))
                Assert.Inconclusive("The block after five failures lasts a second, and this machine took longer than that to send the next request.");

            Assert.That(Status, Is.EqualTo(429), What);

        }

        [Test(Description = "PLAN §4.4: 'LoginThrottle is shared across protocols' - five wrong passwords over WebDAV, and the right one at the API's POST session waits (429).")]
        public async Task FiveWrongOverWebDav_ThrottleTheApi()
        {

            using (var wrong = Target.Basic(Alice.Login, "wrong-password"))
                for (var i = 1; i <= 5; i++)
                    Assert.That(await DavStatus(wrong, "/", Collection: true), Is.EqualTo(401), $"wrong password #{i} over WebDAV is free");

            var since = Stopwatch.StartNew();

            using var client   = Target.CreateClient();
            using var response = await client.PostJson(MimirApi.Session, new { login = Alice.Login, password = Alice.Password });

            AssertBlocked((Int32) response.StatusCode, since, "the API's sign-in after five wrong over WebDAV");

        }

        [Test(Description = "PLAN §4.4: the other way round - five wrong passwords at the API, and the right one over WebDAV waits (429).")]
        public async Task FiveWrongAtTheApi_ThrottleWebDav()
        {

            using (var wrong = Target.Basic(Alice.Login, "wrong-password"))
                for (var i = 1; i <= 5; i++)
                {
                    using var response = await wrong.GetAsync(MimirApi.List("/"));
                    Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), $"wrong password #{i} at the API is free");
                }

            var since = Stopwatch.StartNew();

            using var alice = Target.Basic(Alice);
            var answer = await alice.PropFind("/", Collection: true, Depth: "0", MimirDav.DAV + "resourcetype");

            AssertBlocked(answer.Code, since, "WebDAV after five wrong at the API");
            Assert.That(answer.Header("Retry-After"), Is.Not.Null, "Retry-After (RFC 6585 §4)");

        }

        #endregion

    }

}
