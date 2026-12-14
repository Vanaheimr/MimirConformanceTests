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

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.CrossProtocol.Tests
{

    /// <summary>
    /// PLAN §4.5, "One error, three answers": each outcome of the virtual file
    /// system, brought about once over the JSON API and once over WebDAV,
    /// answered as the row of the table says - the API with its error name
    /// (Mimir README, "The HTTP API"), WebDAV with Mimir's DAV:error.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithWebDav))]
    public sealed class ErrorTableTests(String TargetName) : CrossProtocolTestBase(TargetName)
    {

        private static async Task AssertApi(HttpResponseMessage Response, Int32 Status, String Error, String What)
        {
            Assert.That((Int32) Response.StatusCode, Is.EqualTo(Status), $"API, {What}: {await Response.Content.ReadAsStringAsync()}");
            Assert.That(await ErrorOf(Response),     Is.EqualTo(Error),  $"API, {What}");
        }

        private static void AssertDav(DavAnswer Answer, Int32 Status, String What)
        {
            Assert.That(Answer.Code,               Is.EqualTo(Status),                  $"WebDAV, {What}: {Answer}");
            Assert.That(Answer.Xml.Root?.Name,     Is.EqualTo(MimirDav.DAV + "error"),  $"WebDAV, {What}: a DAV:error");
        }


        [Test(Description = "PLAN §4.5: NotFound - API 404 NotFound, WebDAV 404.")]
        public async Task NotFound()
        {

            using var alice = Target.Basic(Alice);
            var path = "/shared/" + Unique("nothing");

            using (var api = await alice.Get(path))
                await AssertApi(api, 404, "NotFound", "GET of nothing");

            AssertDav(await alice.Dav("GET", MimirDav.Route(path)), 404, "GET of nothing");

        }

        [Test(Description = "PLAN §4.5: NotFound includes the invisible mount - carol, without a grant of /teams/sales, gets 404 from both, not 403.")]
        public async Task NotFound_ForAMountTheLoginMayNotSee()
        {

            using var carol = Target.Basic(Carol);

            using (var api = await carol.Get("/teams/sales/q4.txt"))
                await AssertApi(api, 404, "NotFound", "carol and /teams/sales");

            AssertDav(await carol.Dav("GET", MimirDav.Route("/teams/sales/q4.txt")), 404, "carol and /teams/sales");

        }

        [Test(Description = "PLAN §4.5: AccessDenied - API 403 AccessDenied, WebDAV 403: a write into /readonly.")]
        public async Task AccessDenied()
        {

            using var alice = Target.Basic(Alice);

            using (var api = await alice.Put("/readonly/" + Unique("api"), Scenario.SmallText))
                await AssertApi(api, 403, "AccessDenied", "PUT into /readonly");

            AssertDav(await alice.Dav("PUT", MimirDav.Route("/readonly/" + Unique("dav")), "x"), 403, "PUT into /readonly");

        }

        [Test(Description = "Mimir README: removing a mount point or /home is 403 AccessDenied - over WebDAV 403 as well, and it is still there.")]
        public async Task AccessDenied_ForAMountPoint()
        {

            using var alice = Target.Basic(Alice);

            using (var api = await alice.Send(HttpMethod.Delete, MimirApi.Files("/shared") + "?recursive"))
                await AssertApi(api, 403, "AccessDenied", "DELETE of /shared");

            AssertDav(await alice.Dav("DELETE", MimirDav.Route("/shared", Collection: true)), 403, "DELETE of /shared");
            AssertDav(await alice.Dav("DELETE", MimirDav.Route("/home",   Collection: true)), 403, "DELETE of /home");

            Assert.That(await DavStatus(alice, "/shared/small.txt"), Is.EqualTo(207));

        }

        [Test(Description = "PLAN §4.5: exists already - API 409, WebDAV MKCOL 405.")]
        public async Task ExistsAlready()
        {

            using var alice = Target.Basic(Alice);

            using (var api = await alice.Send(HttpMethod.Post, MimirApi.Folders("/shared/folder")))
                Assert.That((Int32) api.StatusCode, Is.EqualTo(409), "API, POST folders of a folder that is there");

            AssertDav(await alice.Dav("MKCOL", MimirDav.Route("/shared/folder", Collection: true)), 405, "MKCOL of a folder that is there");

        }

        [Test(Description = "PLAN §4.5: parent missing - API 409, WebDAV 409.")]
        public async Task ParentMissing()
        {

            using var alice = Target.Basic(Alice);
            var missing = "/shared/" + Unique("missing", "");

            using (var api = await alice.Put(missing + "/file.txt", Scenario.SmallText))
                Assert.That((Int32) api.StatusCode, Is.EqualTo(409), "API, PUT below nothing");

            AssertDav(await alice.Dav("PUT", MimirDav.Route(missing + "/file.txt"), "x"), 409, "PUT below nothing");

        }

        [Test(Description = "PLAN §4.5: CrossMount - API 409 CrossMount ('copy, then remove'), WebDAV 502 (RFC 4918 §9.9.4); neither moves anything.")]
        public async Task CrossMount()
        {

            using var alice = Target.Basic(Alice);

            var name = Unique("across");
            await ApiPut(alice, "/shared/" + name, Scenario.SmallText);

            using (var api = await alice.PostJson(MimirApi.Move, new { from = "/shared/" + name, to = "/home/" + name, overwrite = false }))
                await AssertApi(api, 409, "CrossMount", "POST move into /home");

            AssertDav(await alice.Dav("MOVE", MimirDav.Route("/shared/" + name), null, ("Destination", Target.Url("/home/" + name))), 502, "MOVE into /home");

            Assert.That(await ApiStatus(alice, "/shared/" + name), Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await ApiStatus(alice, "/home/"   + name), Is.EqualTo(HttpStatusCode.NotFound));

        }

        [Test(Description = "PLAN §4.5: Unavailable - API 503 Unavailable, WebDAV 503, both at once.")]
        public async Task Unavailable()
        {

            using var alice = Target.Basic(Alice);

            using (var api = await alice.GetAsync(MimirApi.List("/unavailable")))
                await AssertApi(api, 503, "Unavailable", "GET list of /unavailable");

            AssertDav(await alice.PropFind("/unavailable", Collection: true, Depth: "1"), 503, "PROPFIND of /unavailable");

        }

        [Test(Description = "PLAN §4.5: invalid path - API 400 InvalidPath, WebDAV 400: a device name.")]
        public async Task InvalidPath()
        {

            using var alice = Target.Basic(Alice);

            using (var api = await alice.Put("/shared/CON", Scenario.SmallText))
                await AssertApi(api, 400, "InvalidPath", "PUT of /shared/CON");

            AssertDav(await alice.Dav("PUT", MimirDav.Route("/shared/CON"), "x"), 400, "PUT of /shared/CON");

        }

    }

}
