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

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.WebDav.Tests
{

    /// <summary>
    /// The WebDAV column of PLAN §4.5, "One error, three answers": what the
    /// virtual file system refuses, as RFC 4918 answers it - with Mimir's
    /// DAV:error body and its message. And signing in (Mimir README,
    /// "WebDAV"): "HTTP Basic, for every client ... OPTIONS answers without:
    /// clients ask it first."
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithWebDav))]
    public sealed class StatusCodeTests(String TargetName) : WebDavTestBase(TargetName)
    {

        #region Signing in

        [Test(Description = "Mimir README: 'OPTIONS answers without' signing in - 200 with DAV: 1, 2 (RFC 4918 §10.1) and the methods in Allow.")]
        public async Task Options_AnswersWithoutSigningIn()
        {

            using var anonymous = Target.CreateClient();

            var answer = await anonymous.Dav("OPTIONS", MimirDav.Route("/", Collection: true));

            Assert.That(answer.Code, Is.EqualTo(200), answer.ToString());
            Assert.That(answer.Header("DAV")?.Replace(" ", ""), Is.EqualTo("1,2"));

            foreach (var method in new[] { "PROPFIND", "PROPPATCH", "MKCOL", "COPY", "MOVE", "LOCK", "UNLOCK" })
                Assert.That(answer.Header("Allow"), Does.Contain(method));

        }

        [Test(Description = "Mimir README: 'Signing in is HTTP Basic' - PROPFIND without a login is 401 with a Basic challenge (RFC 7617), in UTF-8.")]
        public async Task WithoutALogin_Is401_WithABasicChallenge()
        {

            using var anonymous = Target.CreateClient();

            var answer = await anonymous.PropFind("/", Collection: true);

            Assert.That(answer.Code, Is.EqualTo(401), answer.ToString());
            Assert.That(answer.Header("WWW-Authenticate"), Does.StartWith("Basic realm=").And.Contain("charset=\"UTF-8\""));

        }

        [Test(Description = "Mimir README: a wrong password over WebDAV is 401, as anywhere.")]
        public async Task AWrongPassword_Is401()
        {

            using var wrong = Target.Basic(Alice.Login, "not-alices-password");

            Assert.That((await wrong.PropFind("/", Collection: true)).Code, Is.EqualTo(401));

        }

        #endregion

        #region PLAN §4.5, the WebDAV column

        [Test(Description = "PLAN §4.5: NotFound is 404 - and a mount the login may not read is not found either: carol's /teams.")]
        public async Task NotFound_Is404()
        {

            using var alice = Target.Basic(Alice);
            using var carol = Target.Basic(Carol);

            AssertError(await alice.Dav("GET",      MimirDav.Route("/shared/" + Unique("nothing"))), 404, "GET of nothing");
            AssertError(await carol.Dav("PROPFIND", MimirDav.Route("/teams/sales/q4.txt"), null, ("Depth", "0")), 404, "carol and /teams");

        }

        [Test(Description = "PLAN §4.5: AccessDenied is 403 - PUT, MKCOL, DELETE and MOVE in /readonly, which everybody may only read.")]
        public async Task AccessDenied_Is403()
        {

            using var alice = Target.Basic(Alice);

            AssertError(await alice.Dav("PUT",    MimirDav.Route("/readonly/" + Unique("put")), "x"),                 403, "PUT in /readonly");
            AssertError(await alice.Dav("MKCOL",  MimirDav.Route("/readonly/" + Unique("mkcol", ""), true)),          403, "MKCOL in /readonly");
            AssertError(await alice.Dav("DELETE", MimirDav.Route("/readonly/readme.txt")),                            403, "DELETE in /readonly");
            AssertError(await alice.Dav("MOVE",   MimirDav.Route("/readonly/readme.txt"), null, Destination("/readonly/moved.txt")), 403, "MOVE in /readonly");

            Assert.That(await ContentOf(alice, "/readonly/readme.txt"), Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "PLAN §4.5, RFC 4918 §9.3.1: MKCOL where something is, is 405.")]
        public async Task MkcolWhereSomethingIs_Is405()
        {

            using var alice = Target.Basic(Alice);

            AssertError(await alice.Dav("MKCOL", MimirDav.Route("/shared/folder", true)),  405, "MKCOL of a folder that is there");
            AssertError(await alice.Dav("MKCOL", MimirDav.Route("/shared/small.txt")),     405, "MKCOL of a file that is there");

        }

        [Test(Description = "PLAN §4.5, RFC 4918 §9.3.1, §9.7.1: where the parent is missing, MKCOL and PUT are 409.")]
        public async Task AMissingParent_Is409()
        {

            using var alice = Target.Basic(Alice);

            var missing = "/shared/" + Unique("missing", "");

            AssertError(await alice.Dav("MKCOL", MimirDav.Route(missing + "/sub", true)),   409, "MKCOL below nothing");
            AssertError(await alice.Dav("PUT",   MimirDav.Route(missing + "/file.txt"), "x"), 409, "PUT below nothing");

        }

        [Test(Description = "PLAN §4.5: 'exists already' is 412 for COPY and MOVE with Overwrite: F (RFC 4918 §10.6).")]
        public async Task ExistsAlready_WithOverwriteF_Is412()
        {

            using var alice = Target.Basic(Alice);

            var target = "/shared/" + Unique("exists");
            await Seed(alice, target);

            AssertError(await alice.Dav("COPY", MimirDav.Route("/shared/small.txt"), null, Destination(target), ("Overwrite", "F")), 412, "COPY with Overwrite: F");
            Assert.That(await ContentOf(alice, target), Is.EqualTo(Before));

        }

        [Test(Description = "PLAN §4.5: Unavailable is 503 - /unavailable, whose directory is missing, answers at once and does not hang.")]
        public async Task Unavailable_Is503()
        {

            using var alice = Target.Basic(Alice);

            AssertError(await alice.PropFind("/unavailable", Collection: true, Depth: "1"),                      503, "PROPFIND of /unavailable");
            AssertError(await alice.Dav("PUT", MimirDav.Route("/unavailable/" + Unique("put")), "x"),            503, "PUT in /unavailable");

        }

        [TestCase("/dav/shared/%2e%2e/home/x.txt", TestName = "{m}(a dot-dot segment)")]
        [TestCase("/dav/shared/a%2fb.txt",         TestName = "{m}(a slash in a segment)")]
        [TestCase("/dav/shared/a%00b.txt",         TestName = "{m}(NUL)")]
        [TestCase("/dav/shared/a%5cb.txt",         TestName = "{m}(a backslash)")]
        [TestCase("/dav/shared/CON",               TestName = "{m}(a device name)")]
        [Description("PLAN §4.5: an invalid path is 400 - sent byte for byte, so that no client library tidies it first. A PROPFIND without a body: a body the server never reads would race its answer with a reset.")]
        public async Task AnInvalidPath_Is400(String RequestTarget)
        {

            var response = await RawHttp.Exchange(Target,
                                                  RawHttp.Head(Target, "PROPFIND", RequestTarget,
                                                               "Authorization: " + MimirApi.BasicCredentials(Alice.Login, Alice.Password),
                                                               "Depth: 0",
                                                               "Content-Length: 0",
                                                               "Connection: close"));

            Assert.That(response.StatusCode, Is.EqualTo(400), response.StatusLine);

        }

        [Test(Description = "RFC 4918 §9.6.1: DELETE removes a folder with all in it - Depth other than infinity is a bad request (400), and removes nothing.")]
        public async Task DeleteWithDepth0_Is400()
        {

            using var alice = Target.Basic(Alice);

            var folder = "/shared/" + Unique("delete-depth", "");
            await Collection(alice, folder);
            await Seed(alice, folder + "/inner.txt");

            AssertError(await alice.Dav("DELETE", MimirDav.Route(folder, true), null, ("Depth", "0")), 400, "DELETE with Depth: 0");
            Assert.That(await ContentOf(alice, folder + "/inner.txt"), Is.EqualTo(Before));

            var removed = await alice.Dav("DELETE", MimirDav.Route(folder, true));
            Assert.That(removed.Code, Is.EqualTo(204), "DELETE without Depth removes it all: " + removed);
            Assert.That(await Exists(alice, folder, Collection: true), Is.False);

        }

        [Test(Description = "Mimir README: 'A PUT with Content-Range is refused' (RFC 9110 §14.5) - 400, and the file is as it was.")]
        public async Task APutWithContentRange_Is400()
        {

            using var alice = Target.Basic(Alice);

            var file    = "/shared/" + Unique("content-range");
            await Seed(alice, file);

            var request = new HttpRequestMessage(HttpMethod.Put, MimirDav.Route(file)) { Content = new ByteArrayContent("XY"u8.ToArray()) };
            request.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(0, 1, 7);

            using var response = await alice.SendAsync(request);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await ContentOf(alice, file), Is.EqualTo(Before));

        }

        #endregion

    }

}
