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

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.HttpApi.Tests
{

    /// <summary>
    /// Mimir README: "Every request looks up the login and the mounts anew: a
    /// grant taken away counts at once"; sessions end "at once when their login
    /// is removed or gets a new password". Each test gets a target of its own.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.Selected))]
    public sealed class RevocationTests(String TargetName) : TargetTestBase(TargetName)
    {

        protected override Boolean TargetPerTest => true;

        [SetUp]
        public void NeedsAdministration()
            => Require(TargetFeatures.Administration);


        [Test(Description = "A grant taken away counts at once: bob, who read /teams/sales through @family, finds it gone - NotFound, as a mount he may not read - while alice keeps her own grant.")]
        public async Task GrantTakenAway_CountsAtOnce()
        {

            using var bob   = Target.Basic(Bob);
            using var alice = Target.Basic(Alice);

            using (var before = await bob.Get("/teams/sales/q4.txt"))
                Assert.That(before.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            await Target.Administration!.Grant("/teams/sales", "@family", ScenarioAccess.None);

            using (var after = await bob.Get("/teams/sales/q4.txt"))
                Assert.That(after.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            Assert.That(await bob.Names("/"), Does.Not.Contain("teams"), "nothing below /teams is left for bob");

            using (var still = await alice.Get("/teams/sales/q4.txt"))
                Assert.That(still.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        }

        [Test(Description = "A grant given counts at once: carol may write /readonly as soon as she is granted rw.")]
        public async Task GrantGiven_CountsAtOnce()
        {

            using var carol = Target.Basic(Carol);

            var path = "/readonly/" + Unique("granted");

            using (var before = await carol.Put(path, Scenario.SmallText))
                Assert.That(before.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            await Target.Administration!.Grant("/readonly", "carol", ScenarioAccess.Write);

            using (var after = await carol.Put(path, Scenario.SmallText))
                Assert.That(after.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        }

        [Test(Description = "A new password: the old one no longer signs in, the new one does, and a session made with the old one has ended.")]
        public async Task NewPassword_EndsTheOldWays()
        {

            var (session, _) = await SignIn(Bob);

            using (session)
            {

                await Target.Administration!.SetPassword(Bob.Login, "bob-the-new-password");

                using (var old = Target.Basic(Bob))
                using (var response = await old.GetAsync(MimirApi.List("/")))
                    Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), "the old password");

                using (var fresh = Target.Basic(Bob.Login, "bob-the-new-password"))
                using (var response = await fresh.GetAsync(MimirApi.List("/")))
                    Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the new password");

                using (var response = await session.GetAsync(MimirApi.List("/")))
                    Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), "the session from before");

            }

        }

        [Test(Description = "A login removed: neither its password nor its session lets it in any more.")]
        public async Task RemovedLogin_IsLockedOutAtOnce()
        {

            var (session, _) = await SignIn(Bob);

            using (session)
            {

                await Target.Administration!.RemoveLogin(Bob.Login);

                using (var basic = Target.Basic(Bob))
                using (var response = await basic.GetAsync(MimirApi.List("/")))
                    Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), "HTTP Basic");

                using (var response = await session.GetAsync(MimirApi.List("/")))
                    Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), "the session");

            }

        }

    }

}
