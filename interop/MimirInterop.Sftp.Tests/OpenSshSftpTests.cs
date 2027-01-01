/*
 * Copyright (c) 2010-2027 GraphDefined GmbH <achim.friedland@graphdefined.com>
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
using System.Text.RegularExpressions;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.Sftp.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// L2 with OpenSSH's sftp, the reference client, in batch mode: the steps of
    /// PLAN §4.4. The client is this machine's own - Windows' in System32, or
    /// the one of the PATH - so these tests run in the gate on both. In a batch
    /// the first command that fails ends the session with exit code 1.
    /// <para>
    /// What is expected is Mimir's README, "SFTP"; the wire protocol itself is
    /// Hermod's, and tested in SSHConformanceTests.
    /// </para>
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithSftp))]
    public sealed partial class OpenSshSftpTests(String TargetName) : SftpClientFixture(TargetName)
    {

        #region Running sftp

        private async Task<Run> Sftp(ScenarioLogin        Login,
                                     IEnumerable<String>  Commands,
                                     String?              KeyFile    = null,
                                     Encoding?            BatchIn    = null)
        {

            var batch = Local($"batch-{Guid.NewGuid():N}.txt");
            await File.WriteAllTextAsync(batch, String.Join("\n", Commands) + "\n", BatchIn ?? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var (exitCode, stdout, stderr) = await OpenSsh.RunAsync(OpenSsh.Sftp,
                                                                    [ "-b", batch, .. TransferArguments(Login, KeyFile), "127.0.0.1" ],
                                                                    Timeout: TimeSpan.FromMinutes(3));

            var run = new Run("sftp", exitCode, stdout.Replace("\r", ""), stderr.Replace("\r", ""));

            TestContext.Out.WriteLine($"--- {Login.Login} ---\n{String.Join("\n", Commands)}\n{run}");

            return run;

        }

        private async Task<Run> SftpOk(ScenarioLogin Login, params String[] Commands)
        {
            var run = await Sftp(Login, Commands);
            Assert.That(run.Succeeded, Is.True, run.ToString());
            return run;
        }

        /// <summary>
        /// One command that has to fail, and say so in these words.
        /// </summary>
        private async Task<Run> SftpRefused(ScenarioLogin Login, String Command, String Because)
        {
            var run = await Sftp(Login, [ Command ]);
            Assert.That(run.Succeeded, Is.False,                run.ToString());
            Assert.That(run.StdErr,    Does.Contain(Because),   run.ToString());
            return run;
        }

        /// <summary>
        /// A word of a batch: in double quotes, with this machine's paths
        /// written with '/', as '\' is sftp's escape.
        /// </summary>
        private static String Quote(String Text)
            => "\"" + Text.Replace('\\', '/').Replace("\"", "\\\"") + "\"";

        /// <summary>What the commands wrote, without the "sftp> ..." echo of each.</summary>
        private static IReadOnlyList<String> Lines(Run Run)
            => [ .. Run.StdOut.Split('\n').Where(line => line.Length > 0 && !line.StartsWith("sftp> ", StringComparison.Ordinal)) ];

        [GeneratedRegex(@"^(?<mode>[-dl][-rwxsStT]{9})\S*\s+.*\s(?<name>\S+)\s*$")]
        private static partial Regex LongLine();

        /// <summary>The modes "ls -l" shows, by name.</summary>
        private static IReadOnlyDictionary<String, String> Modes(Run Run)
            => Lines(Run).Select(line => LongLine().Match(line)).
                          Where (match => match.Success).
                          ToDictionary(match => match.Groups["name"].Value.Split('/').Last(), match => match.Groups["mode"].Value);

        #endregion


        #region 1. Signing in, 2. listing

        [Test(Description = "PLAN §4.4 L2 steps 1 and 2: alice signs in with her key; '/' has her home and exactly the mounts she may read.")]
        public async Task SignIn_AndList_TheMounts()
        {
            var run = await SftpOk(Alice, "ls -1 /");
            Assert.That(Lines(run).Select(name => name.TrimStart('/')), Is.EquivalentTo(Target.Scenario.VisibleRoot(Alice)), run.ToString());
        }

        [Test(Description = "Mimir README, 'SFTP': 'What a login sees and may do is what it may over HTTP and WebDAV' - carol, without a grant of /teams and /private, sees neither.")]
        public async Task Carol_SeesOnlyWhatSheMay()
        {
            var run = await SftpOk(Carol, "ls -1 /");
            Assert.That(Lines(run).Select(name => name.TrimStart('/')), Is.EquivalentTo(Target.Scenario.VisibleRoot(Carol)), run.ToString());
        }

        [Test(Description = "Mimir README, 'SFTP': 'A client begins in /home; .. stops at /.'")]
        public async Task ItBegins_InHome_AndClimbsNoHigherThanTheRoot()
        {

            var run = await SftpOk(Alice, "pwd", "ls -1", "cd ../../../..", "pwd");

            Assert.That(Lines(run), Is.EqualTo(new[] { "Remote working directory: /home", "notes.txt", "Remote working directory: /" }), run.ToString());

        }

        [Test(Description = "PLAN §4.4 L2 step 1: a key the server does not know, and another login's key, let nobody in.")]
        public async Task AWrongKey_IsNotLetIn()
        {

            var unknown = await Sftp(Alice, [ "ls /" ], Target.UnknownKeyFile);
            var bobs    = await Sftp(Alice, [ "ls /" ], Target.KeyFileOf(Bob.Login));

            Assert.Multiple(() => {
                Assert.That(unknown.Succeeded, Is.False,                             unknown.ToString());
                Assert.That(unknown.StdErr,    Does.Contain("Permission denied ("),  unknown.ToString());
                Assert.That(bobs.Succeeded,    Is.False,                             bobs.ToString());
                Assert.That(bobs.StdErr,       Does.Contain("Permission denied ("),  bobs.ToString());
            });

        }

        [Test(Description = "PLAN §4.5: a mount bob may not see answers as a path that never was, whatever he tries with it.")]
        public async Task AnInvisibleMount_IsIndistinguishable_FromAPathThatNeverWas()
        {

            var local = Quote(await LocalFile(Unique("invisible"), Scenario.SmallText));

            foreach (var command in new[] { "ls {0}", "cd {0}", "get {0}/secret.txt " + local, "put " + local + " {0}/new.txt", "rm {0}/secret.txt", "rmdir {0}", "mkdir {0}/new" })
            {

                var hidden = await Sftp(Bob, [ String.Format(command, "/private") ]);
                var never  = await Sftp(Bob, [ String.Format(command, "/nowhere") ]);

                Assert.That(hidden.ExitCode, Is.EqualTo(never.ExitCode).And.Not.Zero, command + "\n" + hidden);
                Assert.That(hidden.StdErr.Replace("/private", "/nowhere"), Is.EqualTo(never.StdErr), command);

            }

        }

        [Test(Description = "Mimir README, 'SFTP': 'A file shows 0644 where the login may write it and 0444 where not, a directory 0755 or 0555.'")]
        public async Task TheModes_SayWhatTheLoginMay()
        {

            var root    = Modes(await SftpOk(Bob,   "ls -l /"));
            var shared  = Modes(await SftpOk(Bob,   "ls -l /shared"));
            var read    = Modes(await SftpOk(Bob,   "ls -l /readonly"));
            var bobs    = Modes(await SftpOk(Bob,   "ls -l /teams", "ls -l /teams/sales"));
            var alices  = Modes(await SftpOk(Alice, "ls -l /teams", "ls -l /teams/sales"));

            Assert.Multiple(() => {
                Assert.That(root   ["home"],       Is.EqualTo("drwxr-xr-x"));
                Assert.That(root   ["shared"],     Is.EqualTo("drwxr-xr-x"));
                Assert.That(root   ["readonly"],   Is.EqualTo("dr-xr-xr-x"));
                Assert.That(root   ["teams"],      Is.EqualTo("dr-xr-xr-x"), "made up, for the mount below it");
                Assert.That(shared ["small.txt"],  Is.EqualTo("-rw-r--r--"));
                Assert.That(shared ["folder"],     Is.EqualTo("drwxr-xr-x"));
                Assert.That(read   ["readme.txt"], Is.EqualTo("-r--r--r--"));
                Assert.That(bobs   ["sales"],      Is.EqualTo("dr-xr-xr-x"));
                Assert.That(bobs   ["q4.txt"],     Is.EqualTo("-r--r--r--"));
                Assert.That(alices ["sales"],      Is.EqualTo("drwxr-xr-x"));
                Assert.That(alices ["q4.txt"],     Is.EqualTo("-rw-r--r--"));
            });

        }

        #endregion

        #region 3. Upload and download

        [Test(Description = "PLAN §4.4 L2 step 3: put of a small, an empty and a 20 MiB file and get back - the same bytes here and over the API.")]
        public async Task Put_Get_SameBytes()
        {

            var folder = Unique("sftp-copy", "");
            var big    = RandomNumberGenerator.GetBytes(20 * 1024 * 1024);

            await SftpOk(Alice,
                         $"mkdir /shared/{folder}",
                         $"put {Quote(await LocalFile(folder + "/big.bin",   big))} /shared/{folder}/big.bin",
                         $"put {Quote(await LocalFile(folder + "/small.txt", Scenario.SmallText))} /shared/{folder}/",
                         $"put {Quote(await LocalFile(folder + "/empty.txt", []))} /shared/{folder}/",
                         $"get /shared/{folder}/big.bin {Quote(Local(folder + "/back.bin"))}",
                         $"get /shared/{folder}/empty.txt {Quote(Local(folder + "/back.txt"))}");

            Assert.That(SHA256.HashData(await File.ReadAllBytesAsync(Local(folder + "/back.bin"))), Is.EqualTo(SHA256.HashData(big)), "back here");
            Assert.That(await File.ReadAllBytesAsync(Local(folder + "/back.txt")),                  Is.Empty);
            Assert.That(await ApiContent(Alice, $"/shared/{folder}/big.bin"),                       Is.EqualTo(big), "over the API");
            Assert.That(await ApiContent(Alice, $"/shared/{folder}/small.txt"),                     Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, $"/shared/{folder}/empty.txt"),                     Is.Empty);

        }

        [Test(Description = "PLAN §4.4 L2 step 3: put -r of a tree and get -r back - every file and every folder, empty ones too.")]
        public async Task ATree_GoesUpAndComesBack()
        {

            var tree = Unique("sftp-tree", "");

            await LocalFile($"{tree}/one.txt",      Scenario.SmallText);
            await LocalFile($"{tree}/a/b/c/two.txt", Encoding.UTF8.GetBytes("deep\n"));
            Directory.CreateDirectory(Local($"{tree}/empty"));

            await SftpOk(Alice, $"put -r {Quote(Local(tree))} /shared/", $"get -r /shared/{tree} {Quote(Local(tree + "-back"))}");

            Assert.That(await ApiNames  (Alice, "/shared/" + tree),                Is.EquivalentTo(new[] { "a", "empty", "one.txt" }));
            Assert.That(await ApiContent(Alice, $"/shared/{tree}/a/b/c/two.txt"),  Is.EqualTo(Encoding.UTF8.GetBytes("deep\n")));
            Assert.That(await File.ReadAllBytesAsync(Local(tree + "-back/one.txt")),       Is.EqualTo(Scenario.SmallText));
            Assert.That(await File.ReadAllBytesAsync(Local(tree + "-back/a/b/c/two.txt")), Is.EqualTo(Encoding.UTF8.GetBytes("deep\n")));
            Assert.That(Directory.Exists(Local(tree + "-back/empty")),                     Is.True);

        }

        [Test(Description = "PLAN §4.4 L2 step 3, resume: 'put -a' and 'get -a' go on where a part of the file is already there - the rest is appended, and the whole is right.")]
        public async Task ATransfer_IsResumed()
        {

            var name  = Unique("sftp-resume", ".bin");
            var whole = RandomNumberGenerator.GetBytes(1024 * 1024 + 7);

            await ApiPut(Alice, "/shared/" + name, whole[..300_001]);
            await LocalFile("back-" + name, whole[..500_003]);

            await SftpOk(Alice,
                         $"put -a {Quote(await LocalFile(name, whole))} /shared/{name}",
                         $"get -a /shared/{name} {Quote(Local("back-" + name))}");

            Assert.That(await ApiContent(Alice, "/shared/" + name),         Is.EqualTo(whole), "up");
            Assert.That(await File.ReadAllBytesAsync(Local("back-" + name)), Is.EqualTo(whole), "down");

        }

        [Test(Description = "Mimir README, 'SFTP': a file is replaced when the client closes it, all at once - 'until then everybody else reads what it was; a session that ends with a file still open ... throws it away, and the file stays as it was.' Nor is the unfinished one to be seen in the folder.")]
        public async Task AnUploadBrokenOff_LeavesTheOldFile()
        {

            var folder = Unique("sftp-broken", "");
            await ApiFolder(Alice, "/shared/" + folder);
            await ApiPut   (Alice, $"/shared/{folder}/file.bin", Scenario.SmallText);

            var disk   = SharedOnDisk(folder);
            var local  = await LocalFile(folder + ".bin", RandomNumberGenerator.GetBytes(16 * 1024 * 1024));
            var batch  = await LocalFile(folder + ".batch", Encoding.UTF8.GetBytes($"put {Quote(local)} /shared/{folder}/file.bin\n"));

            var start  = new ProcessStartInfo(OpenSsh.Sftp) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argument in new[] { "-b", batch, "-l", "4000" }.Concat(TransferArguments(Alice)).Append("127.0.0.1"))   // 4000 kbit/s: half a minute
                start.ArgumentList.Add(argument);

            using var sftp = Process.Start(start)!;

            try
            {

                Assert.That(await Eventually(() => Directory.GetFiles(disk).Any(file => new FileInfo(file).Length > 256 * 1024), TimeSpan.FromSeconds(30)), Is.True,
                            "the upload is on its way, next to where it belongs");

                Assert.That(sftp.HasExited,                                         Is.False, "and not done");
                Assert.That(await ApiContent(Alice, $"/shared/{folder}/file.bin"),  Is.EqualTo(Scenario.SmallText), "meanwhile everybody reads what it was");
                Assert.That(await ApiNames  (Alice, "/shared/" + folder),           Is.EqualTo(new[] { "file.bin" }), "and sees no other file");

            }
            finally
            {
                sftp.Kill(entireProcessTree: true);
                await sftp.WaitForExitAsync();
            }

            Assert.That(await Eventually(() => Directory.GetFileSystemEntries(disk).Length == 1, TimeSpan.FromSeconds(30)), Is.True,
                        "what was written is thrown away: " + String.Join(", ", Directory.GetFileSystemEntries(disk)));
            Assert.That(await ApiContent(Alice, $"/shared/{folder}/file.bin"), Is.EqualTo(Scenario.SmallText), "and the file is what it was");

        }

        #endregion

        #region 4. Rename, 5. read only

        [Test(Description = "PLAN §4.4 L2 step 4: rename within a mount, to a new name and into a folder; and a whole folder.")]
        public async Task Rename_WithinAMount()
        {

            var from = Unique("sftp-from");
            var to   = Unique("sftp-to");
            var tree = Unique("sftp-tree", "");

            await ApiPut   (Alice, "/shared/" + from, Scenario.SmallText);
            await ApiFolder(Alice, "/shared/" + tree);
            await ApiPut   (Alice, $"/shared/{tree}/inner.txt", Scenario.SmallText);

            await SftpOk(Alice, $"rename /shared/{from} /shared/{to}", $"rename /shared/{to} /shared/folder/{to}", $"rename /shared/{tree} /shared/{tree}-new");

            Assert.That(await ApiContent(Alice, "/shared/folder/" + to),           Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/shared/" + from),                Is.Null);
            Assert.That(await ApiContent(Alice, "/shared/" + to),                  Is.Null);
            Assert.That(await ApiContent(Alice, $"/shared/{tree}-new/inner.txt"),  Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "Mimir README, 'SFTP': 'rename refuses where something is at the new path, as SFTP has it; posix-rename@openssh.com replaces a file in one step.' sftp's rename is the latter, 'rename -l' the former.")]
        public async Task Rename_OntoAFile_ReplacesIt_OnlyAsPosixRename()
        {

            var from = Unique("sftp-new");
            var to   = Unique("sftp-old");
            var old  = Encoding.UTF8.GetBytes("the old one\n");

            await ApiPut(Alice, "/shared/" + from, Scenario.SmallText);
            await ApiPut(Alice, "/shared/" + to,   old);

            await SftpRefused(Alice, $"rename -l /shared/{from} /shared/{to}", "Failure");

            Assert.That(await ApiContent(Alice, "/shared/" + from), Is.EqualTo(Scenario.SmallText), "refused: both as they were");
            Assert.That(await ApiContent(Alice, "/shared/" + to),   Is.EqualTo(old));

            await SftpOk(Alice, $"rename /shared/{from} /shared/{to}");

            Assert.That(await ApiContent(Alice, "/shared/" + from), Is.Null);
            Assert.That(await ApiContent(Alice, "/shared/" + to),   Is.EqualTo(Scenario.SmallText), "replaced");

        }

        [TestCase("put",    TestName = "{m}(put)")]
        [TestCase("rename", TestName = "{m}(rename onto it)")]
        [Description("Mimir README, 'Mimir/Storage/': 'a file can be replaced while it is read - on Windows on NTFS and ReFS' (FINDINGS F-1). bob is in the middle of a download over HTTP and takes no more of it; alice replaces the file over SFTP, and bob gets the whole of what it was.")]
        public async Task AFileBeingDownloaded_IsReplaced(String How)
        {

            var file  = Unique("sftp-while-read", ".bin");
            var local = Quote(await LocalFile(file, Scenario.SmallText));
            var was   = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32 * 1024 * 1024);

            await ApiPut(Alice, "/shared/" + file,           was);
            await ApiPut(Alice, "/shared/" + file + ".new",  Scenario.SmallText);

            using var bob      = Api(Bob);
            using var download = await bob.SendAsync(new HttpRequestMessage(HttpMethod.Get, MimirApi.Files("/shared/" + file)), HttpCompletionOption.ResponseHeadersRead);

            await SftpOk(Alice, How == "put" ? $"put {local} /shared/{file}"
                                             : $"rename /shared/{file}.new /shared/{file}");

            Assert.That(await ApiContent(Alice, "/shared/" + file),                                 Is.EqualTo(Scenario.SmallText));
            Assert.That((await download.Content.ReadAsByteArrayAsync()).AsSpan().SequenceEqual(was), Is.True, "the download: what it was, all of it");

        }

        [TestCase("rename",    TestName = "{m}(posix-rename@openssh.com)")]
        [TestCase("rename -l", TestName = "{m}(SSH_FXP_RENAME)")]
        [Description("Mimir README, 'SFTP': 'A move into another mount is refused, as everywhere - the client copies.' Nothing is lost, and nothing copied.")]
        public async Task Rename_AcrossMounts_IsRefused_AndLosesNothing(String Command)
        {

            var name = Unique("sftp-across");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            await SftpRefused(Alice, $"{Command} /shared/{name} /home/{name}", "Failure");

            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/home/"   + name), Is.Null);

        }

        [Test(Description = "PLAN §4.4 L2 step 5: whatever would change /readonly is 'Permission denied', and changes nothing; so is a new entry in /teams, which Mimir makes up.")]
        public async Task ReadOnly_IsRefused()
        {

            var local = Quote(await LocalFile(Unique("sftp-readonly"), Encoding.UTF8.GetBytes("not to be written\n")));

            foreach (var command in new[] { $"put {local} /readonly/new.txt", $"put {local} /readonly/readme.txt", "mkdir /readonly/new", "rm /readonly/readme.txt",
                                            "rename /readonly/readme.txt /readonly/other.txt", "rename -l /readonly/readme.txt /readonly/other.txt",
                                            $"put {local} /teams/new.txt", "mkdir /teams/new", "mkdir /new" })
                await SftpRefused(Alice, command, "Permission denied");

            await SftpRefused(Bob, $"put {local} /teams/sales/q4.txt", "Permission denied");

            Assert.That(await ApiNames  (Alice, "/readonly"),            Is.EqualTo(new[] { "readme.txt" }));
            Assert.That(await ApiContent(Alice, "/readonly/readme.txt"), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiNames  (Alice, "/teams"),               Is.EqualTo(new[] { "sales" }));
            Assert.That(await ApiContent(Alice, "/teams/sales/q4.txt"),  Is.EqualTo(Scenario.SmallText));

        }

        #endregion

        #region 6. Delete

        [Test(Description = "Mimir README, 'SFTP': 'remove is for files, rmdir for empty directories.'")]
        public async Task Remove_AndRmdir()
        {

            var file  = Unique("sftp-rm");
            var empty = Unique("sftp-empty", "");
            var full  = Unique("sftp-full", "");

            await ApiPut   (Alice, "/shared/" + file, Scenario.SmallText);
            await ApiFolder(Alice, "/shared/" + empty);
            await ApiFolder(Alice, "/shared/" + full);
            await ApiPut   (Alice, $"/shared/{full}/inner.txt", Scenario.SmallText);

            await SftpRefused(Alice, $"rmdir /shared/{full}", "Failure");
            Assert.That((await Sftp(Alice, [ $"rmdir /shared/{file}" ])).Succeeded, Is.False, "a file is no directory");

            Assert.That(await ApiContent(Alice, $"/shared/{full}/inner.txt"), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/shared/" + file),           Is.EqualTo(Scenario.SmallText));

            await SftpOk(Alice, $"rm /shared/{file}", $"rmdir /shared/{empty}", $"rm /shared/{full}/*", $"rmdir /shared/{full}");

            Assert.That(await ApiNames(Alice, "/shared"), Does.Not.Contain(file).And.Not.Contain(empty).And.Not.Contain(full));

        }

        #endregion

        #region 7. Time of change, modes and owners

        [Test(Description = "PLAN §4.4 L2 step 7, Mimir README, 'SFTP': the time of the last change is set on an open file, 'which is what put -p needs' - for a local file with the mode Mimir shows, 0644.")]
        public async Task PutP_KeepsTheTimeOfChange()
        {

            if (OperatingSystem.IsWindows())
                Assert.Ignore("Windows' files have no mode 0644 - see PutP_OfAFileWithAnotherMode_KeepsTheTimeOfChange.");

            var name  = Unique("sftp-mtime");
            var local = await LocalFile(name, Scenario.SmallText);
            File.SetLastWriteTimeUtc(local, Then.UtcDateTime);

            await SftpOk(Alice, $"put -p {Quote(local)} /shared/{name}");

            Assert.That(await ApiModified(Alice, "/shared/" + name), Is.EqualTo(Then));

        }

        [TestCaseSource(typeof(SftpClientFixture), nameof(OtherModes))]
        [Description("FINDINGS S-1: the same for a local file with another mode - on Windows, for any file. put -p sends mode and time in one request; Mimir sets the time, and passes the mode over.")]
        public async Task PutP_OfAFileWithAnotherMode_KeepsTheTimeOfChange(String? Mode)
        {

            var name  = Unique("sftp-mode");
            var local = await LocalFile(name, Scenario.SmallText, Mode);
            File.SetLastWriteTimeUtc(local, Then.UtcDateTime);

            var run   = await SftpOk(Alice, $"put -p {Quote(local)} /shared/{name}");

            Assert.That(await ApiContent (Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiModified(Alice, "/shared/" + name), Is.EqualTo(Then), run.ToString());
            Assert.That(run.StdErr,                                  Is.Empty,         run.ToString());

        }

        [Test(Description = "PLAN §4.4 L2 step 7: get -p gives the local file the time of change Mimir knows, to the second (SFTP version 3 has no finer).")]
        public async Task GetP_KeepsTheTimeOfChange()
        {

            var name = Unique("sftp-mtime");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);
            File.SetLastWriteTimeUtc(SharedOnDisk(name), Then.UtcDateTime);

            Assert.That(await ApiModified(Alice, "/shared/" + name), Is.EqualTo(Then), "the time Mimir knows");

            await SftpOk(Alice, $"get -p /shared/{name} {Quote(Local(name))}");

            Assert.That(File.GetLastWriteTimeUtc(Local(name)), Is.EqualTo(Then.UtcDateTime));

        }

        [Test(Description = "Mimir README, 'SFTP': 'Mimir keeps no owners and no permissions but who may write.' Another mode is 'passed over without a word where the login may write': chmod 'seems to work, but changes nothing' - and nothing else of the file. (chown and chgrp end in the client: Mimir tells no owner, and sftp wants to know the old one first.)")]
        public async Task ModesAndOwners_AreNotKept()
        {

            var name = Unique("sftp-chmod");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            File.SetLastWriteTimeUtc(SharedOnDisk(name), Then.UtcDateTime);

            foreach (var mode in new[] { "644", "600", "777", "000" })
                Assert.That((await SftpOk(Alice, $"chmod {mode} /shared/{name}")).StdErr, Is.Empty, mode);

            await SftpRefused(Alice, $"chown 4711 /shared/{name}", "Can't get current ownership");
            await SftpRefused(Alice, $"chgrp 4711 /shared/{name}", "Can't get current ownership");

            Assert.That(Modes(await SftpOk(Alice, "ls -l /shared"))[name], Is.EqualTo("-rw-r--r--"));
            Assert.That(await ApiContent (Alice, "/shared/" + name),     Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiModified(Alice, "/shared/" + name),     Is.EqualTo(Then));

        }

        [Test(Description = "Mimir README, 'SFTP': 'Where the login may not write, [another mode] is Permission denied.' The one shown is no change.")]
        public async Task AnotherMode_WhereTheLoginMayNotWrite_IsRefused()
        {

            await SftpOk     (Alice, "chmod 444 /readonly/readme.txt");
            await SftpRefused(Alice, "chmod 644 /readonly/readme.txt", "Permission denied");
            await SftpRefused(Alice, "chmod 755 /readonly",            "Permission denied");

            Assert.That(Modes(await SftpOk(Alice, "ls -l /readonly"))["readme.txt"], Is.EqualTo("-r--r--r--"));

        }

        [TestCase("ln -s", TestName = "{m}(symbolic)")]
        [TestCase("ln",    TestName = "{m}(hard)")]
        [Description("Mimir README, 'SFTP': 'No symbolic links: Mimir's storages have none.' Neither kind is made, and the refusal leaves nothing behind.")]
        public async Task Links_AreNotMade(String Command)
        {

            var name = Unique("sftp-link");

            var run  = await Sftp(Alice, [ $"{Command} /shared/small.txt /shared/{name}" ]);

            Assert.That(run.Succeeded, Is.False, run.ToString());
            Assert.That(await ApiNames(Alice, "/shared"), Does.Not.Contain(name));

        }

        #endregion

        #region 8. Names

        [Test(Description = "PLAN §4.4 L2 step 8: names beyond ASCII and with characters that mean something elsewhere go up as they are, list as they are, and come back.")]
        public async Task Names_RoundTrip()
        {

            var folder = Unique("sftp-names", "");
            var up     = new List<String> { $"mkdir /shared/{folder}" };
            var down   = new List<String>();

            // On the client's side under plain names: what is tested is Mimir's.
            for (var i = 0; i < SpecialNames.Length; i++)
            {
                up.  Add($"put {Quote(await LocalFile($"{folder}/{i}", Encoding.UTF8.GetBytes(SpecialNames[i])))} {Quote($"/shared/{folder}/{SpecialNames[i]}")}");
                down.Add($"get {Quote($"/shared/{folder}/{SpecialNames[i]}")} {Quote(Local($"{folder}/{i}.back"))}");
            }

            await SftpOk(Alice, [ .. up, .. down ]);

            Assert.That(await ApiNames(Alice, "/shared/" + folder), Is.EquivalentTo(SpecialNames));

            for (var i = 0; i < SpecialNames.Length; i++)
                Assert.That(await File.ReadAllTextAsync(Local($"{folder}/{i}.back")), Is.EqualTo(SpecialNames[i]));

        }

        [TestCase("CON",        TestName = "{m}(device name)")]
        [TestCase("lpt1.txt",   TestName = "{m}(device name with an extension)")]
        [TestCase("trailing.",  TestName = "{m}(trailing dot)")]
        [TestCase("a\u0001b",   TestName = "{m}(control character)")]
        [Description("Mimir README: VirtualPath refuses these - over SFTP as over the API, where they are 400. Nothing is made under another name.")]
        public async Task ANameThatIsNone_IsRefused(String Name)
        {

            var folder = Unique("sftp-odd", "");
            await ApiFolder(Alice, "/shared/" + folder);

            var local  = Quote(await LocalFile(folder + ".txt", Scenario.SmallText));
            var put    = await Sftp(Alice, [ $"put {local} {Quote($"/shared/{folder}/{Name}")}" ]);
            var mkdir  = await Sftp(Alice, [ $"mkdir {Quote($"/shared/{folder}/{Name}")}" ]);

            Assert.That(put.Succeeded,   Is.False, put.ToString());
            Assert.That(mkdir.Succeeded, Is.False, mkdir.ToString());
            Assert.That(await ApiNames(Alice, "/shared/" + folder), Is.Empty);

        }

        [TestCase("na\u00FEme.txt",  TestName = "{m}(a byte that is none)")]
        [TestCase("\u00E4rger.txt",  TestName = "{m}(Latin-1)")]
        [TestCase("cut off \u00C3",  TestName = "{m}(the first byte of two)")]
        [Description("Mimir README, 'SFTP': 'A name that is no valid UTF-8 is refused, as over HTTP, and nothing is stored' (FINDINGS S-3). Nor is such a name taken for that of another file: the one with U+FFFD, which a byte that is no UTF-8 is often read as, is neither read nor changed nor removed. The session goes on.")]
        public async Task ANameThatIsNoUtf8_IsRefused_AndMeansNoOtherFile(String Latin1Name)
        {

            var folder   = Unique("sftp-latin1", "");
            var local    = Quote(await LocalFile(folder + ".txt", Encoding.UTF8.GetBytes("another version\n")));
            var back     = Local(folder + ".back");
            var readAs   = Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(Latin1Name));
            var bad      = Quote($"/shared/{folder}/{Latin1Name}");
            var good     = Quote($"/shared/{folder}/good.txt");

            Assert.That(readAs, Does.Contain('\uFFFD'));

            await ApiFolder(Alice, "/shared/" + folder);
            await ApiPut   (Alice, $"/shared/{folder}/{readAs}",  Scenario.SmallText);
            await ApiPut   (Alice, $"/shared/{folder}/good.txt", Scenario.SmallText);

            // sftp sends the bytes of its batch as they are, so that Latin-1 there is Latin-1 on the wire.
            foreach (var command in new[] { $"put {local} {bad}",
                                            $"mkdir {bad}",
                                            $"rename {good} {bad}",
                                            $"rename -l {good} {bad}",
                                            $"rename {bad} {Quote($"/shared/{folder}/moved.txt")}",
                                            $"get {bad} {Quote(back)}",
                                            $"rm {bad}" })
            {
                var run = await Sftp(Alice, [ command ], BatchIn: Encoding.Latin1);
                Assert.That(run.Succeeded, Is.False, run.ToString());
            }

            var goesOn = await Sftp(Alice, [ $"-mkdir {bad}", $"mkdir /shared/{folder}/after" ], BatchIn: Encoding.Latin1);

            Assert.That(goesOn.Succeeded,                                     Is.True, goesOn.ToString());
            Assert.That(File.Exists(back),                                    Is.False);
            Assert.That(await ApiNames  (Alice, "/shared/" + folder),         Is.EquivalentTo(new[] { readAs, "good.txt", "after" }));
            Assert.That(await ApiContent(Alice, $"/shared/{folder}/{readAs}"), Is.EqualTo(Scenario.SmallText));

        }

        #endregion

        #region 9. Locks

        [Test(Description = "Mimir README, 'SFTP': 'what is locked over WebDAV is Permission denied here' - bob's lock holds against alice's put, rm and rename, and against bob's own, who has no token to give along. Reading goes on.")]
        public async Task ALockedFile_IsNotChanged()
        {

            var name  = Unique("sftp-locked");
            var local = Quote(await LocalFile(name, Encoding.UTF8.GetBytes("another version\n")));
            await ApiPut(Bob, "/shared/" + name, Scenario.SmallText);

            using (var bob = Api(Bob))
                await bob.Lock("/shared/" + name);

            foreach (var login in new[] { Alice, Bob })
                foreach (var command in new[] { $"put {local} /shared/{name}", $"rm /shared/{name}", $"rename /shared/{name} /shared/{name}.moved" })
                    await SftpRefused(login, command, "Permission denied");

            await SftpOk(Alice, $"get /shared/{name} {Quote(Local(name + ".back"))}");

            Assert.That(await File.ReadAllBytesAsync(Local(name + ".back")), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/shared/" + name),          Is.EqualTo(Scenario.SmallText));

        }

        #endregion

        #region 10. Unavailable

        [Test(Description = "PLAN §4.4 L2 step 10: /unavailable - its disk is not there - says so at once, does not hang, and is not taken for an empty folder. The session goes on.")]
        public async Task Unavailable_AnswersAtOnce()
        {

            var watch = Stopwatch.StartNew();
            var run   = await Sftp(Alice, [ "-ls /unavailable", "ls -1 /shared/small.txt" ]);
            watch.Stop();

            Assert.That(run.Succeeded,  Is.True,                                  run.ToString());
            Assert.That(run.StdErr,     Does.Contain("/unavailable"),             run.ToString());
            Assert.That(run.StdOut,     Does.Contain("/shared/small.txt"),        run.ToString());
            Assert.That(watch.Elapsed,  Is.LessThan(TimeSpan.FromSeconds(30)));

            Assert.That((await Sftp(Alice, [ "ls /unavailable" ])).Succeeded, Is.False);

        }

        #endregion

    }

}
