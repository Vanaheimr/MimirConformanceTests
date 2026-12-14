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
    /// L2 with davfs2: /dav/ mounted as a file system through FUSE, and the
    /// steps of PLAN §4.4 done with cp, mv, rm, ls and touch - what every
    /// program on that machine does with it. A session is a container: mount,
    /// the commands, umount, which waits until davfs2 has uploaded what was
    /// written. Over TLS davfs2 trusts the target's certificate alone
    /// (servercert, in /etc/davfs2/certs: mount.davfs reads it as its own
    /// user, davfs2).
    /// <para>
    /// buf_size 64: davfs2 1.7.1, Debian's, reads no directory on Linux 6.16
    /// and later without it ("reading directory: Invalid argument"; fixed in
    /// davfs2 1.7.2).
    /// </para>
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithWebDav))]
    [Category(TestCategories.WSL)]
    [Category(TestCategories.Docker)]
    public sealed class DavfsTests(String TargetName) : ContainerClientFixture(TargetName)
    {

        protected override String DockerOptions
            => "--device /dev/fuse --cap-add SYS_ADMIN --security-opt apparmor=unconfined";

        /// <summary>
        /// A davfs2 session: mounted at "$D" as the login, the commands, unmounted.
        /// A failed mount ends the session with NotSignedIn.
        /// </summary>
        private Task<ContainerRun> Davfs(ScenarioLogin        Login,
                                         IEnumerable<String>  Commands,
                                         String?              Password            = null,
                                         Boolean              TrustTheCertificate = true)

            => Container($"""
                          printf 'buf_size 64\ndelay_upload 0\n' >> /etc/davfs2/davfs2.conf
                          {(CertificateFile is not null && TrustTheCertificate
                                ? $"cp {Q(CertificateFile)} /etc/davfs2/certs/mimir.pem && echo 'servercert mimir.pem' >> /etc/davfs2/davfs2.conf || exit 91"
                                : "")}
                          printf '%s %s %s\n' {Q(DavUrl)} {Q(Login.Login)} {Q(Password ?? Login.Password)} >> /etc/davfs2/secrets
                          D=/mnt/dav
                          mkdir -p "$D"
                          timeout 120 mount -t davfs {Q(DavUrl)} "$D" < /dev/null || exit {NotSignedIn}
                          {ContainerClientFixture.Commands(Commands)}
                          cd /
                          umount "$D" >&2
                          """);

        private static IEnumerable<String> Lines(ContainerRun Run)
            => Run.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).
                          Where(line => !line.StartsWith("@@"));


        #region 1. Signing in, 2. listing

        [Test(Description = "PLAN §4.4 L2 steps 1 and 2: davfs2 mounts /dav/ for alice, and ls shows her home and exactly the mounts she may read (and davfs2's own lost+found); over TLS with the target's certificate verified.")]
        public async Task SignIn_AndList_TheMounts()
        {

            var session = await Davfs(Alice, [ "ls -1 \"$D\"" ]);

            AssertOutcomes(session, true);
            Assert.That(Lines(session).Where(name => name != "lost+found"), Is.EquivalentTo(TopLevelOf(Alice)), session.ToString());

        }

        [Test(Description = "Over TLS the certificate is verified: without servercert davfs2 mounts nothing (and says why only to syslog) - with it, the same session mounts.")]
        public async Task OverTls_AnUntrustedCertificate_IsRejected()
        {

            if (CertificateFile is null)
                Assert.Ignore($"Target '{Target.Name}' speaks plain HTTP.");

            var session = await Davfs(Alice, [ "ls \"$D\"" ], TrustTheCertificate: false);

            Assert.That(session.ExitCode, Is.EqualTo(NotSignedIn), session.ToString());
            Assert.That(session.Output,   Does.Not.Contain("authenticate"), "not for the password\n" + session);

            AssertOutcomes(await Davfs(Alice, [ "ls \"$D\"" ]), true);

        }

        [Test(Description = "PLAN §4.4 L2 step 1: a wrong password - davfs2 mounts nothing.")]
        public async Task AWrongPassword_IsNotLetIn()
        {

            var session = await Davfs(Alice, [ "ls \"$D\"" ], Password: "not-alices-password");

            Assert.That(session.ExitCode, Is.EqualTo(NotSignedIn), session.ToString());
            Assert.That(session.Output,   Does.Contain("rejected Basic challenge"), session.ToString());

        }

        [Test(Description = "PLAN §4.4 L2 step 2: carol, without a grant of /teams, does not see it.")]
        public async Task Carol_DoesNotSeeTeams()
        {

            var session = await Davfs(Carol, [ "ls -1 \"$D\"" ]);

            AssertOutcomes(session, true);
            Assert.That(Lines(session), Does.Contain("shared"));
            Assert.That(Lines(session), Does.Not.Contain("teams"), session.ToString());

        }

        #endregion

        #region 3. Upload and download

        [Test(Description = "PLAN §4.4 L2 step 3: cp of a small and a 20 MiB file onto the mount, and - in a new mount, with nothing cached - back off it: the same SHA-256 in Linux and over the API.")]
        public async Task Copy_UpAndDown_SameBytes()
        {

            var name  = Unique("davfs-copy", "");
            var local = $"{Work}/{name}";
            await Linux($"mkdir -p {Q(local)}");
            await WriteLinuxFile($"{local}/small.txt", Scenario.SmallText);
            var big   = await RandomLinuxFile($"{local}/big.bin", 20);

            var up    = await Davfs(Alice, [ $"cp -r {Q(local)} \"$D\"/shared/" ]);
            AssertOutcomes(up, true);

            Assert.That(await ApiSha256(Alice, $"/shared/{name}/big.bin"),    Is.EqualTo(big), "over the API");
            Assert.That(await ApiContent(Alice, $"/shared/{name}/small.txt"), Is.EqualTo(Scenario.SmallText));

            var down  = await Davfs(Alice, [ $"cp \"$D\"/shared/{name}/big.bin {Q(local)}/big-back.bin" ]);
            AssertOutcomes(down, true);

            Assert.That(await LinuxSha256($"{local}/big-back.bin"), Is.EqualTo(big), "back in Linux");

        }

        #endregion

        #region 4. rename and move, 5. read only

        [Test(Description = "PLAN §4.4 L2 step 4: mv within a mount, to a new name and into a folder - server-side MOVEs; the API finds the file at its new place only.")]
        public async Task Rename_AndMove_WithinAMount()
        {

            var from = Unique("davfs-from");
            var to   = Unique("davfs-to");
            await ApiPut(Alice, "/shared/" + from, Scenario.SmallText);

            var session = await Davfs(Alice, [
                              $"mv \"$D\"/shared/{from} \"$D\"/shared/{to}",
                              $"mv \"$D\"/shared/{to} \"$D\"/shared/folder/"
                          ]);

            AssertOutcomes(session, true, true);
            Assert.That(await ApiContent(Alice, "/shared/folder/" + to), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/shared/" + from),      Is.Null);
            Assert.That(await ApiContent(Alice, "/shared/" + to),        Is.Null);

        }

        [Test(Description = "FINDINGS W-1: mv into another mount. Mimir answers the MOVE 502, as RFC 4918 §9.9.4 has it; mv copies and deletes when rename says EXDEV, but davfs2 says EIO - the move fails.")]
        [Category(TestCategories.KnownIssue)]
        public async Task Move_AcrossMounts_EndsAsCopyAndDelete()
        {

            var name = Unique("davfs-across");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            var session = await Davfs(Alice, [ $"mv \"$D\"/shared/{name} \"$D\"/home/{name}" ]);

            AssertOutcomes(session, true);
            Assert.That(await ApiContent(Alice, "/home/"   + name), Is.EqualTo(Scenario.SmallText), "the file is in /home");
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.Null,                        "and gone from /shared");

        }

        [Test(Description = "PLAN §4.4 L2 step 4: mv into another mount fails (Mimir's 502, EIO from davfs2) - and nothing is lost: the file stays where it was, nothing is copied.")]
        public async Task Move_AcrossMounts_LosesNothing()
        {

            var name = Unique("davfs-across");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            var session = await Davfs(Alice, [ $"mv \"$D\"/shared/{name} \"$D\"/home/{name}" ]);

            AssertOutcomes(session, false);
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/home/"   + name), Is.Null);

        }

        [Test(Description = "PLAN §4.4 L2 step 4: cp into another mount - read from one, written to the other.")]
        public async Task Copy_AcrossMounts()
        {

            var name = Unique("davfs-copy-across");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            var session = await Davfs(Alice, [ $"cp \"$D\"/shared/{name} \"$D\"/home/{name}" ]);

            AssertOutcomes(session, true);
            Assert.That(await ApiContent(Alice, "/home/"   + name), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "PLAN §4.4 L2 step 5: cp and mkdir into /readonly fail, and nothing is made.")]
        public async Task ReadOnly_IsRefused()
        {

            var name = Unique("davfs-readonly");
            await WriteLinuxFile($"{Work}/{name}", Scenario.SmallText);

            var session = await Davfs(Alice, [
                              $"cp {Q(Work + "/" + name)} \"$D\"/readonly/{name}",
                              $"mkdir \"$D\"/readonly/{name}-folder"
                          ]);

            AssertOutcomes(session, false, false);
            Assert.That(await ApiNames(Alice, "/readonly"), Is.EqualTo(new[] { "readme.txt" }));

        }

        #endregion

        #region 6. delete

        [Test(Description = "PLAN §4.4 L2 step 6: rm of a file, rmdir of an empty folder and rm -r of a full tree - all gone for the API.")]
        public async Task Delete_FileEmptyAndFullFolder()
        {

            var file  = Unique("davfs-rm");
            var empty = Unique("davfs-empty", "");
            var full  = Unique("davfs-full", "");

            await ApiPut(Alice, "/shared/" + file, Scenario.SmallText);
            using (var api = Api(Alice))
            {
                (await api.Send(HttpMethod.Post, MimirApi.Folders("/shared/" + empty))).Dispose();
                foreach (var folder in new[] { full, $"{full}/a", $"{full}/a/b" })
                    (await api.Send(HttpMethod.Post, MimirApi.Folders("/shared/" + folder))).Dispose();
            }
            await ApiPut(Alice, $"/shared/{full}/a/b/inner.txt", Scenario.SmallText);

            var session = await Davfs(Alice, [
                              $"rm \"$D\"/shared/{file}",
                              $"rmdir \"$D\"/shared/{empty}",
                              $"rm -r \"$D\"/shared/{full}"
                          ]);

            AssertOutcomes(session, true, true, true);
            Assert.That(await ApiNames(Alice, "/shared"), Does.Not.Contain(file).And.Not.Contain(empty).And.Not.Contain(full));

        }

        #endregion

        #region 7. time of change

        [Test(Description = "PLAN §4.4 L2 step 7: the time of change ls and stat show is the API's.")]
        public async Task TheTimeOfChange_IsTheApis()
        {

            var session = await Davfs(Alice, [ "stat -c %Y \"$D\"/shared/small.txt" ]);

            AssertOutcomes(session, true);
            Assert.That(Lines(session), Does.Contain((await ApiModified(Alice, "/shared/small.txt")).ToUnixTimeSeconds().ToString()), session.ToString());

        }

        [Test(Description = "PLAN §4.4 L2 step 7: davfs2 has no way to set a time of change on the server - touch changes it in davfs2's cache only, and the file keeps the time of its upload.")]
        public async Task Touch_StaysInTheCache()
        {

            var name  = Unique("davfs-mtime");
            var start = DateTimeOffset.UtcNow.AddMinutes(-1);
            await WriteLinuxFile($"{Work}/{name}", Scenario.SmallText);

            var session = await Davfs(Alice, [
                              $"cp {Q(Work + "/" + name)} \"$D\"/shared/{name}",
                              $"touch -d '2001-02-03 04:05:06Z' \"$D\"/shared/{name}"
                          ]);

            AssertOutcomes(session, true, true);
            Assert.That(await ApiModified(Alice, "/shared/" + name), Is.GreaterThan(start));

        }

        #endregion

        #region 8. names

        [Test(Description = "PLAN §4.4 L2 step 8: names beyond ASCII, with spaces, '+', '&' and '%' go up as they are and come back - the API lists them in NFC.")]
        public async Task Names_RoundTrip()
        {

            var name  = Unique("davfs-names", "");
            var local = $"{Work}/{name}";
            var names = new[] { "ärger.txt", "with space.txt", "日本語.txt", "plus+and&amp.txt", "emoji-🦊.txt", "100%.txt" };

            await Linux($"mkdir -p {Q(local)}");
            foreach (var file in names)
                await WriteLinuxFile($"{local}/{file}", Encoding.UTF8.GetBytes(file));

            AssertOutcomes(await Davfs(Alice, [ $"cp -r {Q(local)} \"$D\"/shared/" ]), true);

            Assert.That(await ApiNames(Alice, "/shared/" + name), Is.EquivalentTo(names.Select(file => file.Normalize(NormalizationForm.FormC))));
            foreach (var file in names)
                Assert.That(await ApiContent(Alice, $"/shared/{name}/{file}"), Is.EqualTo(Encoding.UTF8.GetBytes(file)), file);

            var back = await Davfs(Alice, [ $"cp -r \"$D\"/shared/{name} {Q(local + "-back")}", $"ls -1 {Q(local + "-back")}" ]);

            AssertOutcomes(back, true, true);
            Assert.That(Lines(back), Is.EquivalentTo(names));

        }

        #endregion

        #region 9. locks

        [Test(Description = "PLAN §4.4 L2 step 9: davfs2 locks what it has open for writing - while it does, the API finds the file locked (423); when it is closed and uploaded, the lock is gone and the file has what was written.")]
        public async Task AnOpenFile_IsLocked()
        {

            if (!Target.Features.HasFlag(TargetFeatures.WebDav2))
                Assert.Ignore($"Target '{Target.Name}' does not offer locks.");

            var name    = Unique("davfs-open");
            await ApiPut(Alice, "/shared/" + name, Encoding.UTF8.GetBytes("first\n"));

            var session = Davfs(Alice, [ $"exec 3>> \"$D\"/shared/{name}; echo second >&3; sleep 20; exec 3>&-" ]);

            var locked  = false;
            var watch   = Stopwatch.StartNew();
            using (var alice = Api(Alice))
            {
                while (!locked && !session.IsCompleted && watch.Elapsed < TimeSpan.FromSeconds(60))
                {
                    var answer = await alice.PropFind("/shared/" + name, Depth: "0", Properties: MimirDav.DAV + "lockdiscovery");
                    locked     = answer.Text.Contains("activelock");
                    if (!locked)
                        await Task.Delay(250);
                }

                Assert.That(locked, Is.True, "davfs2 took a lock while the file was open");

                using var put = await alice.Put("/shared/" + name, Encoding.UTF8.GetBytes("the API's version\n"));
                Assert.That((Int32) put.StatusCode, Is.EqualTo(423), "the API meets the lock");
            }

            AssertOutcomes(await session, true);

            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Encoding.UTF8.GetBytes("first\nsecond\n")));
            await ApiPut(Alice, "/shared/" + name, Encoding.UTF8.GetBytes("free again\n"));

        }

        [Test(Description = "PLAN §4.4 L2 step 9: a file bob locked over WebDAV is not overwritten by what alice writes into it through davfs2 - the file on the server stays as it was.")]
        public async Task ALockedFile_IsNotOverwritten()
        {

            if (!Target.Features.HasFlag(TargetFeatures.WebDav2))
                Assert.Ignore($"Target '{Target.Name}' does not offer locks.");

            var name = Unique("davfs-locked");
            await ApiPut(Bob, "/shared/" + name, Scenario.SmallText);

            using (var bob = Api(Bob))
                await bob.Lock("/shared/" + name);

            await WriteLinuxFile($"{Work}/{name}", Encoding.UTF8.GetBytes("alice's version, longer\n"));

            var session = await Davfs(Alice, [ $"cp {Q(Work + "/" + name)} \"$D\"/shared/{name}" ]);

            Assert.That(session.ExitCode, Is.Not.EqualTo(NotSignedIn), session.ToString());
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));

        }

        #endregion

        #region 10. unavailable

        [Test(Description = "PLAN §4.4 L2 step 10: /unavailable answers 503 at once - ls on the mount does not hang, and shows nothing of it.")]
        public async Task Unavailable_AnswersAtOnce()
        {

            var watch   = Stopwatch.StartNew();
            var session = await Davfs(Alice, [ "timeout 60 ls -1 \"$D\"/unavailable" ]);

            Assert.That(session.ExitCode, Is.Not.EqualTo(NotSignedIn), session.ToString());
            Assert.That(session.Outcomes, Has.Count.EqualTo(1).And.Not.Contains(124), "ls ended by itself\n" + session);
            Assert.That(Lines(session),   Is.Empty, session.ToString());
            Assert.That(watch.Elapsed,    Is.LessThan(TimeSpan.FromSeconds(90)));

        }

        #endregion

    }

}
