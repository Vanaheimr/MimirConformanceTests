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

using System.Text;
using System.Diagnostics;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.WebDav.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// L2 with gio and GVfs' WebDAV backend - what Nautilus, Thunar, Nemo and
    /// every GTK file dialog use for dav:// and davs:// - through the steps of
    /// PLAN §4.4. A session is a D-Bus session in a container: gio mount, the
    /// password on stdin, the commands, gio mount -u. Over TLS the target's
    /// certificate is in the container's trust store, and nothing else of it.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithWebDav))]
    [Category(TestCategories.WSL)]
    [Category(TestCategories.Docker)]
    public sealed class GioTests(String TargetName) : ContainerClientFixture(TargetName)
    {

        protected override String DockerOptions
            => "";

        /// <summary>
        /// The location of WebDAV for gio: dav:// or davs://, with the login.
        /// </summary>
        private String Location(ScenarioLogin Login)
        {
            var url = new Uri(DavUrl);
            return $"{(url.Scheme == "https" ? "davs" : "dav")}://{Login.Login}@{url.Authority}/dav/";
        }

        /// <summary>
        /// A gio session: mounted with these answers to gio's questions (the
        /// password, by default), the commands with "$U" for the location, and
        /// unmounted. A failed mount ends the session with NotSignedIn.
        /// </summary>
        private Task<ContainerRun> Gio(ScenarioLogin        Login,
                                       IEnumerable<String>  Commands,
                                       String[]?            Answers             = null,
                                       Boolean              TrustTheCertificate = true)

            => Container($"""
                          {(CertificateFile is not null && TrustTheCertificate
                                ? $"cp {Q(CertificateFile)} /usr/local/share/ca-certificates/mimir.crt && update-ca-certificates >/dev/null 2>&1 || exit 91"
                                : "")}
                          export GIO_USE_VOLUME_MONITOR=unix
                          cat > /tmp/session.sh <<'SESSION'
                          U={Location(Login)}
                          printf '%s\n' {String.Join(" ", (Answers ?? [ Login.Password ]).Select(Q))} | timeout 120 gio mount "$U" >&2 || exit {NotSignedIn}
                          {ContainerClientFixture.Commands(Commands)}
                          gio mount -u "$U"
                          SESSION
                          exec dbus-run-session -- sh /tmp/session.sh
                          """);


        #region 1. Signing in, 2. listing

        [Test(Description = "PLAN §4.4 L2 steps 1 and 2: gio mounts /dav/ for alice and lists her home and exactly the mounts she may read; over TLS with the target's certificate verified.")]
        public async Task SignIn_AndList_TheMounts()
        {

            var session = await Gio(Alice, [ "gio list \"$U\"" ]);

            AssertOutcomes(session, true);
            Assert.That(session.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(line => !line.StartsWith("@@")),
                        Is.EquivalentTo(TopLevelOf(Alice)), session.ToString());

        }

        [Test(Description = "Over TLS the certificate is verified: GVfs asks whether to go on with a certificate nobody vouches for, and on No mounts nothing.")]
        public async Task OverTls_AnUntrustedCertificate_IsRejected()
        {

            if (CertificateFile is null)
                Assert.Ignore($"Target '{Target.Name}' speaks plain HTTP.");

            var session = await Gio(Alice, [ "gio list \"$U\"" ], Answers: [ "2", Alice.Password ], TrustTheCertificate: false);

            Assert.That(session.ExitCode, Is.EqualTo(NotSignedIn),                 session.ToString());
            Assert.That(session.StdErr,   Does.Contain("Unacceptable TLS certificate"), session.ToString());

        }

        [Test(Description = "PLAN §4.4 L2 step 1: a wrong password - GVfs asks again, and when no right one comes, gives up with 401.")]
        public async Task AWrongPassword_IsNotLetIn()
        {

            var session = await Gio(Alice, [ "gio list \"$U\"" ], Answers: [ "wrong", "wrong", "wrong", "wrong" ]);

            Assert.That(session.ExitCode, Is.EqualTo(NotSignedIn),   session.ToString());
            Assert.That(session.StdErr,   Does.Contain("Unauthorized"), session.ToString());

        }

        [Test(Description = "PLAN §4.4 L2 step 2: carol, without a grant of /teams, does not see it.")]
        public async Task Carol_DoesNotSeeTeams()
        {

            var session = await Gio(Carol, [ "gio list \"$U\"" ]);

            AssertOutcomes(session, true);
            Assert.That(session.StdOut, Does.Contain("shared"));
            Assert.That(session.StdOut, Does.Not.Contain("teams"), session.ToString());

        }

        #endregion

        #region 3. Upload and download

        [Test(Description = "PLAN §4.4 L2 step 3: gio copy of a small and a 20 MiB file up and back down - the same SHA-256 in Linux and over the API.")]
        public async Task Copy_UpAndDown_SameBytes()
        {

            var name  = Unique("gio-copy", "");
            var local = $"{Work}/{name}";
            await Linux($"mkdir -p {Q(local)}");
            await WriteLinuxFile($"{local}/small.txt", Scenario.SmallText);
            var big   = await RandomLinuxFile($"{local}/big.bin", 20);

            var session = await Gio(Alice, [
                              $"gio mkdir \"$U\"shared/{name}",
                              $"gio copy {Q(local)}/small.txt {Q(local)}/big.bin \"$U\"shared/{name}/",
                              $"gio copy \"$U\"shared/{name}/big.bin {Q(local)}/big-back.bin",
                              $"gio cat \"$U\"shared/{name}/small.txt"
                          ]);

            AssertOutcomes(session, true, true, true, true);
            Assert.That(session.StdOut, Does.Contain(Encoding.UTF8.GetString(Scenario.SmallText)));
            Assert.That(await LinuxSha256($"{local}/big-back.bin"),          Is.EqualTo(big), "back in Linux");
            Assert.That(await ApiSha256(Alice, $"/shared/{name}/big.bin"),    Is.EqualTo(big), "over the API");
            Assert.That(await ApiContent(Alice, $"/shared/{name}/small.txt"), Is.EqualTo(Scenario.SmallText));

        }

        #endregion

        #region 4. rename and move, 5. read only

        [Test(Description = "PLAN §4.4 L2 step 4: gio rename, and gio move into a folder of the same mount - server-side MOVEs; the API finds the file at its new place only.")]
        public async Task Rename_AndMove_WithinAMount()
        {

            var from    = Unique("gio-from");
            var to      = Unique("gio-to");
            await ApiPut(Alice, "/shared/" + from, Scenario.SmallText);

            var session = await Gio(Alice, [
                              $"gio rename \"$U\"shared/{from} {to}",
                              $"gio move \"$U\"shared/{to} \"$U\"shared/folder/{to}"
                          ]);

            AssertOutcomes(session, true, true);
            Assert.That(await ApiContent(Alice, "/shared/folder/" + to), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/shared/" + from),      Is.Null);
            Assert.That(await ApiContent(Alice, "/shared/" + to),        Is.Null);

        }

        [Test(Description = "FINDINGS W-1: gio move into another mount - what a file manager on GVfs does when a file is dragged from one mount to another. Mimir answers the MOVE 502, as RFC 4918 §9.9.4 has it, and the move should end as a copy and a delete; GIO falls back to that only when a backend says 'not supported', and GVfs reports a 502 as an HTTP error.")]
        [Category(TestCategories.KnownIssue)]
        public async Task Move_AcrossMounts_EndsAsCopyAndDelete()
        {

            var name = Unique("gio-across");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            var session = await Gio(Alice, [ $"gio move \"$U\"shared/{name} \"$U\"home/{name}" ]);

            AssertOutcomes(session, true);
            Assert.That(await ApiContent(Alice, "/home/"   + name), Is.EqualTo(Scenario.SmallText), "the file is in /home");
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.Null,                        "and gone from /shared");

        }

        [Test(Description = "PLAN §4.4 L2 step 4: gio move into another mount fails with Mimir's 502 - and nothing is lost: the file stays where it was, nothing is copied.")]
        public async Task Move_AcrossMounts_LosesNothing()
        {

            var name = Unique("gio-across");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            var session = await Gio(Alice, [ $"gio move \"$U\"shared/{name} \"$U\"home/{name}" ]);

            AssertOutcomes(session, false);
            Assert.That(session.StdErr, Does.Contain("Bad Gateway"), session.ToString());
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/home/"   + name), Is.Null);

        }

        [Test(Description = "PLAN §4.4 L2 step 4: gio copy into another mount - a COPY, which goes anywhere.")]
        public async Task Copy_AcrossMounts()
        {

            var name = Unique("gio-copy-across");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            var session = await Gio(Alice, [ $"gio copy \"$U\"shared/{name} \"$U\"home/{name}" ]);

            AssertOutcomes(session, true);
            Assert.That(await ApiContent(Alice, "/home/"   + name), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "PLAN §4.4 L2 step 5: gio copy and gio mkdir into /readonly fail with 403, and nothing is made.")]
        public async Task ReadOnly_IsRefused()
        {

            var name = Unique("gio-readonly");
            await WriteLinuxFile($"{Work}/{name}", Scenario.SmallText);

            var session = await Gio(Alice, [
                              $"gio copy {Q(Work + "/" + name)} \"$U\"readonly/{name}",
                              $"gio mkdir \"$U\"readonly/{name}-folder"
                          ]);

            AssertOutcomes(session, false, false);
            Assert.That(session.StdErr, Does.Contain("Forbidden"), session.ToString());
            Assert.That(await ApiNames(Alice, "/readonly"), Is.EqualTo(new[] { "readme.txt" }));

        }

        #endregion

        #region 6. delete

        [Test(Description = "PLAN §4.4 L2 step 6: gio remove of a file and of an empty folder - gone for the API. A full folder GIO refuses itself ('Directory not empty', as it does against Apache), and nothing of it goes.")]
        public async Task Delete_FileAndEmptyFolder_NotAFullOne()
        {

            var file  = Unique("gio-rm");
            var empty = Unique("gio-empty", "");
            var full  = Unique("gio-full", "");

            await ApiPut(Alice, "/shared/" + file, Scenario.SmallText);
            using (var api = Api(Alice))
            {
                (await api.Send(HttpMethod.Post, MimirApi.Folders("/shared/" + empty))).Dispose();
                (await api.Send(HttpMethod.Post, MimirApi.Folders("/shared/" + full))).Dispose();
            }
            await ApiPut(Alice, $"/shared/{full}/inner.txt", Scenario.SmallText);

            var session = await Gio(Alice, [
                              $"gio remove \"$U\"shared/{file}",
                              $"gio remove \"$U\"shared/{empty}",
                              $"gio remove \"$U\"shared/{full}"
                          ]);

            AssertOutcomes(session, true, true, false);
            Assert.That(await ApiNames(Alice, "/shared"), Does.Not.Contain(file).And.Not.Contain(empty));
            Assert.That(await ApiContent(Alice, $"/shared/{full}/inner.txt"), Is.EqualTo(Scenario.SmallText));

        }

        #endregion

        #region 7. time of change

        [Test(Description = "PLAN §4.4 L2 step 7: the time of change GVfs shows is the API's.")]
        public async Task TheTimeOfChange_IsTheApis()
        {

            var session = await Gio(Alice, [ "gio info -a time::modified \"$U\"shared/small.txt" ]);

            AssertOutcomes(session, true);
            Assert.That(session.StdOut, Does.Contain($"time::modified: {(await ApiModified(Alice, "/shared/small.txt")).ToUnixTimeSeconds()}"), session.ToString());

        }

        [Test(Description = "PLAN §4.4 L2 step 7: GVfs' WebDAV backend has no way to set a time of change - gio set refuses, and gio copy --preserve keeps no time; the file has the time of its upload.")]
        public async Task NoTimeOfChange_IsSet()
        {

            var name  = Unique("gio-mtime");
            var start = DateTimeOffset.UtcNow.AddMinutes(-1);
            await WriteLinuxFile($"{Work}/{name}", Scenario.SmallText);
            await Linux($"touch -d '2001-02-03 04:05:06Z' {Q(Work + "/" + name)}");

            var session = await Gio(Alice, [
                              $"gio copy --preserve {Q(Work + "/" + name)} \"$U\"shared/{name}",
                              $"gio set -t uint64 \"$U\"shared/{name} time::modified 981173106"
                          ]);

            AssertOutcomes(session, true, false);
            Assert.That(await ApiModified(Alice, "/shared/" + name), Is.GreaterThan(start));

        }

        #endregion

        #region 8. names

        [Test(Description = "PLAN §4.4 L2 step 8: names beyond ASCII, with spaces, '+', '&' and '%' go up as they are and come back - the API lists them in NFC.")]
        public async Task Names_RoundTrip()
        {

            var name  = Unique("gio-names", "");
            var local = $"{Work}/{name}";
            var names = new[] { "ärger.txt", "with space.txt", "日本語.txt", "plus+and&amp.txt", "emoji-🦊.txt", "100%.txt" };

            await Linux($"mkdir -p {Q(local)} {Q(local + "-back")}");
            foreach (var file in names)
                await WriteLinuxFile($"{local}/{file}", Encoding.UTF8.GetBytes(file));

            var session = await Gio(Alice, [
                              $"gio mkdir \"$U\"shared/{name}",
                              $"gio copy {Q(local)}/* \"$U\"shared/{name}/",
                              $"gio list -u \"$U\"shared/{name}/ | while read -r uri; do gio copy \"$uri\" {Q(local + "-back")}/ || exit 1; done"
                          ]);

            AssertOutcomes(session, true, true, true);
            Assert.That(await ApiNames(Alice, "/shared/" + name), Is.EquivalentTo(names.Select(file => file.Normalize(NormalizationForm.FormC))));

            var back = await Linux($"cd {Q(local + "-back")} && ls -1");
            Assert.That(back.Split('\n', StringSplitOptions.RemoveEmptyEntries), Is.EquivalentTo(names));

            foreach (var file in names)
                Assert.That(await ApiContent(Alice, $"/shared/{name}/{file}"), Is.EqualTo(Encoding.UTF8.GetBytes(file)), file);

        }

        #endregion

        #region 9. locks

        [Test(Description = "PLAN §4.4 L2 step 9: GVfs takes no locks, but meets them - a file bob locked over WebDAV is not overwritten by alice's gio save (423), and stays as it was.")]
        public async Task ALockedFile_IsNotOverwritten()
        {

            if (!Target.Features.HasFlag(TargetFeatures.WebDav2))
                Assert.Ignore($"Target '{Target.Name}' does not offer locks.");

            var name = Unique("gio-locked");
            await ApiPut(Bob, "/shared/" + name, Scenario.SmallText);

            using (var bob = Api(Bob))
                await bob.Lock("/shared/" + name);

            await WriteLinuxFile($"{Work}/{name}", Encoding.UTF8.GetBytes("alice's version, longer\n"));

            var session = await Gio(Alice, [ $"gio save \"$U\"shared/{name} < {Q(Work + "/" + name)}" ]);

            AssertOutcomes(session, false);
            Assert.That(session.StdErr, Does.Contain("Locked"), session.ToString());
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));

        }

        #endregion

        #region 10. unavailable

        [Test(Description = "PLAN §4.4 L2 step 10: /unavailable answers 503 at once - gio says so, and does not hang.")]
        public async Task Unavailable_AnswersAtOnce()
        {

            var watch   = Stopwatch.StartNew();
            var session = await Gio(Alice, [ "gio list \"$U\"unavailable/" ]);

            AssertOutcomes(session, false);
            Assert.That(session.StdErr, Does.Contain("Service Unavailable"), session.ToString());
            Assert.That(watch.Elapsed,  Is.LessThan(TimeSpan.FromSeconds(90)));

        }

        #endregion

    }

}
