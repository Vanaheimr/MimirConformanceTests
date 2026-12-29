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

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.Sftp.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// L2 with OpenSSH's scp, which speaks SFTP since 9.0: another client than
    /// sftp for the same subsystem - one copy per call, and what people type.
    /// The protocol scp was named after is not served (PLAN §7, decision 5):
    /// "scp -O" has to be refused.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithSftp))]
    public sealed class OpenSshScpTests(String TargetName) : SftpClientFixture(TargetName)
    {

        #region Running scp

        private async Task<Run> Scp(ScenarioLogin Login, params String[] Arguments)
        {

            var (exitCode, stdout, stderr) = await OpenSsh.RunAsync(OpenSsh.Scp,
                                                                    [ .. TransferArguments(Login), .. Arguments ],
                                                                    Timeout: TimeSpan.FromMinutes(3));

            var run = new Run("scp", exitCode, stdout.Replace("\r", ""), stderr.Replace("\r", ""));

            TestContext.Out.WriteLine($"--- {Login.Login}: scp {String.Join(' ', Arguments)}\n{run}");

            return run;

        }

        /// <summary>
        /// A copy that scp says nothing against. Its exit code is 1 all the
        /// same (FINDINGS S-2), so that alone is left to
        /// <see cref="ACopyThatWentWell_EndsWithZero"/>, and what was copied to
        /// the test that calls.
        /// </summary>
        private async Task<Run> ScpCopies(ScenarioLogin Login, params String[] Arguments)
        {
            var run = await Scp(Login, Arguments);
            Assert.That(run.ExitCode, Is.Zero.Or.EqualTo(1), run.ToString());
            Assert.That(run.StdErr,   Is.Empty,              run.ToString());
            return run;
        }

        private async Task ScpRefused(ScenarioLogin Login, String Because, params String[] Arguments)
        {
            var run = await Scp(Login, Arguments);
            Assert.That(run.Succeeded, Is.False,              run.ToString());
            Assert.That(run.StdErr,    Does.Contain(Because), run.ToString());
        }

        private static String Remote(String VirtualPath)
            => "127.0.0.1:" + VirtualPath;

        #endregion


        #region 3. Upload and download

        [TestCase(true,  TestName = "{m}(up)")]
        [TestCase(false, TestName = "{m}(down)")]
        [Description("FINDINGS S-2: scp ends with 0 where the copy went well - what every script asks. It takes its exit code from ssh, and ssh from the exit-status the server sends when the subsystem ends (RFC 4254 §6.10: 'Returning the status is RECOMMENDED'), which Mimir does not send for SFTP.")]
        [Category(TestCategories.KnownIssue)]
        public async Task ACopyThatWentWell_EndsWithZero(Boolean Up)
        {

            var name = Unique("scp-exit");

            var run  = Up
                           ? await Scp(Alice, await LocalFile(name, Scenario.SmallText), Remote("/shared/" + name))
                           : await Scp(Alice, Remote("/shared/small.txt"), Local(name));

            Assert.That(Up ? await ApiContent(Alice, "/shared/" + name) : await File.ReadAllBytesAsync(Local(name)), Is.EqualTo(Scenario.SmallText), "it went well");
            Assert.That(run.ExitCode, Is.Zero, run.ToString());

        }

        [Test(Description = "PLAN §4.4 L2 step 3: a 20 MiB file and an empty one there and back - the same bytes here and over the API. A path without '/' is one in /home.")]
        public async Task Copy_UpAndDown_SameBytes()
        {

            var name  = Unique("scp-copy", ".bin");
            var big   = RandomNumberGenerator.GetBytes(20 * 1024 * 1024);

            await ScpCopies(Alice, await LocalFile(name, big),           Remote("/shared/" + name));
            await ScpCopies(Alice, await LocalFile("empty-" + name, []), Remote("empty-" + name));
            await ScpCopies(Alice, Remote("/shared/" + name),            Local(name + ".back"));

            Assert.That(await ApiContent(Alice, "/shared/" + name),                         Is.EqualTo(big), "over the API");
            Assert.That(await ApiContent(Alice, "/home/empty-" + name),                     Is.Empty);
            Assert.That(SHA256.HashData(await File.ReadAllBytesAsync(Local(name + ".back"))), Is.EqualTo(SHA256.HashData(big)), "back here");

        }

        [Test(Description = "PLAN §4.4 L2 step 3: a file is replaced by a shorter one - nothing of the old one is left at its end.")]
        public async Task Copy_OntoALongerFile_ReplacesIt()
        {

            var name = Unique("scp-shorter");
            await ApiPut(Alice, "/shared/" + name, Scenario.Numbers);

            await ScpCopies(Alice, await LocalFile(name, Scenario.SmallText), Remote("/shared/" + name));

            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "PLAN §4.4 L2 steps 3 and 8: scp -r of a tree there and back, with an empty folder, and names beyond ASCII and with characters that mean something elsewhere.")]
        public async Task ATree_GoesUpAndComesBack_WithItsNames()
        {

            var tree = Unique("scp-tree", "");

            await LocalFile($"{tree}/a/b/c/deep.txt", Encoding.UTF8.GetBytes("deep\n"));
            Directory.CreateDirectory(Local($"{tree}/empty"));
            foreach (var name in SpecialNames)
                await LocalFile($"{tree}/names/{name}", Encoding.UTF8.GetBytes(name));

            // Whatever scp says to the modes of the folders is S-1's.
            await Scp      (Alice, "-r", Local(tree), Remote("/shared/" + tree));
            await ScpCopies(Alice, "-r", Remote("/shared/" + tree), Local(tree + "-back"));

            Assert.That(await ApiNames  (Alice, "/shared/" + tree),                Is.EquivalentTo(new[] { "a", "empty", "names" }));
            Assert.That(await ApiNames  (Alice, $"/shared/{tree}/names"),          Is.EquivalentTo(SpecialNames));
            Assert.That(await ApiContent(Alice, $"/shared/{tree}/a/b/c/deep.txt"), Is.EqualTo(Encoding.UTF8.GetBytes("deep\n")));
            Assert.That(Directory.Exists(Local(tree + "-back/empty")),             Is.True);

            foreach (var name in SpecialNames)
                Assert.That(await File.ReadAllTextAsync(Local($"{tree}-back/names/{name}")), Is.EqualTo(name));

        }

        [Test(Description = "FINDINGS S-1: scp -r gives every folder it makes the mode of the local one, without being asked with -p. Where that is not the 0755 Mimir shows - on Windows always, on Linux with umask 002 - Mimir refuses, scp reports an error for each folder, and a script takes the copy for failed.")]
        [Category(TestCategories.KnownIssue)]
        public async Task ATree_WithFoldersOfAnotherMode_GoesUpWithoutAnError()
        {

            var tree = Unique("scp-folders", "");
            await LocalFile($"{tree}/a/inner.txt", Scenario.SmallText);

            if (!OperatingSystem.IsWindows())
                foreach (var folder in new[] { tree, tree + "/a" })
                    File.SetUnixFileMode(Local(folder), (UnixFileMode) Convert.ToInt32("775", 8));

            var run  = await Scp(Alice, "-r", Local(tree), Remote("/shared/" + tree));

            Assert.That(await ApiContent(Alice, $"/shared/{tree}/a/inner.txt"), Is.EqualTo(Scenario.SmallText));
            Assert.That(run.StdErr, Is.Empty, run.ToString());

        }

        [Test(Description = "Mimir README, 'SFTP': 'A move into another mount is refused, as everywhere - the client copies.' scp -3 from one mount into another, through this machine.")]
        public async Task Copy_FromOneMountIntoAnother()
        {

            var name = Unique("scp-across");
            await ApiPut(Alice, "/shared/" + name, Scenario.Numbers);

            await ScpCopies(Alice, "-3", Remote("/shared/" + name), Remote("/home/" + name));

            Assert.That(await ApiContent(Alice, "/home/"   + name), Is.EqualTo(Scenario.Numbers));
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.Numbers));

        }

        #endregion

        #region 5. Read only, 9. locks, 10. unavailable

        [Test(Description = "PLAN §4.4 L2 step 5: a copy into /readonly, onto its file, into the made-up /teams, and as bob into /teams/sales is 'Permission denied', and changes nothing.")]
        public async Task ReadOnly_IsRefused()
        {

            var local = await LocalFile(Unique("scp-readonly"), Encoding.UTF8.GetBytes("not to be written\n"));

            await ScpRefused(Alice, "Permission denied", local, Remote("/readonly/new.txt"));
            await ScpRefused(Alice, "Permission denied", local, Remote("/readonly/readme.txt"));
            await ScpRefused(Alice, "Permission denied", local, Remote("/teams/new.txt"));
            await ScpRefused(Bob,   "Permission denied", local, Remote("/teams/sales/q4.txt"));

            Assert.That(await ApiNames  (Alice, "/readonly"),            Is.EqualTo(new[] { "readme.txt" }));
            Assert.That(await ApiContent(Alice, "/readonly/readme.txt"), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiNames  (Alice, "/teams"),               Is.EqualTo(new[] { "sales" }));
            Assert.That(await ApiContent(Alice, "/teams/sales/q4.txt"),  Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "Mimir README, 'SFTP': 'what is locked over WebDAV is Permission denied here' - alice's copy onto a file bob has locked.")]
        public async Task ALockedFile_IsNotOverwritten()
        {

            var name = Unique("scp-locked");
            await ApiPut(Bob, "/shared/" + name, Scenario.SmallText);

            using (var bob = Api(Bob))
                await bob.Lock("/shared/" + name);

            await ScpRefused(Alice, "Permission denied", await LocalFile(name, Encoding.UTF8.GetBytes("alice's version\n")), Remote("/shared/" + name));

            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "PLAN §4.4 L2 step 10: a copy from and to /unavailable fails at once, and does not hang.")]
        public async Task Unavailable_AnswersAtOnce()
        {

            var watch = Stopwatch.StartNew();
            var up    = await Scp(Alice, await LocalFile(Unique("scp-unavailable"), Scenario.SmallText), Remote("/unavailable/new.txt"));
            var down  = await Scp(Alice, Remote("/unavailable/any.txt"), Local(Unique("scp-unavailable")));
            watch.Stop();

            Assert.That(up.StdErr,      Is.Not.Empty, up.ToString());
            Assert.That(down.StdErr,    Is.Not.Empty, down.ToString());
            Assert.That(watch.Elapsed,  Is.LessThan(TimeSpan.FromSeconds(30)));

        }

        #endregion

        #region 7. Time of change

        [Test(Description = "PLAN §4.4 L2 step 7: scp -p keeps the time of change - of a local file with the mode Mimir shows, 0644.")]
        public async Task PreserveTime_Up()
        {

            if (OperatingSystem.IsWindows())
                Assert.Ignore("Windows' files have no mode 0644 - see PreserveTime_Up_OfAFileWithAnotherMode.");

            var name  = Unique("scp-mtime");
            var local = await LocalFile(name, Scenario.SmallText);
            File.SetLastWriteTimeUtc(local, Then.UtcDateTime);

            await ScpCopies(Alice, "-p", local, Remote("/shared/" + name));

            Assert.That(await ApiModified(Alice, "/shared/" + name), Is.EqualTo(Then));

        }

        [TestCaseSource(typeof(SftpClientFixture), nameof(OtherModes))]
        [Description("FINDINGS S-1: the same for a local file with another mode - on Windows, for any file.")]
        [Category(TestCategories.KnownIssue)]
        public async Task PreserveTime_Up_OfAFileWithAnotherMode(String? Mode)
        {

            var name  = Unique("scp-mode");
            var local = await LocalFile(name, Scenario.SmallText, Mode);
            File.SetLastWriteTimeUtc(local, Then.UtcDateTime);

            var run   = await Scp(Alice, "-p", local, Remote("/shared/" + name));

            Assert.That(await ApiContent (Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiModified(Alice, "/shared/" + name), Is.EqualTo(Then), run.ToString());

        }

        [Test(Description = "PLAN §4.4 L2 step 7: scp -p from Mimir gives the local file the time of change Mimir knows.")]
        public async Task PreserveTime_Down()
        {

            var name = Unique("scp-mtime");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);
            File.SetLastWriteTimeUtc(SharedOnDisk(name), Then.UtcDateTime);

            await ScpCopies(Alice, "-p", Remote("/shared/" + name), Local(name));

            Assert.That(File.GetLastWriteTimeUtc(Local(name)), Is.EqualTo(Then.UtcDateTime));

        }

        #endregion

        #region The old protocol

        [Test(Description = "PLAN §7, decision 5: no legacy SCP. 'scp -O' runs 'scp -t' or 'scp -f' on the server; Mimir runs no commands, so both directions fail, and nothing is made.")]
        public async Task TheOldProtocol_IsRefused()
        {

            var name  = Unique("scp-legacy");

            var up    = await Scp(Alice, "-O", await LocalFile(name, Scenario.SmallText), Remote("/shared/" + name));
            var down  = await Scp(Alice, "-O", Remote("/shared/small.txt"), Local(name + ".back"));

            Assert.That(up.Succeeded,                            Is.False, up.ToString());
            Assert.That(down.Succeeded,                          Is.False, down.ToString());
            Assert.That(await ApiNames(Alice, "/shared"),        Does.Not.Contain(name));
            Assert.That(File.Exists(Local(name + ".back")),      Is.False);

        }

        #endregion

    }

}
