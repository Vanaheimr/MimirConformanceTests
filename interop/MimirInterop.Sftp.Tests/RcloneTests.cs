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
using System.Security.Cryptography;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.Sftp.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// L2 with rclone over SFTP: the steps of PLAN §4.4 with the most used copy
    /// and sync tool there is. Retries are kept to a minimum, so that what fails
    /// fails at once.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithSftp))]
    [Category(TestCategories.WSL)]
    public sealed class RcloneTests(String TargetName) : RcloneSftpFixture(TargetName)
    {

        protected override Task<String?> WhyNotReady()
            => UnlessInLinux($"test -x \"{Rclone}\"",
                             "rclone is not built in ~/libs/rclone - in Linux run: tools/clone-externals.sh rclone && tools/build-rclone.sh");

        #region Running rclone

        private sealed record Run(Int32 ExitCode, String StdOut, String StdErr)
        {
            public override String ToString()
                => $"--- rclone exit {ExitCode} ---\n{StdOut}\n--- stderr ---\n{StdErr}";
        }

        private async Task<Run> RcloneRun(String Arguments)
        {

            var (code, stdout, stderr) = await LinuxPeer.RunAsync(
                                             $"cd {Q(Work)} && timeout 300 \"{Rclone}\" --config {Q(Config)} --retries 1 --low-level-retries 1 --contimeout 10s --timeout 60s {Arguments}",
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

        /// <summary>One command that has to fail, and say so in these words.</summary>
        private async Task RcloneRefused(String Arguments, String Because)
        {
            var run = await RcloneRun(Arguments);
            Assert.That(run.ExitCode, Is.Not.Zero,                            $"rclone {Arguments}\n{run}");
            Assert.That(run.StdErr,   Does.Contain(Because).IgnoreCase,       $"rclone {Arguments}\n{run}");
        }

        private static String Q(String Text)
            => LinuxPeer.Quote(Text);

        private static String[] Lines(String Text)
            => Text.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        #endregion


        #region 1. Signing in, 2. listing

        [Test(Description = "PLAN §4.4 L2 steps 1 and 2: alice signs in with her key; '/' has her home and exactly the mounts she may read, and a remote without a path is her home.")]
        public async Task SignIn_AndList_TheMounts()
        {

            var root = await RcloneOk("lsf alice:/");
            var home = await RcloneOk("lsf alice:");

            Assert.That(Lines(root.StdOut), Is.EquivalentTo(Target.Scenario.VisibleRoot(Alice).Select(name => name + "/")), root.ToString());
            Assert.That(Lines(home.StdOut), Does.Contain("notes.txt"),                                                      home.ToString());

        }

        [Test(Description = "PLAN §4.4 L2 step 1: another login's key lets nobody in, and nothing is listed.")]
        public async Task AWrongKey_IsNotLetIn()
        {

            var run = await RcloneRun("lsf wrong:/");

            Assert.That(run.ExitCode, Is.Not.Zero,                             run.ToString());
            Assert.That(run.StdErr,   Does.Contain("unable to authenticate"),  run.ToString());
            Assert.That(run.StdOut,   Is.Empty);

        }

        [Test(Description = "PLAN §4.4 L2 step 2: carol, without a grant of /teams and /private, sees neither.")]
        public async Task Carol_SeesOnlyWhatSheMay()
        {
            var run = await RcloneOk("lsf carol:/");
            Assert.That(Lines(run.StdOut), Is.EquivalentTo(Target.Scenario.VisibleRoot(Carol).Select(name => name + "/")), run.ToString());
        }

        #endregion

        #region 3. Upload and download, sync

        [Test(Description = "PLAN §4.4 L2 step 3: rclone copy of a folder with an empty, a small and a 20 MiB file up and back down - the same bytes in Linux and over the API, and rclone check, which reads both sides, finds no difference.")]
        public async Task Copy_UpAndDown_SameBytes()
        {

            var name  = Unique("rclone-copy");
            var local = $"{Work}/{name}";

            await LinuxFile($"{local}/small.txt", Scenario.SmallText);
            await LinuxFile($"{local}/empty.txt", []);
            var big   = await RandomLinuxFile($"{local}/big.bin", 20 * 1024 * 1024);

            await RcloneOk($"copy {Q(local)} alice:/shared/{name}");
            await RcloneOk($"copy alice:/shared/{name} {Q(local + "-back")}");
            await RcloneOk($"check --download {Q(local)} alice:/shared/{name}");

            await Linux($"diff -r {Q(local)} {Q(local + "-back")}");

            Assert.That(SHA256.HashData((await ApiContent(Alice, $"/shared/{name}/big.bin"))!), Is.EqualTo(SHA256.HashData(big)), "over the API");
            Assert.That(await ApiContent(Alice, $"/shared/{name}/small.txt"),                   Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, $"/shared/{name}/empty.txt"),                   Is.Empty);

        }

        [Test(Description = "PLAN §4.4 L2: rclone sync of a tree, then a file changed, one removed and one added locally and synced again - the API sees exactly the local tree. What did not change is not sent again: the times of change say so.")]
        public async Task Sync_ATree_AndItsChanges()
        {

            var name  = Unique("rclone-sync");
            var local = $"{Work}/{name}";

            await Linux($"""
                         mkdir -p {Q(local)}/a/b/c {Q(local)}/d &&
                         for i in 1 2 3 4 5 6; do
                           printf 'file %s\n' $i > {Q(local)}/f$i.txt;
                           head -c $((i * 1000)) /dev/urandom > {Q(local)}/a/a$i.bin;
                           printf 'deep %s\n' $i > {Q(local)}/a/b/c/c$i.txt;
                         done
                         """);

            await RcloneOk($"sync {Q(local)} alice:/shared/{name}");

            await Linux($"printf 'changed, and longer than before\n' > {Q(local)}/f1.txt && rm {Q(local)}/f2.txt && printf 'new\n' > {Q(local)}/d/new.txt");

            var again = await RcloneOk($"sync -v {Q(local)} alice:/shared/{name}");

            await RcloneOk($"check --download {Q(local)} alice:/shared/{name}");

            Assert.That(await ApiNames(Alice, $"/shared/{name}"),         Is.EquivalentTo(new[] { "a", "d", "f1.txt", "f3.txt", "f4.txt", "f5.txt", "f6.txt" }));
            Assert.That(await ApiText (Alice, $"/shared/{name}/f1.txt"),  Is.EqualTo("changed, and longer than before\n"));
            Assert.That(await ApiNames(Alice, $"/shared/{name}/a/b/c"),   Has.Count.EqualTo(6));

            Assert.That(Lines(again.StdErr).Count(line => line.Contains(": Copied (", StringComparison.Ordinal)), Is.EqualTo(2), "f1.txt and d/new.txt, and nothing else: " + again);

        }

        #endregion

        #region 4. Rename, 5. read only

        [Test(Description = "PLAN §4.4 L2 step 4: rclone moveto within a mount is a rename of the server's; the API finds the file at its new name only. So is that of a folder.")]
        public async Task MoveTo_WithinAMount()
        {

            var name = Unique("rclone-move");

            await ApiFolder(Alice, $"/shared/{name}");
            await ApiFolder(Alice, $"/shared/{name}/folder");
            await ApiPut   (Alice, $"/shared/{name}/from.txt",         Scenario.SmallText);
            await ApiPut   (Alice, $"/shared/{name}/folder/inner.txt", Scenario.SmallText);

            await RcloneOk($"moveto alice:/shared/{name}/from.txt alice:/shared/{name}/to.txt");
            await RcloneOk($"moveto alice:/shared/{name}/folder alice:/shared/{name}/folder-new");

            Assert.That(await ApiNames  (Alice, $"/shared/{name}"),                       Is.EquivalentTo(new[] { "to.txt", "folder-new" }));
            Assert.That(await ApiContent(Alice, $"/shared/{name}/to.txt"),                Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, $"/shared/{name}/folder-new/inner.txt"),  Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "Mimir README, 'SFTP': 'A move into another mount is refused, as everywhere - the client copies.' rclone does not: it reports the refusal, as it does for two disks of an OpenSSH server. Nothing is lost, and nothing copied.")]
        public async Task MoveTo_AcrossMounts_LosesNothing()
        {

            var name = Unique("rclone-across") + ".txt";
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            await RcloneRefused($"moveto alice:/shared/{name} alice:/home/{name}", "are in different places");

            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/home/"   + name), Is.Null);

        }

        [Test(Description = "PLAN §4.4 L2 step 5: rclone copyto, mkdir, deletefile and touch in /readonly are refused, and nothing is changed.")]
        public async Task ReadOnly_IsRefused()
        {

            var name = Unique("rclone-readonly");
            await LinuxFile($"{Work}/{name}", Encoding.UTF8.GetBytes("not to be written\n"));

            foreach (var command in new[] { $"copyto {Q(Work + "/" + name)} alice:/readonly/{name}", $"copyto {Q(Work + "/" + name)} alice:/readonly/readme.txt",
                                            $"mkdir alice:/readonly/{name}", "deletefile alice:/readonly/readme.txt", "touch alice:/readonly/readme.txt" })
                await RcloneRefused(command, "permission denied");

            Assert.That(await ApiNames  (Alice, "/readonly"),            Is.EqualTo(new[] { "readme.txt" }));
            Assert.That(await ApiContent(Alice, "/readonly/readme.txt"), Is.EqualTo(Scenario.SmallText));

        }

        #endregion

        #region 6. Delete

        [Test(Description = "PLAN §4.4 L2 step 6: rclone deletefile, rmdir of an empty folder and purge of a full one - all gone for the API; rmdir of a full one is refused, and it stays full.")]
        public async Task Delete_FileEmptyAndFullFolder()
        {

            var name = Unique("rclone-delete");

            await ApiFolder(Alice, $"/shared/{name}");
            await ApiFolder(Alice, $"/shared/{name}/empty");
            await ApiFolder(Alice, $"/shared/{name}/full");
            await ApiFolder(Alice, $"/shared/{name}/full/a");
            await ApiPut   (Alice, $"/shared/{name}/file.txt",         Scenario.SmallText);
            await ApiPut   (Alice, $"/shared/{name}/full/a/inner.txt", Scenario.SmallText);

            Assert.That((await RcloneRun($"rmdir alice:/shared/{name}/full")).ExitCode, Is.Not.Zero);
            Assert.That(await ApiContent(Alice, $"/shared/{name}/full/a/inner.txt"),    Is.EqualTo(Scenario.SmallText));

            await RcloneOk($"deletefile alice:/shared/{name}/file.txt");
            await RcloneOk($"rmdir alice:/shared/{name}/empty");
            await RcloneOk($"purge alice:/shared/{name}/full");

            Assert.That(await ApiNames(Alice, $"/shared/{name}"), Is.Empty);

        }

        #endregion

        #region 7. Time of change

        [Test(Description = "PLAN §4.4 L2 step 7: an upload keeps the local file's time of change; rclone touch sets another one (SETSTAT), and leaves the content alone; and where the time alone differs, a sync brings it over. (By sending the file again: with no checksums to ask the server for, rclone cannot know that the content is the same.)")]
        public async Task TheTimeOfChange_IsKept_AndSet()
        {

            var name  = Unique("rclone-mtime");
            var local = $"{Work}/{name}";
            var later = new DateTimeOffset(2011, 12, 13, 14, 15, 16, TimeSpan.Zero);

            await LinuxFile($"{local}/f.txt", Scenario.SmallText);

            await RcloneOk($"sync {Q(local)} alice:/shared/{name}");
            Assert.That(await ApiModified(Alice, $"/shared/{name}/f.txt"), Is.EqualTo(Then), "kept");

            await RcloneOk($"touch --no-create --timestamp 2011-12-13T14:15:16 alice:/shared/{name}/f.txt");
            Assert.That(await ApiModified(Alice, $"/shared/{name}/f.txt"), Is.EqualTo(later), "set");
            Assert.That(await ApiContent (Alice, $"/shared/{name}/f.txt"), Is.EqualTo(Scenario.SmallText));

            await RcloneOk($"sync {Q(local)} alice:/shared/{name}");
            Assert.That(await ApiModified(Alice, $"/shared/{name}/f.txt"), Is.EqualTo(Then), "brought over");

        }

        #endregion

        #region 8. Names

        [Test(Description = "PLAN §4.4 L2 step 8: names beyond ASCII and with characters that mean something elsewhere go up as they are and come back.")]
        public async Task Names_RoundTrip()
        {

            var name  = Unique("rclone-names");
            var local = $"{Work}/{name}";
            var names = new[] { "ärger.txt", "with space.txt", "日本語.txt", "plus+and&amp.txt", "emoji-🦊.txt", "100%.txt", "copy%20of.txt", "brackets[1].txt", "it's.txt", "#hash.txt", ".hidden" };

            foreach (var file in names)
                await LinuxFile($"{local}/{file}", Encoding.UTF8.GetBytes(file));

            await RcloneOk($"copy {Q(local)} alice:/shared/{name}");
            await RcloneOk($"copy alice:/shared/{name} {Q(local + "-back")}");

            await Linux($"diff -r {Q(local)} {Q(local + "-back")}");
            Assert.That(await ApiNames(Alice, "/shared/" + name), Is.EquivalentTo(names));

        }

        [Test(Description = "Mimir README, VirtualPath: a name Windows cannot store is refused, and rclone says which and why. Told of it (--sftp-encoding), rclone writes such a name with other characters, and it comes back as it was.")]
        public async Task NamesWindowsCannotStore_AreRefused_OrEncoded()
        {

            var name  = Unique("rclone-windows");
            var local = $"{Work}/{name}";
            var names = new[] { "a:b.txt", "what?.txt", "<tag>.txt", "say \"hi\".txt", "back\\slash.txt", "trailing dot.", "trailing space " };

            foreach (var file in names)
                await LinuxFile($"{local}/{file}", Encoding.UTF8.GetBytes(file));

            var run = await RcloneRun($"copy {Q(local)} alice:/shared/{name}");

            Assert.That(run.ExitCode,                                Is.Not.Zero,                                 run.ToString());
            Assert.That(run.StdErr,                                  Does.Contain("not every file system"),       run.ToString());
            Assert.That(await ApiNames(Alice, $"/shared/{name}"),    Is.Empty,                                    "nothing under another name");

            await RcloneOk($"copy {Q(local)} alice-windows:/shared/{name}");
            await RcloneOk($"copy alice-windows:/shared/{name} {Q(local + "-back")}");

            await Linux($"diff -r {Q(local)} {Q(local + "-back")}");
            Assert.That(await ApiNames(Alice, $"/shared/{name}"), Has.Count.EqualTo(names.Length));

        }

        #endregion

        #region 9. Locks, 10. unavailable

        [Test(Description = "Mimir README, 'SFTP': 'what is locked over WebDAV is Permission denied here' - a file bob locked is neither replaced nor deleted by alice's rclone.")]
        public async Task ALockedFile_IsNotChanged()
        {

            var name = Unique("rclone-locked") + ".txt";

            await ApiPut   (Bob, "/shared/" + name, Scenario.SmallText);
            await LinuxFile($"{Work}/{name}", Encoding.UTF8.GetBytes("alice's version, longer\n"));

            using (var bob = Target.Basic(Bob))
                await bob.Lock("/shared/" + name);

            await RcloneRefused($"copyto {Q(Work + "/" + name)} alice:/shared/{name}", "permission denied");
            await RcloneRefused($"deletefile alice:/shared/{name}",                    "permission denied");

            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "PLAN §4.4 L2 step 10: /unavailable - its disk is not there - fails at once, and is not taken for an empty folder: a sync from there would empty the other side.")]
        public async Task Unavailable_IsNoEmptyFolder()
        {

            var copy  = $"{Work}/{Unique("rclone-unavailable")}";
            await LinuxFile($"{copy}/kept.txt", Scenario.SmallText);

            var watch = Stopwatch.StartNew();
            var list  = await RcloneRun("lsf alice:/unavailable");
            var sync  = await RcloneRun($"sync alice:/unavailable {Q(copy)}");

            Assert.That(list.ExitCode,                            Is.Not.Zero, list.ToString());
            Assert.That(sync.ExitCode,                            Is.Not.Zero, sync.ToString());
            Assert.That(await LinuxContent($"{copy}/kept.txt"),   Is.EqualTo(Scenario.SmallText), "nothing was deleted");
            Assert.That(watch.Elapsed,                            Is.LessThan(TimeSpan.FromSeconds(60)));

        }

        #endregion

    }

}
