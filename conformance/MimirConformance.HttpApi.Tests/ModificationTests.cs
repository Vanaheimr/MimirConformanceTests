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
using System.Security.Cryptography;
using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.HttpApi.Tests
{

    /// <summary>
    /// Changing things: uploads, folders, removing and moving (Mimir README,
    /// "The HTTP API": "409 for what exists already, is missing its parent or
    /// is not empty"; uploads "streamed to the disk and put in place once
    /// complete").
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.Selected))]
    public sealed class ModificationTests(String TargetName) : TargetTestBase(TargetName)
    {

        [Test(Description = "Mimir README: PUT below a directory that is not there is 409.")]
        public async Task Put_ParentMissing_Is409()
        {

            using var alice    = Target.Basic(Alice);
            using var response = await alice.Put("/shared/" + Unique("no-such-folder", "") + "/x.txt", Scenario.SmallText);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            await ErrorOf(response);

        }

        [Test(Description = "Mimir README: 'a path after a route is a path of the virtual file system as the login sees it' - so is the path an error message names. A missing parent below /shared is named '/shared/...', not by its path inside the mount.")]
        public async Task ErrorMessage_NamesThePath_AsTheLoginSeesIt()
        {

            using var alice = Target.Basic(Alice);

            var folder = Unique("no-such-folder", "");

            using var response = await alice.Put("/shared/" + folder + "/x.txt", Scenario.SmallText);
            using var json     = await MimirApi.Json(response);

            Assert.That(json.RootElement.GetProperty("message").GetString(),
                        Is.EqualTo($"There is no directory '/shared/{folder}' to write 'x.txt' into."));

        }

        [Test(Description = "Mimir README: PUT onto a directory is 409 (it exists already, and not as a file); the directory stays.")]
        public async Task Put_OntoADirectory_Is409()
        {

            using var alice    = Target.Basic(Alice);
            using var response = await alice.Put("/shared/folder", Scenario.SmallText);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await alice.Names("/shared/folder"), Does.Contain("inner.txt"));

        }

        [Test(Description = "RFC 9110 §9.3.4: an empty upload is a file of length 0, read back with Content-Length: 0.")]
        public async Task Put_Empty_IsAFileOfLengthZero()
        {

            using var alice = Target.Basic(Alice);

            var path = "/shared/" + Unique("empty");

            using (var put = await alice.Put(path, [ ]))
                Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.Created));

            using var get = await alice.Get(path);
            Assert.That(get.StatusCode,                    Is.EqualTo(HttpStatusCode.OK));
            Assert.That(get.Content.Headers.ContentLength, Is.EqualTo(0));

        }

        [Test(Description = "A large upload arrives byte for byte (SHA-256 of 8 MiB of random data).")]
        public async Task Put_Large_RoundTrips()
        {

            var content = RandomNumberGenerator.GetBytes(8 * 1024 * 1024);

            using var alice = Target.Basic(Alice);

            var path = "/shared/" + Unique("large", ".bin");

            using (var put = await alice.Put(path, content))
                Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.Created));

            using var get = await alice.Get(path);
            Assert.That(SHA256.HashData(await get.Content.ReadAsByteArrayAsync()), Is.EqualTo(SHA256.HashData(content)));

        }

        [Test(Description = "Mimir README: an upload is put in place once complete - a body that ends before its Content-Length leaves the old file as it was.")]
        public async Task Put_BrokenOff_LeavesTheOldFile()
        {

            using var alice = Target.Basic(Alice);

            var path = "/shared/" + Unique("broken");

            using (var put = await alice.Put(path, Scenario.SmallText))
                Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.Created));

            await RawHttp.Exchange(Target,
                                   RawHttp.Head(Target, "PUT", MimirApi.Files(path).Insert(0, "/"),
                                                "Authorization: " + MimirApi.BasicCredentials(Alice.Login, Alice.Password),
                                                "Content-Length: 100000"),
                                   Body:               new Byte[5000],
                                   CloseAfterSending:  true);

            // The server learns of the end of the connection asynchronously.
            await Task.Delay(500);

            using var get = await alice.Get(path);
            Assert.That(await get.Content.ReadAsByteArrayAsync(), Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "Mimir README: an upload is put in place once complete - a new file broken off is not there at all, not half of it.")]
        public async Task Put_BrokenOff_NewFile_IsNotThere()
        {

            using var alice = Target.Basic(Alice);

            var path = "/shared/" + Unique("broken-new");

            await RawHttp.Exchange(Target,
                                   RawHttp.Head(Target, "PUT", MimirApi.Files(path).Insert(0, "/"),
                                                "Authorization: " + MimirApi.BasicCredentials(Alice.Login, Alice.Password),
                                                "Content-Length: 100000"),
                                   Body:               new Byte[5000],
                                   CloseAfterSending:  true);

            await Task.Delay(500);

            using var get = await alice.Get(path);
            Assert.That(get.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        }

        [Test(Description = "Mimir README: POST folders makes a directory; again over it is 409; below a missing parent is 409.")]
        public async Task Folders()
        {

            using var alice = Target.Basic(Alice);

            var path = "/shared/" + Unique("folder", "");

            using (var make = await alice.Send(HttpMethod.Post, MimirApi.Folders(path)))
                Assert.That(Code(make), Is.AnyOf(200, 201));

            using (var again = await alice.Send(HttpMethod.Post, MimirApi.Folders(path)))
                Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

            using (var orphan = await alice.Send(HttpMethod.Post, MimirApi.Folders("/shared/" + Unique("missing", "") + "/child")))
                Assert.That(orphan.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

        }

        [Test(Description = "Mimir README: DELETE removes a file or an empty directory; one that is not empty is 409 without ?recursive, and goes with it.")]
        public async Task Delete()
        {

            using var alice = Target.Basic(Alice);

            var folder = "/shared/" + Unique("tree", "");

            using (var make = await alice.Send(HttpMethod.Post, MimirApi.Folders(folder)))
                Assert.That(Code(make), Is.AnyOf(200, 201));

            using (var put = await alice.Put(folder + "/leaf.txt", Scenario.SmallText))
                Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.Created));

            using (var notEmpty = await alice.DeleteAsync(MimirApi.Files(folder)))
                Assert.That(notEmpty.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

            Assert.That(await alice.Names(folder), Does.Contain("leaf.txt"), "nothing went");

            using (var recursive = await alice.DeleteAsync(MimirApi.Files(folder) + "?recursive"))
                Assert.That(Code(recursive), Is.InRange(200, 299));

            using (var gone = await alice.GetAsync(MimirApi.List(folder)))
                Assert.That(gone.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            using (var again = await alice.DeleteAsync(MimirApi.Files(folder)))
                Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        }

        [Test(Description = "Mimir README: POST move renames within a mount; onto an existing name it is 409 unless overwrite is set; below a missing parent it is 409.")]
        public async Task Move()
        {

            using var alice = Target.Basic(Alice);

            var a = "/shared/" + Unique("move-a");
            var b = "/shared/" + Unique("move-b");

            using (var put = await alice.Put(a, Encoding.UTF8.GetBytes("A")))
                Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.Created));

            using (var put = await alice.Put(b, Encoding.UTF8.GetBytes("B")))
                Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.Created));

            using (var clash = await alice.PostJson(MimirApi.Move, new { from = a, to = b, overwrite = false }))
                Assert.That(clash.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

            using (var get = await alice.Get(b))
                Assert.That(await get.Content.ReadAsStringAsync(), Is.EqualTo("B"), "the target is untouched");

            using (var orphan = await alice.PostJson(MimirApi.Move, new { from = a, to = "/shared/" + Unique("missing", "") + "/x.txt", overwrite = false }))
                Assert.That(orphan.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

            using (var overwrite = await alice.PostJson(MimirApi.Move, new { from = a, to = b, overwrite = true }))
                Assert.That(Code(overwrite), Is.InRange(200, 299));

            using (var get = await alice.Get(b))
                Assert.That(await get.Content.ReadAsStringAsync(), Is.EqualTo("A"));

            using (var source = await alice.Get(a))
                Assert.That(source.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        }

        [Test(Description = "RFC 9110 §15.5.6: a method the resource does not support is 405, and a 405 MUST carry Allow.")]
        public async Task UnsupportedMethod_Is405_WithAllow()
        {

            using var alice    = Target.Basic(Alice);
            using var response = await alice.Send(HttpMethod.Patch, MimirApi.Files("/shared/small.txt"));

            Assert.That(response.StatusCode,              Is.EqualTo(HttpStatusCode.MethodNotAllowed));
            Assert.That(response.Content.Headers.Allow,   Is.Not.Empty);

        }

    }

}
