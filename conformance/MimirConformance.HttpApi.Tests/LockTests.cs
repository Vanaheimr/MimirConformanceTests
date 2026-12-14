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
using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.HttpApi.Tests
{

    /// <summary>
    /// What a WebDAV lock does to the HTTP API (Mimir README, "Locks"): "The
    /// virtual file system checks the locks, not WebDAV. The JSON API, which
    /// cannot give a token along, finds what is locked Locked (423)" - for
    /// everybody, the lock's holder included. bob takes the locks over WebDAV
    /// in /shared, which every login may write; alice and bob then try the
    /// API. Each test has names of its own, so the locks of one never meet
    /// another.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithWebDav))]
    public sealed class LockTests(String TargetName) : TargetTestBase(TargetName)
    {

        private static readonly Byte[] Before  = Encoding.UTF8.GetBytes("before the lock\n");
        private static readonly Byte[] After   = Encoding.UTF8.GetBytes("after the lock\n");


        #region Helpers

        [SetUp]
        public void RequireLocks()
            => Require(TargetFeatures.WebDav2);

        private async Task Seed(HttpClient Client, String VirtualPath)
        {
            using var response = await Client.Put(VirtualPath, Before);
            Assert.That(response.IsSuccessStatusCode, Is.True, $"PUT {VirtualPath} before the lock: {Code(response)}");
        }

        private async Task Folder(HttpClient Client, String VirtualPath)
        {
            using var response = await Client.Send(HttpMethod.Post, MimirApi.Folders(VirtualPath));
            Assert.That(response.IsSuccessStatusCode, Is.True, $"POST folders{VirtualPath} before the lock: {Code(response)}");
        }

        /// <summary>
        /// 423 with the error "Locked", and a message that names the path as
        /// the login sees it (Mimir README, "The HTTP API").
        /// </summary>
        private static async Task AssertLocked(HttpResponseMessage Response, String VirtualPath, String What)
        {

            var body = await Response.Content.ReadAsStringAsync();

            Assert.That(Code(Response), Is.EqualTo(423), $"{What}: {body}");
            Assert.That(await ErrorOf(Response), Is.EqualTo("Locked"), What);

            using var json = await MimirApi.Json(Response);
            Assert.That(json.RootElement.GetProperty("message").GetString(), Does.Contain(VirtualPath),
                        $"{What}: the message names the path as the login sees it");

        }

        private static async Task<String> ContentOf(HttpClient Client, String VirtualPath)
        {
            using var response = await Client.Get(VirtualPath);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"GET {VirtualPath}");
            return await response.Content.ReadAsStringAsync();
        }

        private static Task<HttpResponseMessage> Move(HttpClient Client, String From, String To, Boolean Overwrite = false)
            => Client.PostJson(MimirApi.Move, new { from = From, to = To, overwrite = Overwrite });

        private static Task<HttpResponseMessage> Delete(HttpClient Client, String VirtualPath, Boolean Recursive = false)
            => Client.Send(HttpMethod.Delete, MimirApi.Files(VirtualPath) + (Recursive ? "?recursive" : ""));

        #endregion


        [Test(Description = "Mimir README, Locks: 'What is locked is changed only with the lock's token' - an upload over a file another login locked over WebDAV is 423 Locked, and the file stays as it was.")]
        public async Task Upload_OverALockedFile_IsLocked_AndChangesNothing()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            var file = "/shared/" + Unique("locked");
            await Seed(alice, file);
            await bob.Lock(file);

            using (var response = await alice.Put(file, After))
                await AssertLocked(response, file, "alice's upload over bob's locked file");

            Assert.That(await ContentOf(alice, file), Is.EqualTo(Encoding.UTF8.GetString(Before)));

        }

        [Test(Description = "Mimir README, Locks: 'The JSON API, which cannot give a token along, finds what is locked Locked (423)' - the lock's holder too.")]
        public async Task TheLockHolder_IsLockedOutOfTheApi_Too()
        {

            using var bob = Target.Basic(Bob);

            var file = "/shared/" + Unique("locked");
            await Seed(bob, file);
            await bob.Lock(file);

            using var response = await bob.Put(file, After);
            await AssertLocked(response, file, "bob's upload over his own locked file");

        }

        [Test(Description = "Mimir README, Locks: a locked file is not removed through the API (423), and is still there.")]
        public async Task Delete_OfALockedFile_IsLocked()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            var name = Unique("locked");
            var file = "/shared/" + name;
            await Seed(alice, file);
            await bob.Lock(file);

            using (var response = await Delete(alice, file))
                await AssertLocked(response, file, "DELETE of the locked file");

            Assert.That(await alice.Names("/shared"), Does.Contain(name));

        }

        [Test(Description = "Mimir README, Locks: a locked file is not moved away through the API (423), and is still where it was.")]
        public async Task Move_OfALockedFile_IsLocked()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            var name = Unique("locked");
            var file = "/shared/" + name;
            await Seed(alice, file);
            await bob.Lock(file);

            using (var response = await Move(alice, file, "/shared/" + Unique("moved")))
                await AssertLocked(response, file, "moving the locked file away");

            Assert.That(await alice.Names("/shared"), Does.Contain(name));

        }

        [Test(Description = "Mimir README, Locks: 'What is locked is changed only with the lock's token' - a move with overwrite onto a locked file would replace it: 423, and the locked file keeps its content.")]
        public async Task Move_OntoALockedFile_IsLocked()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            var locked = "/shared/" + Unique("locked");
            var other  = "/shared/" + Unique("other");
            await Seed(alice, locked);
            await bob.Lock(locked);

            using (var put = await alice.Put(other, After))
                Assert.That(put.IsSuccessStatusCode, Is.True);

            using (var response = await Move(alice, other, locked, Overwrite: true))
                await AssertLocked(response, locked, "moving another file onto the locked one");

            Assert.That(await ContentOf(alice, locked), Is.EqualTo(Encoding.UTF8.GetString(Before)));

        }

        [Test(Description = "Mimir README, Locks: a folder above a locked file is neither removed (DELETE ?recursive) nor moved through the API - 423, and the file is still in it.")]
        public async Task AFolderAboveALockedFile_IsNeitherRemovedNorMoved()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            var folder = "/shared/" + Unique("folder", "");
            var file   = folder + "/inner.txt";
            await Folder(alice, folder);
            await Seed(alice, file);
            await bob.Lock(file);

            using (var response = await Delete(alice, folder, Recursive: true))
                Assert.That(Code(response), Is.EqualTo(423), "DELETE ?recursive of the folder above the locked file: " + await response.Content.ReadAsStringAsync());

            using (var response = await Move(alice, folder, "/shared/" + Unique("moved", "")))
                Assert.That(Code(response), Is.EqualTo(423), "moving the folder above the locked file: " + await response.Content.ReadAsStringAsync());

            Assert.That(await alice.Names(folder), Does.Contain("inner.txt"));

        }

        [Test(Description = "Mimir README, Locks: 'Depth 0 on a directory keeps what is in it: nothing added to it, nothing taken from it without the token' - through the API: no upload of a new file, no new folder, no removing, no moving in or out (423).")]
        public async Task DepthZeroOnAFolder_KeepsWhatIsInIt()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            var folder  = "/shared/" + Unique("folder", "");
            var inside  = folder + "/inside.txt";
            var outside = "/shared/" + Unique("outside");
            await Folder(alice, folder);
            await Seed(alice, inside);
            await Seed(alice, outside);
            await bob.Lock(folder, Collection: true, Depth: "0");

            using (var response = await alice.Put(folder + "/new.txt", After))
                Assert.That(Code(response), Is.EqualTo(423), "a new file in the folder: " + await response.Content.ReadAsStringAsync());

            using (var response = await alice.Send(HttpMethod.Post, MimirApi.Folders(folder + "/new-folder")))
                Assert.That(Code(response), Is.EqualTo(423), "a new folder in the folder: " + await response.Content.ReadAsStringAsync());

            using (var response = await Delete(alice, inside))
                Assert.That(Code(response), Is.EqualTo(423), "removing a file from the folder: " + await response.Content.ReadAsStringAsync());

            using (var response = await Move(alice, inside, "/shared/" + Unique("moved-out")))
                Assert.That(Code(response), Is.EqualTo(423), "moving a file out of the folder: " + await response.Content.ReadAsStringAsync());

            using (var response = await Move(alice, outside, folder + "/moved-in.txt"))
                Assert.That(Code(response), Is.EqualTo(423), "moving a file into the folder: " + await response.Content.ReadAsStringAsync());

            Assert.That(await alice.Names(folder), Is.EqualTo(new[] { "inside.txt" }));

        }

        [Test(Description = "Mimir README, Locks: under Depth 0 on a directory 'A file in it may change' - an upload over a file in it goes through the API.")]
        public async Task DepthZeroOnAFolder_LetsAFileInItChange()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            var folder = "/shared/" + Unique("folder", "");
            var inside = folder + "/inside.txt";
            await Folder(alice, folder);
            await Seed(alice, inside);
            await bob.Lock(folder, Collection: true, Depth: "0");

            using (var response = await alice.Put(inside, After))
                Assert.That(response.IsSuccessStatusCode, Is.True, $"an upload over a file in the folder: {Code(response)} {await response.Content.ReadAsStringAsync()}");

            Assert.That(await ContentOf(alice, inside), Is.EqualTo(Encoding.UTF8.GetString(After)));

        }

        [Test(Description = "RFC 4918 §9.10.3, Mimir README, Locks: Depth infinity locks everything below the directory - an upload over a file two levels down is 423, and so is a new file there.")]
        public async Task DepthInfinityOnAFolder_LocksEverythingBelow()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            var folder = "/shared/" + Unique("folder", "");
            var deep   = folder + "/below";
            var file   = deep + "/deep.txt";
            await Folder(alice, folder);
            await Folder(alice, deep);
            await Seed(alice, file);
            await bob.Lock(folder, Collection: true, Depth: "infinity");

            using (var response = await alice.Put(file, After))
                await AssertLocked(response, file, "an upload over a file below the folder");

            using (var response = await alice.Put(deep + "/new.txt", After))
                Assert.That(Code(response), Is.EqualTo(423), "a new file below the folder: " + await response.Content.ReadAsStringAsync());

        }

        [Test(Description = "RFC 4918 §7: a write lock keeps others from changing, not from reading - the API still lists, reads and heads the locked file.")]
        public async Task Reading_IsNotLocked()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            var name = Unique("locked");
            var file = "/shared/" + name;
            await Seed(alice, file);
            await bob.Lock(file);

            Assert.That(await ContentOf(alice, file),      Is.EqualTo(Encoding.UTF8.GetString(Before)));
            Assert.That(await alice.Names("/shared"),      Does.Contain(name));

            using var head = await alice.Head(file);
            Assert.That(head.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        }

        [Test(Description = "RFC 4918 §9.11, Mimir README, Locks: once UNLOCK has ended the lock, the API changes the file again.")]
        public async Task AfterUnlock_TheApiChangesItAgain()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            var file  = "/shared/" + Unique("locked");
            await Seed(alice, file);
            var token = await bob.Lock(file);

            using (var locked = await alice.Put(file, After))
                Assert.That(Code(locked), Is.EqualTo(423));

            Assert.That(await bob.Unlock(file, token), Is.EqualTo(HttpStatusCode.NoContent), "UNLOCK by the holder");

            using (var response = await alice.Put(file, After))
                Assert.That(response.IsSuccessStatusCode, Is.True, $"the upload after UNLOCK: {Code(response)} {await response.Content.ReadAsStringAsync()}");

            Assert.That(await ContentOf(alice, file), Is.EqualTo(Encoding.UTF8.GetString(After)));

        }

        [Test(Description = "Mimir README, Locks: 'A lock lasts what the client asks for' - one of a second has ended two seconds later, and the API changes the file again.")]
        public async Task AnExpiredLock_LocksNoMore()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            var file = "/shared/" + Unique("locked");
            await Seed(alice, file);
            await bob.Lock(file, Seconds: 1);

            await Task.Delay(TimeSpan.FromSeconds(2.5));

            using var response = await alice.Put(file, After);
            Assert.That(response.IsSuccessStatusCode, Is.True, $"the upload after the lock's time: {Code(response)} {await response.Content.ReadAsStringAsync()}");

        }

        [Test(Description = "Mimir README, Locks: 'A token counts only for the login that took the lock. Another login that gives it along finds the file locked all the same' - over WebDAV, alice with bob's token is 423; bob with it changes the file.")]
        public async Task AToken_CountsOnlyForTheLoginThatTookTheLock()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            var file  = "/shared/" + Unique("locked");
            await Seed(alice, file);
            var token = await bob.Lock(file);

            Assert.That((Int32) await alice.DavPut(file, After, token), Is.EqualTo(423), "alice's WebDAV PUT with bob's token");
            Assert.That(await ContentOf(alice, file),                   Is.EqualTo(Encoding.UTF8.GetString(Before)));

            var status = await bob.DavPut(file, After, token);
            Assert.That(status, Is.EqualTo(HttpStatusCode.NoContent).Or.EqualTo(HttpStatusCode.OK).Or.EqualTo(HttpStatusCode.Created),
                        "bob's WebDAV PUT with his own token");
            Assert.That(await ContentOf(alice, file), Is.EqualTo(Encoding.UTF8.GetString(After)));

        }

    }

}
