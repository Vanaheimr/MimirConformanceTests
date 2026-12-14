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
using System.Diagnostics;
using System.Text.RegularExpressions;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.WebDav.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// L2 with cadaver (github.com/notroj/cadaver, built in ~/libs/cadaver
    /// against its bundled neon): the steps of PLAN §4.4 as a person at
    /// cadaver's prompt takes them. cadaver reads its commands from stdin and
    /// its login from ~/.netrc; over TLS it trusts the target's certificate
    /// alone (SSL_CERT_FILE) - without a terminal it would refuse any other.
    /// Each command it ends with "succeeded." or "failed:" and the error.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithWebDav))]
    [Category(TestCategories.WSL)]
    public sealed partial class CadaverTests(String TargetName) : LinuxClientFixture(TargetName)
    {

        private const String Cadaver = "$HOME/libs/cadaver/cadaver";

        protected override async Task<String?> WhyNotReady()
        {
            var (code, _, _) = await LinuxPeer.RunAsync($"test -x \"{Cadaver}\"", TimeSpan.FromSeconds(30));
            return code == 0
                       ? null
                       : "cadaver is not built in ~/libs/cadaver - in Linux run: tools/clone-externals.sh cadaver && tools/build-cadaver.sh";
        }


        #region Running cadaver

        /// <summary>
        /// What one command of cadaver came to: succeeded, or failed with the
        /// error neon gave.
        /// </summary>
        private sealed record Outcome(Boolean Succeeded, String Error);

        private sealed record Session(String Output, IReadOnlyList<Outcome> Outcomes)
        {
            public override String ToString()
                => "--- cadaver ---\n" + Output;
        }

        [GeneratedRegex(@"succeeded\.|failed:\s*\n?(?<error>[^\n]*)")]
        private static partial Regex OutcomeOf();

        /// <summary>
        /// cadaver, signed in as the login with the password given (its own
        /// where none is), at the URL of /dav plus the path, running the
        /// commands and then quitting.
        /// </summary>
        private async Task<Session> Run(ScenarioLogin Login, IEnumerable<String> Commands, String Path = "", String? Password = null, Boolean TrustTheCertificate = true)
        {

            var host   = new Uri(DavUrl).Host;
            var home   = $"{Work}/cadaver-{Login.Login}-{Guid.NewGuid():N}";
            var script = String.Join("\n", Commands.Append("quit")) + "\n";
            var netrc  = $"machine {host}\nlogin {Login.Login}\npassword {Password ?? Login.Password}\n";

            await Linux($"mkdir -p {LinuxPeer.Quote(home)}");
            await WriteLinuxFile(home + "/.netrc",  Encoding.UTF8.GetBytes(netrc));
            await WriteLinuxFile(home + "/script",  Encoding.UTF8.GetBytes(script));

            var tls = CertificateFile is null || !TrustTheCertificate ? "" : $"SSL_CERT_FILE={LinuxPeer.Quote(CertificateFile)} ";

            var (_, stdout, stderr) = await LinuxPeer.RunAsync(
                                          $"cd {LinuxPeer.Quote(home)} && chmod 600 .netrc && HOME={LinuxPeer.Quote(home)} {tls}timeout 300 \"{Cadaver}\" {LinuxPeer.Quote(DavUrl + Path)} < script 2>&1",
                                          TimeSpan.FromMinutes(6));

            var output = stdout + stderr;

            TestContext.Out.WriteLine(output);

            return new Session(output,
                               [ .. OutcomeOf().Matches(output).Select(match => new Outcome(match.Value.StartsWith("succeeded"), match.Groups["error"].Value.Trim())) ]);

        }

        private static void AssertOutcomes(Session Session, params Boolean[] Expected)
            => Assert.That(Session.Outcomes.Select(outcome => outcome.Succeeded), Is.EqualTo(Expected), Session.ToString());

        #endregion


        #region 1. Signing in, 2. listing

        [Test(Description = "PLAN §4.4 L2 steps 1 and 2: alice signs in with her password from .netrc and lists /dav/ - her home and the mounts she may read; over TLS the target's certificate is verified.")]
        public async Task SignIn_AndList_TheMounts()
        {

            var session = await Run(Alice, [ "ls" ]);

            AssertOutcomes(session, true);

            foreach (var mount in Target.Scenario.Mounts.Where(mount => Scenario.MayRead(Alice, mount)))
                Assert.That(session.Output, Does.Contain("Coll:   " + mount.Path.Split('/', StringSplitOptions.RemoveEmptyEntries)[0]), session.ToString());

            Assert.That(session.Output, Does.Contain("Coll:   home"), session.ToString());

        }

        [Test(Description = "Over TLS the certificate is verified, not waved through: without the target's certificate to trust, cadaver rejects it and lists nothing.")]
        public async Task OverTls_AnUntrustedCertificate_IsRejected()
        {

            if (CertificateFile is null)
                Assert.Ignore($"Target '{Target.Name}' speaks plain HTTP.");

            var session = await Run(Alice, [ "ls" ], TrustTheCertificate: false);

            Assert.That(session.Output, Does.Contain("Certificate rejected"), session.ToString());
            Assert.That(session.Output, Does.Not.Contain("readonly"),         session.ToString());

        }

        [Test(Description = "PLAN §4.4 L2 step 1: a wrong password is not let in - cadaver reports the 401 and lists nothing.")]
        public async Task AWrongPassword_IsNotLetIn()
        {

            var session = await Run(Alice, [ "ls" ], Password: "not-alices-password");

            Assert.That(session.Output,   Does.Contain("401").Or.Contain("uthentication"), session.ToString());
            Assert.That(session.Output,   Does.Not.Contain("readonly"),                    session.ToString());
            Assert.That(session.Outcomes.Any(outcome => outcome.Succeeded), Is.False,      session.ToString());

        }

        [Test(Description = "PLAN §4.4 L2 step 2: carol, without a grant of /teams, does not see it.")]
        public async Task Carol_DoesNotSeeTeams()
        {

            var session = await Run(Carol, [ "ls" ]);

            AssertOutcomes(session, true);
            Assert.That(session.Output, Does.Contain("shared"));
            Assert.That(session.Output, Does.Not.Contain("teams"), session.ToString());

        }

        #endregion

        #region 3. mkdir, upload, download

        [Test(Description = "PLAN §4.4 L2 step 3: mkcol, put of a small and a 20 MiB file, get of both back - the same SHA-256 in Linux and over the API.")]
        public async Task Mkcol_Put_Get_SameBytes()
        {

            var stem   = Unique("cadaver", "");
            var folder = "shared/" + stem;
            await WriteLinuxFile($"{Work}/small-{stem}", Scenario.SmallText);
            var big    = await RandomLinuxFile($"{Work}/big-{stem}", 20);

            var session = await Run(Alice, [
                              $"mkcol {folder}",
                              $"put {Work}/small-{stem} {folder}/small.txt",
                              $"put {Work}/big-{stem} {folder}/big.bin",
                              $"get {folder}/small.txt {Work}/small-back-{stem}",
                              $"get {folder}/big.bin {Work}/big-back-{stem}"
                          ]);

            AssertOutcomes(session, true, true, true, true, true);

            Assert.That(await LinuxSha256($"{Work}/big-back-{stem}"),   Is.EqualTo(big),                                 "the big file, back in Linux");
            Assert.That(await ApiSha256(Alice, $"/{folder}/big.bin"),   Is.EqualTo(big),                                 "the big file, over the API");
            Assert.That(await LinuxSha256($"{Work}/small-back-{stem}"), Is.EqualTo(await LinuxSha256($"{Work}/small-{stem}")), "the small file, back in Linux");
            Assert.That(await ApiContent(Alice, $"/{folder}/small.txt"), Is.EqualTo(Scenario.SmallText),                "the small file, over the API");

        }

        #endregion

        #region 4. rename, 5. read only

        [Test(Description = "PLAN §4.4 L2 step 4: move within a mount succeeds - the API finds the file at its new name only.")]
        public async Task Move_WithinAMount()
        {

            var from = Unique("cadaver-from");
            var to   = Unique("cadaver-to");
            await ApiPut(Alice, "/shared/" + from, Scenario.SmallText);

            var session = await Run(Alice, [ $"move shared/{from} shared/{to}" ]);

            AssertOutcomes(session, true);
            Assert.That(await ApiContent(Alice, "/shared/" + to),   Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/shared/" + from), Is.Null);

        }

        [Test(Description = "PLAN §4.4 L2 step 4: move into another mount fails with Mimir's 502, and nothing is copied; cadaver's copy does it, and the file is in both places.")]
        public async Task Move_AcrossMounts_Fails_CopyDoesIt()
        {

            var name = Unique("cadaver-across");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            var moved = await Run(Alice, [ $"move shared/{name} home/{name}" ]);

            AssertOutcomes(moved, false);
            Assert.That(moved.Outcomes[0].Error, Does.Contain("502"), moved.ToString());
            Assert.That(await ApiContent(Alice, "/home/"   + name), Is.Null,                     "nothing copied");
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText), "nothing removed");

            var copied = await Run(Alice, [ $"copy shared/{name} home/{name}" ]);

            AssertOutcomes(copied, true);
            Assert.That(await ApiContent(Alice, "/home/" + name), Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "PLAN §4.4 L2 step 5: put and mkcol into /readonly fail with 403, and nothing is made.")]
        public async Task ReadOnly_IsRefused()
        {

            var name = Unique("cadaver-readonly");
            await WriteLinuxFile($"{Work}/{name}", Scenario.SmallText);

            var session = await Run(Alice, [ $"put {Work}/{name} readonly/{name}", $"mkcol readonly/{name}-folder" ]);

            AssertOutcomes(session, false, false);
            Assert.That(session.Outcomes.Select(outcome => outcome.Error), Is.All.Contain("403"), session.ToString());
            Assert.That(await ApiNames(Alice, "/readonly"), Is.EqualTo(new[] { "readme.txt" }));

        }

        #endregion

        #region 6. delete

        [Test(Description = "PLAN §4.4 L2 step 6: rm of a file, rmcol of an empty and of a full folder (WebDAV's DELETE takes all in it) - all gone for the API.")]
        public async Task Delete_FileEmptyAndFullFolder()
        {

            var file  = Unique("cadaver-rm");
            var empty = Unique("cadaver-empty", "");
            var full  = Unique("cadaver-full", "");

            await ApiPut(Alice, "/shared/" + file, Scenario.SmallText);
            using (var api = Api(Alice))
            {
                (await api.Send(HttpMethod.Post, MimirApi.Folders("/shared/" + empty))).Dispose();
                (await api.Send(HttpMethod.Post, MimirApi.Folders("/shared/" + full))).Dispose();
            }
            await ApiPut(Alice, $"/shared/{full}/inner.txt", Scenario.SmallText);

            var session = await Run(Alice, [ $"rm shared/{file}", $"rmcol shared/{empty}", $"rmcol shared/{full}" ]);

            AssertOutcomes(session, true, true, true);

            var names = await ApiNames(Alice, "/shared");
            Assert.That(names, Does.Not.Contain(file).And.Not.Contain(empty).And.Not.Contain(full));

        }

        #endregion

        #region 8. names

        [Test(Description = "PLAN §4.4 L2 step 8: names beyond ASCII and with spaces go up as they are, and come back - the API lists them in NFC.")]
        public async Task Names_RoundTrip()
        {

            var folder = Unique("cadaver-names", "");
            var names  = new[] { "ärger.txt", "with space.txt", "日本語.txt", "plus+and&amp.txt" };

            foreach (var name in names)
                await WriteLinuxFile($"{Work}/{folder}-{name}", Encoding.UTF8.GetBytes(name));

            var session = await Run(Alice, [
                              $"mkcol shared/{folder}",
                              .. names.Select(name => $"put \"{Work}/{folder}-{name}\" \"shared/{folder}/{name}\""),
                              .. names.Select(name => $"get \"shared/{folder}/{name}\" \"{Work}/{folder}-back-{name}\"")
                          ]);

            AssertOutcomes(session, [ .. Enumerable.Repeat(true, 1 + 2 * names.Length) ]);

            Assert.That(await ApiNames(Alice, "/shared/" + folder), Is.EquivalentTo(names.Select(name => name.Normalize(NormalizationForm.FormC))));

            foreach (var name in names)
                Assert.That(await ApiContent(Alice, $"/shared/{folder}/{name}"), Is.EqualTo(Encoding.UTF8.GetBytes(name)), name);

        }

        #endregion

        #region 9. locking

        [Test(Description = "PLAN §4.4 L2 step 9: bob locks a file with cadaver and writes it with his lock; the lock outlives his session - alice's upload over the API is 423, and her cadaver's put fails with 423.")]
        public async Task ALock_HoldsAgainstEveryoneElse()
        {

            Require(TargetFeatures.WebDav2);

            var name = Unique("cadaver-lock");
            await ApiPut(Bob, "/shared/" + name, Scenario.SmallText);
            await WriteLinuxFile($"{Work}/{name}", Encoding.UTF8.GetBytes("bob, with his lock\n"));

            var bob = await Run(Bob, [ $"lock shared/{name}", $"put {Work}/{name} shared/{name}", $"discover shared/{name}" ]);

            AssertOutcomes(bob, true, true);
            Assert.That(bob.Output, Does.Contain("exclusive").IgnoreCase, "discover shows the lock: " + bob);

            using (var api = Api(Alice))
            using (var response = await api.Put("/shared/" + name, Scenario.SmallText))
                Assert.That((Int32) response.StatusCode, Is.EqualTo(423), "alice over the API");

            var alice = await Run(Alice, [ $"put {Work}/{name} shared/{name}" ]);
            AssertOutcomes(alice, false);
            Assert.That(alice.Outcomes[0].Error, Does.Contain("423"), alice.ToString());

            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Encoding.UTF8.GetBytes("bob, with his lock\n")));

        }

        [Test(Description = "PLAN §4.4 L2 step 9: lock and unlock in one session - afterwards the file is free for everybody.")]
        public async Task Unlock_FreesTheFile()
        {

            Require(TargetFeatures.WebDav2);

            var name = Unique("cadaver-unlock");
            await ApiPut(Bob, "/shared/" + name, Scenario.SmallText);

            var bob = await Run(Bob, [ $"lock shared/{name}", $"unlock shared/{name}" ]);

            AssertOutcomes(bob, true, true);

            using var api      = Api(Alice);
            using var response = await api.Put("/shared/" + name, Scenario.Numbers);
            Assert.That(response.IsSuccessStatusCode, Is.True, $"alice over the API: {(Int32) response.StatusCode}");

        }

        #endregion

        #region 10. unavailable

        [Test(Description = "PLAN §4.4 L2 step 10: /unavailable answers 503 at once - cadaver does not hang.")]
        public async Task Unavailable_AnswersAtOnce()
        {

            var watch   = Stopwatch.StartNew();
            var session = await Run(Alice, [ "ls unavailable" ]);

            AssertOutcomes(session, false);
            Assert.That(session.Outcomes[0].Error, Does.Contain("503"), session.ToString());
            Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(60)));

        }

        #endregion

        private void Require(TargetFeatures Features)
        {
            if (!Target.Features.HasFlag(Features))
                Assert.Ignore($"Target '{Target.Name}' does not offer {Features}.");
        }

    }

}
