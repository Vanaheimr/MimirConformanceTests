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
    /// The rules of the virtual file system as the HTTP API shows them (Mimir
    /// README, "The rules of the virtual file system").
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.Selected))]
    public sealed class VirtualFileSystemTests(String TargetName) : TargetTestBase(TargetName)
    {

        public static IEnumerable<String> Logins => [ "alice", "bob", "carol" ];

        private static ScenarioLogin LoginNamed(String Name)
            => Scenario.Standard.Logins.Single(login => login.Login == Name);


        [TestCaseSource(nameof(Logins))]
        [Description("Mimir README: '/' shows home and every mount the login may read; 'a mount the login may not read does not exist for it'.")]
        public async Task Root_ShowsExactlyHomeAndTheReadableMounts(String Login)
        {

            var login = LoginNamed(Login);

            using var client = Target.Basic(login);

            Assert.That(await client.Names("/"), Is.EqualTo(Target.Scenario.VisibleRoot(login)));

        }

        [Test(Description = "Mimir README: /home is the login's private directory; nobody else's is reachable.")]
        public async Task Home_IsPrivate()
        {

            using var alice = Target.Basic(Alice);
            using var bob   = Target.Basic(Bob);

            using (var own = await alice.Get("/home/notes.txt"))
                Assert.That(own.StatusCode, Is.EqualTo(HttpStatusCode.OK), "alice reads her own notes");

            using (var other = await bob.Get("/home/notes.txt"))
                Assert.That(other.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "/home is bob's own, and alice's notes are not in it");

        }

        public static IEnumerable<TestCaseData> Operations()
        {
            yield return new TestCaseData("GET list")   .SetName("{m}(GET list)");
            yield return new TestCaseData("GET file")   .SetName("{m}(GET files)");
            yield return new TestCaseData("PUT")        .SetName("{m}(PUT files)");
            yield return new TestCaseData("PUT below")  .SetName("{m}(PUT below a file)");
            yield return new TestCaseData("DELETE")     .SetName("{m}(DELETE files)");
            yield return new TestCaseData("FOLDER")     .SetName("{m}(POST folders)");
            yield return new TestCaseData("MOVE from")  .SetName("{m}(POST move from it)");
            yield return new TestCaseData("MOVE to")    .SetName("{m}(POST move onto it)");
        }

        private static async Task<(Int32 Status, String Error)> Attempt(HttpClient Client, String Operation, String Mount)
        {

            var file = Mount + "/secret.txt";

            using var response = Operation switch {
                "GET list"   => await Client.GetAsync(MimirApi.List(Mount)),
                "GET file"   => await Client.Get(file),
                "PUT"        => await Client.Put(file, Scenario.SmallText),
                "PUT below"  => await Client.Put(file + "/below.txt", Scenario.SmallText),
                "DELETE"     => await Client.DeleteAsync(MimirApi.Files(file)),
                "FOLDER"     => await Client.Send(HttpMethod.Post, MimirApi.Folders(Mount + "/sub")),
                "MOVE from"  => await Client.PostJson(MimirApi.Move, new { from = file, to = "/shared/" + Unique("moved"), overwrite = false }),
                "MOVE to"    => await Client.PostJson(MimirApi.Move, new { from = "/shared/small.txt", to = file, overwrite = false }),
                _            => throw new ArgumentException(Operation)
            };

            return ((Int32) response.StatusCode, await ErrorOf(response));

        }

        [TestCaseSource(nameof(Operations))]
        [Description("Mimir README: 'A mount the login may not read does not exist for it - NotFound, not AccessDenied, so its name is not given away.' Whatever bob tries on /private (alice's, with a secret.txt in it) is answered exactly as the same on a path that never was - same status, same error.")]
        public async Task InvisibleMount_IsIndistinguishable_FromAPathThatNeverWas(String Operation)
        {

            using var bob = Target.Basic(Bob);

            var invisible = await Attempt(bob, Operation, "/private");
            var never     = await Attempt(bob, Operation, "/" + Unique("never-was", ""));

            Assert.That(invisible, Is.EqualTo(never));
            Assert.That(invisible.Status, Is.Not.EqualTo(403), "403 would say it is there");

        }

        [Test(Description = "Mimir README: a directory made up above a mount shows only what the login can see below it - /teams is not there for carol.")]
        public async Task MadeUpDirectory_IsNotThere_WhenNothingBelowIsVisible()
        {

            using var carol = Target.Basic(Carol);
            using var list  = await carol.GetAsync(MimirApi.List("/teams"));

            Assert.That(list.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        }

        [TestCase("PUT",    "/teams/new.txt")]
        [TestCase("PUT",    "/new-at-root.txt")]
        [TestCase("FOLDER", "/teams/new-folder")]
        [TestCase("FOLDER", "/new-folder-at-root")]
        [Description("Mimir README: '/' and every directory above a mount are made up by Mimir: read-only - even for a login that may write the mount below.")]
        public async Task MadeUpDirectories_AreReadOnly(String Operation, String Path)
        {

            using var alice = Target.Basic(Alice);

            using var response = Operation == "PUT"
                                     ? await alice.Put(Path, Scenario.SmallText)
                                     : await alice.Send(HttpMethod.Post, MimirApi.Folders(Path));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        }

        [Test(Description = "Mimir README: a read grant lets a login read and nothing else: 403 for writing, and the file stays.")]
        public async Task ReadGrant_ReadsButDoesNotWrite()
        {

            using var bob = Target.Basic(Bob);

            using (var read = await bob.Get("/teams/sales/q4.txt"))
                Assert.That(read.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            using (var put = await bob.Put("/teams/sales/q4.txt", [ 1, 2, 3 ]))
                Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            using (var delete = await bob.DeleteAsync(MimirApi.Files("/teams/sales/q4.txt")))
                Assert.That(delete.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            using var after = await bob.Get("/teams/sales/q4.txt");
            Assert.That(await after.Content.ReadAsByteArrayAsync(), Is.EqualTo(Scenario.SmallText));

        }

        [TestCase("/shared")]
        [TestCase("/home")]
        [TestCase("/teams/sales")]
        [Description("Mimir README: mount points and /home cannot be removed - not even recursively by a login that may write them.")]
        public async Task MountPointsAndHome_CannotBeRemoved(String Path)
        {

            using var alice    = Target.Basic(Alice);
            using var response = await alice.DeleteAsync(MimirApi.Files(Path) + "?recursive");

            Assert.That(Code(response), Is.AnyOf(403, 409), "refused");

            using var list = await alice.GetAsync(MimirApi.List(Path));
            Assert.That(list.StatusCode, Is.EqualTo(HttpStatusCode.OK), Path + " is still there");

        }

        [Test(Description = "Mimir README: mount points and /home cannot be moved.")]
        public async Task MountPoint_CannotBeMoved()
        {

            using var alice    = Target.Basic(Alice);
            using var response = await alice.PostJson(MimirApi.Move, new { from = "/shared", to = "/home/" + Unique("moved-shared", ""), overwrite = false });

            Assert.That(Code(response), Is.AnyOf(403, 409));
            Assert.That(await alice.Names("/"), Does.Contain("shared"));

        }

        [Test(Description = "Mimir README: a move between two storages is refused (CrossMount) rather than turned into a copy - nothing arrives, nothing is lost.")]
        public async Task MoveBetweenMounts_IsRefused_AndNothingIsCopied()
        {

            using var alice = Target.Basic(Alice);

            var name = Unique("cross");

            using (var put = await alice.Put("/home/" + name, Scenario.SmallText))
                Assert.That(Code(put), Is.InRange(200, 299));

            using (var move = await alice.PostJson(MimirApi.Move, new { from = "/home/" + name, to = "/shared/" + name, overwrite = false }))
            {
                Assert.That(Code(move),          Is.InRange(400, 499));
                Assert.That(await ErrorOf(move), Is.EqualTo("CrossMount"));
            }

            using (var source = await alice.Get("/home/" + name))
                Assert.That(source.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the source is still there");

            using (var target = await alice.Get("/shared/" + name))
                Assert.That(target.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "nothing arrived");

        }

        [Test(Description = "Mimir README: a mount whose directory is missing is still listed, and answers Unavailable - 503.")]
        public async Task MissingMount_IsListed_AndAnswers503()
        {

            using var carol = Target.Basic(Carol);

            Assert.That(await carol.Names("/"), Does.Contain("unavailable"));

            using (var list = await carol.GetAsync(MimirApi.List("/unavailable")))
            {
                Assert.That(list.StatusCode,     Is.EqualTo(HttpStatusCode.ServiceUnavailable));
                Assert.That(await ErrorOf(list), Is.EqualTo("Unavailable"));
            }

            using (var put = await carol.Put("/unavailable/x.txt", Scenario.SmallText))
                Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));

        }

        [Test(Description = "Mimir README: errors are {\"error\", \"message\"}; 404 for what is not there.")]
        public async Task Missing_IsNotFound_WithAnErrorBody()
        {

            using var alice    = Target.Basic(Alice);
            using var response = await alice.Get("/shared/" + Unique("missing"));

            Assert.That(response.StatusCode,     Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await ErrorOf(response), Is.EqualTo("NotFound"));

        }

    }

}
