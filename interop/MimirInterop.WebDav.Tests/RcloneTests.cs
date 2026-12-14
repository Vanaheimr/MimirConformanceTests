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
using System.Globalization;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.WebDav.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// L2 with rclone (github.com/rclone/rclone, built in ~/libs/rclone): the
    /// steps of PLAN §4.4 with the most used copy and sync tool there is. Its
    /// remotes are in a configuration file of the fixture's own - alice with
    /// the vendors "other" (plain RFC 4918), "owncloud" and "rclone" (both
    /// with X-OC-Mtime), bob, carol, and alice with a wrong password; over TLS
    /// it trusts the target's certificate alone (--ca-cert). Retries are kept
    /// to a minimum, so that what fails fails at once.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithWebDav))]
    [Category(TestCategories.WSL)]
    public sealed class RcloneTests(String TargetName) : LinuxClientFixture(TargetName)
    {

        private const String Rclone = "$HOME/libs/rclone/rclone";

        private String Config => Work + "/rclone.conf";

        protected override async Task<String?> WhyNotReady()
        {
            var (code, _, _) = await LinuxPeer.RunAsync($"test -x \"{Rclone}\"", TimeSpan.FromSeconds(30));
            return code == 0
                       ? null
                       : "rclone is not built in ~/libs/rclone - in Linux run: tools/clone-externals.sh rclone && tools/build-rclone.sh";
        }

        [OneTimeSetUp]
        public async Task WriteTheConfiguration()
        {

            var remotes = new StringBuilder();

            async Task Remote(String Name, ScenarioLogin Login, String Vendor, String? Password = null)
                => remotes.Append($"""
                                   [{Name}]
                                   type = webdav
                                   url = {DavUrl}
                                   vendor = {Vendor}
                                   user = {Login.Login}
                                   pass = {(await Linux($"\"{Rclone}\" obscure {LinuxPeer.Quote(Password ?? Login.Password)}")).Trim()}


                                   """);

            await Remote("alice",        Alice, "other");
            await Remote("alice-oc",     Alice, "owncloud");
            await Remote("alice-rclone", Alice, "rclone");
            await Remote("carol",        Carol, "other");
            await Remote("wrong",        Alice, "other", "not-alices-password");

            await WriteLinuxFile(Config, Encoding.UTF8.GetBytes(remotes.ToString()));

        }


        #region Running rclone

        private sealed record Run(Int32 ExitCode, String StdOut, String StdErr)
        {
            public override String ToString()
                => $"--- rclone exit {ExitCode} ---\n{StdOut}\n--- stderr ---\n{StdErr}";
        }

        /// <summary>
        /// rclone with the fixture's configuration, trusting the target's
        /// certificate where it has one, with one retry at most.
        /// </summary>
        private async Task<Run> RcloneRun(String Arguments, Boolean TrustTheCertificate = true)
        {

            var tls = CertificateFile is not null && TrustTheCertificate ? $"--ca-cert {LinuxPeer.Quote(CertificateFile)} " : "";

            var (code, stdout, stderr) = await LinuxPeer.RunAsync(
                                             $"cd {LinuxPeer.Quote(Work)} && timeout 300 \"{Rclone}\" --config {LinuxPeer.Quote(Config)} {tls}--retries 1 --low-level-retries 1 --contimeout 10s --timeout 60s {Arguments}",
                                             TimeSpan.FromMinutes(6));

            var run = new Run(code, stdout, stderr);

            TestContext.Out.WriteLine($"rclone {Arguments}\n{run}");

            return run;

        }

        private async Task<Run> RcloneOk(String Arguments)
        {
            var run = await RcloneRun(Arguments);
            Assert.That(run.ExitCode, Is.Zero, $"rclone {Arguments}\n{run}");
            return run;
        }

        private static String Q(String Text)
            => LinuxPeer.Quote(Text);

        #endregion


        #region 1. Signing in, 2. listing

        [Test(Description = "PLAN §4.4 L2 steps 1 and 2: rclone lists /dav/ for alice - her home and exactly the mounts she may read; over TLS with the target's certificate verified.")]
        public async Task SignIn_AndList_TheMounts()
        {

            var run = await RcloneOk("lsf alice:");

            // What alice may read, by the top segment of each mount's path - and her home.
            var expected = Target.Scenario.Mounts.Where (mount => Scenario.MayRead(Alice, mount)).
                                                  Select(mount => mount.Path.Split('/', StringSplitOptions.RemoveEmptyEntries)[0] + "/").
                                                  Append("home/").
                                                  Distinct();

            Assert.That(run.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                        Is.EquivalentTo(expected), run.ToString());

        }

        [Test(Description = "Over TLS the certificate is verified: without --ca-cert rclone refuses the target's self-signed one.")]
        public async Task OverTls_AnUntrustedCertificate_IsRejected()
        {

            if (CertificateFile is null)
                Assert.Ignore($"Target '{Target.Name}' speaks plain HTTP.");

            var run = await RcloneRun("lsf alice:", TrustTheCertificate: false);

            Assert.That(run.ExitCode, Is.Not.Zero, run.ToString());
            Assert.That(run.StdErr,   Does.Contain("certificate"), run.ToString());

        }

        [Test(Description = "PLAN §4.4 L2 step 1: a wrong password - rclone fails with 401 and lists nothing.")]
        public async Task AWrongPassword_IsNotLetIn()
        {

            var run = await RcloneRun("lsf wrong:");

            Assert.That(run.ExitCode, Is.Not.Zero,     run.ToString());
            Assert.That(run.StdErr,   Does.Contain("401").Or.Contain("Unauthorized"), run.ToString());
            Assert.That(run.StdOut,   Does.Not.Contain("shared"));

        }

        [Test(Description = "PLAN §4.4 L2 step 2: carol, without a grant of /teams, does not see it.")]
        public async Task Carol_DoesNotSeeTeams()
        {

            var run = await RcloneOk("lsf carol:");

            Assert.That(run.StdOut, Does.Contain("shared/"));
            Assert.That(run.StdOut, Does.Not.Contain("teams"), run.ToString());

        }

        #endregion

        #region 3. Upload and download, sync

        [Test(Description = "PLAN §4.4 L2 step 3: rclone copy of a folder with a small and a 20 MiB file up and back down - the same SHA-256 in Linux and over the API, and rclone check finds no difference.")]
        public async Task Copy_UpAndDown_SameBytes()
        {

            var name   = Unique("rclone-copy", "");
            var local  = $"{Work}/{name}";
            await Linux($"mkdir -p {Q(local)}");
            await WriteLinuxFile($"{local}/small.txt", Scenario.SmallText);
            var big    = await RandomLinuxFile($"{local}/big.bin", 20);

            await RcloneOk($"copy {Q(local)} alice:shared/{name}");
            await RcloneOk($"copy alice:shared/{name} {Q(local + "-back")}");
            await RcloneOk($"check {Q(local)} alice:shared/{name}");

            Assert.That(await LinuxSha256($"{local}-back/big.bin"),       Is.EqualTo(big), "back in Linux");
            Assert.That(await ApiSha256(Alice, $"/shared/{name}/big.bin"), Is.EqualTo(big), "over the API");
            Assert.That(await ApiContent(Alice, $"/shared/{name}/small.txt"), Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "PLAN §4.4 L2: rclone sync of a tree of folders and files, then a file changed, one removed and one added locally and synced again - the API sees exactly the local tree, and rclone check agrees.")]
        public async Task Sync_ATree_AndItsChanges()
        {

            var name  = Unique("rclone-sync", "");
            var local = $"{Work}/{name}";

            await Linux($"""
                         mkdir -p {Q(local)}/a/b/c {Q(local)}/d &&
                         for i in 1 2 3 4 5 6; do
                           printf 'file %s\n' $i > {Q(local)}/f$i.txt;
                           head -c $((i * 1000)) /dev/urandom > {Q(local)}/a/a$i.bin;
                           printf 'deep %s\n' $i > {Q(local)}/a/b/c/c$i.txt;
                         done
                         """);

            await RcloneOk($"sync {Q(local)} alice:shared/{name}");

            await Linux($"printf 'changed, and longer than before\n' > {Q(local)}/f1.txt && rm {Q(local)}/f2.txt && printf 'new\n' > {Q(local)}/d/new.txt");

            await RcloneOk($"sync {Q(local)} alice:shared/{name}");
            await RcloneOk($"check {Q(local)} alice:shared/{name}");

            var names = await ApiNames(Alice, $"/shared/{name}");
            Assert.That(names, Is.EquivalentTo(new[] { "a", "d", "f1.txt", "f3.txt", "f4.txt", "f5.txt", "f6.txt" }));
            Assert.That(await ApiContent(Alice, $"/shared/{name}/f1.txt"),    Is.EqualTo(Encoding.UTF8.GetBytes("changed, and longer than before\n")));
            Assert.That(await ApiContent(Alice, $"/shared/{name}/d/new.txt"), Is.EqualTo(Encoding.UTF8.GetBytes("new\n")));
            Assert.That(await ApiNames(Alice, $"/shared/{name}/a/b/c"),       Has.Count.EqualTo(6));

        }

        #endregion

        #region 4. rename, 5. read only

        [Test(Description = "PLAN §4.4 L2 step 4: rclone moveto within a mount - a server-side MOVE; the API finds the file at its new name only.")]
        public async Task MoveTo_WithinAMount()
        {

            var from = Unique("rclone-from");
            var to   = Unique("rclone-to");
            await ApiPut(Alice, "/shared/" + from, Scenario.SmallText);

            await RcloneOk($"moveto alice:shared/{from} alice:shared/{to}");

            Assert.That(await ApiContent(Alice, "/shared/" + to),   Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/shared/" + from), Is.Null);

        }

        [Test(Description = "FINDINGS W-1: rclone moveto into another mount. Mimir answers the MOVE 502, as RFC 4918 §9.9.4 has it ('the client may wish to try GET/PUT ... instead'), and the move should end as a copy and a delete: the file in /home, and gone from /shared. rclone takes 502 for a passing error, retries, and fails.")]
        [Category(TestCategories.KnownIssue)]
        public async Task MoveTo_AcrossMounts_EndsAsCopyAndDelete()
        {

            var name = Unique("rclone-across");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            var run = await RcloneRun($"moveto alice:shared/{name} alice:home/{name}");

            Assert.That(run.ExitCode, Is.Zero, run.ToString());
            Assert.That(await ApiContent(Alice, "/home/"   + name), Is.EqualTo(Scenario.SmallText), "the file is in /home");
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.Null,                        "and gone from /shared");

        }

        [Test(Description = "PLAN §4.4 L2 step 4: rclone copyto into another mount - a server-side COPY, which goes anywhere.")]
        public async Task CopyTo_AcrossMounts()
        {

            var name = Unique("rclone-copy-across");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            await RcloneOk($"copyto alice:shared/{name} alice:home/{name}");

            Assert.That(await ApiContent(Alice, "/home/"   + name), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "PLAN §4.4 L2 step 5: rclone copyto and mkdir into /readonly fail with 403, and nothing is made.")]
        public async Task ReadOnly_IsRefused()
        {

            var name = Unique("rclone-readonly");
            await WriteLinuxFile($"{Work}/{name}", Scenario.SmallText);

            var put   = await RcloneRun($"copyto {Q(Work + "/" + name)} alice:readonly/{name}");
            var mkdir = await RcloneRun($"mkdir alice:readonly/{name}-folder");

            Assert.That(put.ExitCode,   Is.Not.Zero,          put.ToString());
            Assert.That(put.StdErr,     Does.Contain("403"),  put.ToString());
            Assert.That(mkdir.ExitCode, Is.Not.Zero,          mkdir.ToString());
            Assert.That(await ApiNames(Alice, "/readonly"), Is.EqualTo(new[] { "readme.txt" }));

        }

        #endregion

        #region 6. delete

        [Test(Description = "PLAN §4.4 L2 step 6: rclone deletefile, rmdir of an empty folder and purge of a full one - all gone for the API.")]
        public async Task Delete_FileEmptyAndFullFolder()
        {

            var file  = Unique("rclone-rm");
            var empty = Unique("rclone-empty", "");
            var full  = Unique("rclone-full", "");

            await ApiPut(Alice, "/shared/" + file, Scenario.SmallText);
            using (var api = Api(Alice))
            {
                (await api.Send(HttpMethod.Post, MimirApi.Folders("/shared/" + empty))).Dispose();
                (await api.Send(HttpMethod.Post, MimirApi.Folders("/shared/" + full))).Dispose();
            }
            await ApiPut(Alice, $"/shared/{full}/inner.txt", Scenario.SmallText);

            await RcloneOk($"deletefile alice:shared/{file}");
            await RcloneOk($"rmdir alice:shared/{empty}");
            await RcloneOk($"purge alice:shared/{full}");

            Assert.That(await ApiNames(Alice, "/shared"), Does.Not.Contain(file).And.Not.Contain(empty).And.Not.Contain(full));

        }

        #endregion

        #region 7. time of change

        [TestCase("alice-oc",     TestName = "{m}(owncloud)")]
        [TestCase("alice-rclone", TestName = "{m}(rclone)")]
        [Description("PLAN §4.4 L2 step 7: with a vendor that sends X-OC-Mtime, an upload keeps the local file's time of change - the API's modified and rclone's own listing show it.")]
        public async Task XOCMtime_KeepsTheTimeOfChange(String Remote)
        {

            var name  = Unique("rclone-mtime");
            var local = $"{Work}/{name}";
            var then  = new DateTimeOffset(2001, 2, 3, 4, 5, 6, TimeSpan.Zero);

            await WriteLinuxFile(local, Scenario.SmallText);
            await Linux($"touch -d '2001-02-03 04:05:06Z' {Q(local)}");

            await RcloneOk($"copyto {Q(local)} {Remote}:shared/{name}");

            Assert.That(await ApiModified(Alice, "/shared/" + name), Is.EqualTo(then), "the API's modified");

            var listing = await RcloneOk($"lsjson {Remote}:shared/{name}");
            Assert.That(listing.StdOut, Does.Contain("2001-02-03T04:05:06"), "rclone's listing");

        }

        [Test(Description = "PLAN §4.4 L2 step 7: with owncloud, a file whose time of change alone changed is synced too - rclone's PROPPATCH of DAV:lastmodified is refused (Mimir keeps only Win32LastModifiedTime), and rclone falls back to uploading it again with X-OC-Mtime.")]
        public async Task XOCMtime_ATimeOfChangeAlone_IsSynced()
        {

            var name  = Unique("rclone-touch", "");
            var local = $"{Work}/{name}";

            await Linux($"mkdir -p {Q(local)} && printf 'same bytes\n' > {Q(local)}/f.txt && touch -d '2001-02-03 04:05:06Z' {Q(local)}/f.txt");
            await RcloneOk($"sync {Q(local)} alice-oc:shared/{name}");

            await Linux($"touch -d '2011-12-13 14:15:16Z' {Q(local)}/f.txt");
            await RcloneOk($"sync {Q(local)} alice-oc:shared/{name}");

            Assert.That(await ApiModified(Alice, $"/shared/{name}/f.txt"), Is.EqualTo(new DateTimeOffset(2011, 12, 13, 14, 15, 16, TimeSpan.Zero)));

        }

        [Test(Description = "PLAN §4.4 L2 step 7: plain RFC 4918 (vendor other) has no way to set a time of change - the upload has its own, and rclone, knowing so, checks by size.")]
        public async Task Other_HasNoTimeOfChange_OfItsOwn()
        {

            var name  = Unique("rclone-no-mtime");
            var local = $"{Work}/{name}";
            var start = DateTimeOffset.UtcNow.AddMinutes(-1);

            await WriteLinuxFile(local, Scenario.SmallText);
            await Linux($"touch -d '2001-02-03 04:05:06Z' {Q(local)}");

            await RcloneOk($"copyto {Q(local)} alice:shared/{name}");

            Assert.That(await ApiModified(Alice, "/shared/" + name), Is.GreaterThan(start), "the time of the upload");
            await RcloneOk($"check {Q(Work)} alice:shared --include {Q(name)}");

        }

        #endregion

        #region 8. names

        [Test(Description = "PLAN §4.4 L2 step 8: names beyond ASCII, with spaces and with characters rclone encodes for other backends go up as they are and come back - the API lists them in NFC.")]
        public async Task Names_RoundTrip()
        {

            var name  = Unique("rclone-names", "");
            var local = $"{Work}/{name}";
            var names = new[] { "ärger.txt", "with space.txt", "日本語.txt", "plus+and&amp.txt", "emoji-🦊.txt", "100%.txt" };

            await Linux($"mkdir -p {Q(local)}");
            foreach (var file in names)
                await WriteLinuxFile($"{local}/{file}", Encoding.UTF8.GetBytes(file));

            await RcloneOk($"copy {Q(local)} alice:shared/{name}");
            await RcloneOk($"copy alice:shared/{name} {Q(local + "-back")}");

            Assert.That(await ApiNames(Alice, "/shared/" + name), Is.EquivalentTo(names.Select(file => file.Normalize(NormalizationForm.FormC))));

            var back = await Linux($"cd {Q(local + "-back")} && ls -1");
            Assert.That(back.Split('\n', StringSplitOptions.RemoveEmptyEntries), Is.EquivalentTo(names));

            foreach (var file in names)
                Assert.That(await ApiContent(Alice, $"/shared/{name}/{file}"), Is.EqualTo(Encoding.UTF8.GetBytes(file)), file);

        }

        #endregion

        #region 9. locks

        [Test(Description = "PLAN §4.4 L2 step 9: rclone takes no locks, but meets them - a file bob locked over WebDAV is not overwritten by alice's rclone (423), and stays as it was.")]
        public async Task ALockedFile_IsNotOverwritten()
        {

            if (!Target.Features.HasFlag(TargetFeatures.WebDav2))
                Assert.Ignore($"Target '{Target.Name}' does not offer locks.");

            var name = Unique("rclone-locked");
            await ApiPut(Bob, "/shared/" + name, Scenario.SmallText);

            using (var bob = Api(Bob))
                await bob.Lock("/shared/" + name);

            await WriteLinuxFile($"{Work}/{name}", Encoding.UTF8.GetBytes("alice's version, longer\n"));

            var run = await RcloneRun($"copyto {Q(Work + "/" + name)} alice:shared/{name}");

            Assert.That(run.ExitCode, Is.Not.Zero,          run.ToString());
            Assert.That(run.StdErr,   Does.Contain("423"),  run.ToString());
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));

        }

        #endregion

        #region 10. unavailable

        [Test(Description = "PLAN §4.4 L2 step 10: /unavailable answers 503 at once - rclone fails, and does not hang.")]
        public async Task Unavailable_AnswersAtOnce()
        {

            var watch = Stopwatch.StartNew();
            var run   = await RcloneRun("lsf alice:unavailable");

            Assert.That(run.ExitCode, Is.Not.Zero,         run.ToString());
            Assert.That(run.StdErr,   Does.Contain("503"), run.ToString());
            Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(90)));

        }

        #endregion

        private async Task<DateTimeOffset> ApiModified(ScenarioLogin Login, String VirtualPath)
        {

            using var api      = Api(Login);
            using var response = await api.GetAsync(MimirApi.List(VirtualPath));
            using var json     = await MimirApi.Json(response);

            return DateTimeOffset.Parse(json.RootElement.GetProperty("entry").GetProperty("modified").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

        }

    }

}
