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
using System.Net.Http.Headers;
using System.Net.Http.Json;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.HttpApi.Tests
{

    /// <summary>
    /// Who is let in: GET status without a login, HTTP Basic for clients that
    /// are no browser (RFC 7617), the 401 challenge (RFC 9110 §11.6.1,
    /// §15.5.2), and the session cookie (Mimir README, RFC 6265bis).
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.Selected))]
    public sealed class AuthenticationTests(String TargetName) : TargetTestBase(TargetName)
    {

        [Test(Description = "Mimir README: GET status is the only request without a login.")]
        public async Task Status_AnswersWithoutLogin()
        {

            using var client   = Target.CreateClient();
            using var response = await client.GetAsync(MimirApi.Status);

            Assert.That(response.StatusCode,                        Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/json"));

        }

        [Test(Description = "RFC 9110 §15.5.2: a 401 MUST carry WWW-Authenticate; RFC 7617 §2: the Basic challenge carries a realm.")]
        public async Task NoCredentials_401_WithBasicChallengeAndRealm()
        {

            using var client   = Target.CreateClient();
            using var response = await client.GetAsync(MimirApi.List("/"));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            var basic = response.Headers.WwwAuthenticate.SingleOrDefault(challenge => challenge.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase));

            Assert.That(basic,            Is.Not.Null, "a Basic challenge");
            Assert.That(basic!.Parameter, Does.Contain("realm=").IgnoreCase, "RFC 7617 §2: realm is REQUIRED");

        }

        [Test(Description = "RFC 9110 §15.5.2: 'The server generating a 401 response MUST send a WWW-Authenticate header field containing at least one challenge' - also when the request comes from a browser (Sec-Fetch-Site), where Mimir leaves the Basic challenge out on purpose.")]
        public async Task BrowserRequest_401_StillCarriesAChallenge()
        {

            using var client   = Target.CreateClient();
            using var response = await client.Send(HttpMethod.Get, MimirApi.List("/"), request => request.Headers.Add("Sec-Fetch-Site", "same-origin"));

            Assert.That(response.StatusCode,               Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(response.Headers.WwwAuthenticate,  Is.Not.Empty, "at least one challenge - any scheme but Basic keeps the browser's dialog away");
            Assert.That(response.Headers.WwwAuthenticate.Any(challenge => challenge.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase)),
                        Is.False, "Mimir README: only clients that are no browser are challenged for Basic");
            Assert.That(response.Headers.WwwAuthenticate.Select(challenge => challenge.Scheme), Does.Contain("MimirSession"),
                        "Mimir README: 'a 401 to a browser challenges for MimirSession'");

        }

        [Test(Description = "RFC 9110 §15.5.2 and Mimir README: a wrong password at the browser's sign-in is a 401 that challenges for MimirSession - never for Basic, which would pop up the browser's own dialog over the sign-in page.")]
        public async Task BrowserSignIn_WrongPassword_ChallengesForMimirSession()
        {

            using var client   = Target.CreateClient();
            using var response = await client.Send(HttpMethod.Post, MimirApi.Session, request => {
                                                       request.Headers.Add("Sec-Fetch-Site", "same-origin");
                                                       request.Content = JsonContent.Create(new { login = Alice.Login, password = "not-the-password" });
                                                   });

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(response.Headers.WwwAuthenticate.Select(challenge => challenge.Scheme), Is.EqualTo(new[] { "MimirSession" }));

        }

        [Test(Description = "RFC 9110 §15.5.2: wrong credentials are answered with 401, and an unknown login exactly as a wrong password - nothing tells which logins exist.")]
        public async Task WrongPassword_And_UnknownLogin_AreAnsweredAlike()
        {

            using var wrong    = Target.Basic(Alice.Login, "not-the-password");
            using var unknown  = Target.Basic("nobody-" + Guid.NewGuid().ToString("N")[..6], "not-the-password");

            using var a = await wrong.  GetAsync(MimirApi.List("/"));
            using var b = await unknown.GetAsync(MimirApi.List("/"));

            Assert.That(a.StatusCode,  Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(b.StatusCode,  Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(await a.Content.ReadAsStringAsync(), Is.EqualTo(await b.Content.ReadAsStringAsync()));

        }

        [Test(Description = "RFC 7617: the right login as HTTP Basic is let in.")]
        public async Task RightPassword_IsLetIn()
        {

            using var client   = Target.Basic(Alice);
            using var response = await client.GetAsync(MimirApi.List("/"));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        }

        [Test(Description = "Mimir README: POST session gives a session cookie, HttpOnly, SameSite=Strict, and over TLS Secure with the __Host- prefix - which RFC 6265bis §4.1.3.2 allows only with Secure, Path=/ and no Domain.")]
        public async Task Session_Cookie_HasTheAttributesTheReadmePromises()
        {

            using var client   = Target.CreateClient();
            using var response = await client.PostJson(MimirApi.Session, new { login = Alice.Login, password = Alice.Password });

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            var cookie     = response.Headers.GetValues("Set-Cookie").Single();
            var attributes = cookie.Split(';').Skip(1).Select(attribute => attribute.Trim()).ToArray();
            var name       = cookie[..cookie.IndexOf('=')];

            Assert.That(attributes, Has.Some.EqualTo("HttpOnly").IgnoreCase);
            Assert.That(attributes, Has.Some.EqualTo("SameSite=Strict").IgnoreCase);

            if (Target.Features.HasFlag(TargetFeatures.Tls))
            {
                Assert.That(name,       Does.StartWith("__Host-"));
                Assert.That(attributes, Has.Some.EqualTo("Secure").IgnoreCase);
                Assert.That(attributes, Has.Some.EqualTo("Path=/").IgnoreCase);
                Assert.That(attributes, Has.None.StartsWith("Domain=").IgnoreCase);
            }
            else
                Assert.That(attributes, Has.None.EqualTo("Secure").IgnoreCase, "a Secure cookie over plain HTTP would never come back");

        }

        [Test(Description = "Mimir README: GET session says who is signed in; DELETE session signs out, and the cookie is worth nothing afterwards.")]
        public async Task Session_SignIn_Who_SignOut()
        {

            var (client, cookies) = await SignIn(Alice);

            using (client)
            {

                // The cookie as it was, to be sent again after signing out: a
                // jar that forgets it would make the last check pass for the
                // client's sake, not the server's.
                var cookieHeader = cookies.GetCookieHeader(Target.HttpBase);

                using (var who = await client.GetAsync(MimirApi.Session))
                {
                    Assert.That(who.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                    using var json = await MimirApi.Json(who);
                    Assert.That(json.RootElement.GetProperty("login").GetString(), Is.EqualTo(Alice.Login));
                }

                using (var list = await client.GetAsync(MimirApi.List("/")))
                    Assert.That(list.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the cookie signs requests in");

                using (var signOut = await client.DeleteAsync(MimirApi.Session))
                    Assert.That(Code(signOut), Is.InRange(200, 299));

                using var replay = Target.CreateClient();
                using (var after = await replay.Send(HttpMethod.Get, MimirApi.List("/"), request => request.Headers.Add("Cookie", cookieHeader)))
                    Assert.That(after.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), "the old cookie after DELETE session");

            }

        }

    }

}
