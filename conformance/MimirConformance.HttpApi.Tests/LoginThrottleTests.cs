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

using System.Diagnostics;
using System.Net;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.HttpApi.Tests
{

    /// <summary>
    /// Mimir README: "Five wrong passwords from an address are free; after that
    /// it waits, doubling up to a quarter of an hour." Answered with 429 and
    /// Retry-After (RFC 6585 §4, RFC 9110 §10.2.3). Each test gets a target of
    /// its own: the count is the server's.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.Selected))]
    public sealed class LoginThrottleTests(String TargetName) : TargetTestBase(TargetName)
    {

        protected override Boolean TargetPerTest => true;

        private async Task<Stopwatch> FiveWrongBasic()
        {

            using var wrong = Target.Basic(Alice.Login, "wrong-password");

            for (var i = 1; i <= 5; i++)
            {
                using var response = await wrong.GetAsync(MimirApi.List("/"));
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), $"wrong password #{i} is free");
            }

            return Stopwatch.StartNew();

        }

        private static async Task AssertBlocked(HttpResponseMessage Response, Stopwatch SinceLastFailure)
        {

            if (Response.StatusCode == HttpStatusCode.OK && SinceLastFailure.Elapsed > TimeSpan.FromSeconds(1))
                Assert.Inconclusive("The block after five failures lasts a second, and this machine took longer than that to send the next request.");

            Assert.That(Response.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));

            var retryAfter = Response.Headers.RetryAfter;
            Assert.That(retryAfter?.Delta, Is.Not.Null, "Retry-After as delay-seconds");
            Assert.That(retryAfter!.Delta!.Value, Is.GreaterThanOrEqualTo(TimeSpan.FromSeconds(1)));

            await Task.CompletedTask;

        }

        [Test(Description = "After five wrong passwords even the right one waits: 429 with Retry-After.")]
        public async Task AfterFiveWrong_EvenTheRightPasswordWaits()
        {

            var since = await FiveWrongBasic();

            using var right    = Target.Basic(Alice);
            using var response = await right.GetAsync(MimirApi.List("/"));

            await AssertBlocked(response, since);

        }

        [Test(Description = "The count is per address, not per way in: five wrong POST session, then HTTP Basic with the right password is 429.")]
        public async Task TheCount_IsShared_BetweenSessionAndBasic()
        {

            using var client = Target.CreateClient();

            for (var i = 1; i <= 5; i++)
            {
                using var response = await client.PostJson(MimirApi.Session, new { login = Alice.Login, password = "wrong-password" });
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            }

            var since = Stopwatch.StartNew();

            using var right    = Target.Basic(Alice);
            using var blocked  = await right.GetAsync(MimirApi.List("/"));

            await AssertBlocked(blocked, since);

        }

        [Test(Description = "The wait ends: after Retry-After the right password is let in again.")]
        [Category(TestCategories.Slow)]
        public async Task TheWait_Ends()
        {

            var since = await FiveWrongBasic();

            using var right = Target.Basic(Alice);

            TimeSpan wait;

            using (var blocked = await right.GetAsync(MimirApi.List("/")))
            {
                await AssertBlocked(blocked, since);
                wait = blocked.Headers.RetryAfter!.Delta!.Value;
            }

            await Task.Delay(wait + TimeSpan.FromMilliseconds(300));

            using var after = await right.GetAsync(MimirApi.List("/"));
            Assert.That(after.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        }

    }

}
