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

using System.Security.Cryptography;
using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.Sftp.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// L2 with PuTTY's psftp, an SFTP and SSH client that shares no code with
    /// OpenSSH's: the steps of PLAN §4.4 in batch mode, on this machine. In a
    /// batch the first command that fails ends the session, and psftp with 1.
    /// <para>
    /// psftp is looked for in MIMIR_PSFTP, on the PATH and where PuTTY's
    /// installer puts it; without it the tests are skipped.
    /// </para>
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithSftp))]
    public sealed class PsftpTests(String TargetName) : SftpClientFixture(TargetName)
    {

        private String Program = "";

        #region Start

        private static String? FindPsftp()
        {

            var name       = OperatingSystem.IsWindows() ? "psftp.exe" : "psftp";
            var candidates = new List<String?> {
                                 Environment.GetEnvironmentVariable("MIMIR_PSFTP"),
                                 Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PuTTY", name)
                             };

            foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                candidates.Add(Path.Combine(directory, name));

            return candidates.FirstOrDefault(candidate => !String.IsNullOrEmpty(candidate) && File.Exists(candidate));

        }

        [OneTimeSetUp]
        public async Task FindTheProgram_AndMakeTheKeys()
        {

            Program = FindPsftp() ?? "";

            if (Program.Length == 0)
                Assert.Ignore("psftp is not installed - winget install PuTTY.PuTTY, apt install putty-tools, or name it in MIMIR_PSFTP.");

            foreach (var login in new[] { Alice, Bob, Carol })
                await PuttyKey.WriteAsync(Target.KeyFileOf(login.Login)!, Key(login));

        }

        private String Key(ScenarioLogin Login)
            => Local($"{Login.Login}.ppk");

        #endregion

        #region Running psftp

        private async Task<Run> Psftp(ScenarioLogin        Login,
                                      IEnumerable<String>  Commands,
                                      String?              KeyFile  = null,
                                      String?              HostKey  = null,
                                      String?              Answer   = null)
        {

            var batch = Local($"batch-{Guid.NewGuid():N}.txt");
            await File.WriteAllTextAsync(batch, String.Join("\n", Commands) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var (exitCode, stdout, stderr) = await OpenSsh.RunAsync(Program,
                                                                    [ "-batch", "-noagent", "-P", Target.SshPort.ToString(), .. Answer is null ? new[] { "-i", KeyFile ?? Key(Login) } : [ "-pw", Answer ],
                                                                      "-hostkey", HostKey ?? Target.HostKeyFingerprint.Split(' ')[1],
                                                                      "-b", batch, $"{Login.Login}@127.0.0.1" ],
                                                                    Timeout: TimeSpan.FromMinutes(3));

            var run = new Run("psftp", exitCode, stdout.Replace("\r", ""), stderr.Replace("\r", ""));

            TestContext.Out.WriteLine($"--- {Login.Login} ---\n{String.Join("\n", Commands)}\n{run}");

            return run;

        }

        private async Task<Run> PsftpOk(ScenarioLogin Login, params String[] Commands)
        {
            var run = await Psftp(Login, Commands);
            Assert.That(run.Succeeded, Is.True, run.ToString());
            return run;
        }

        private async Task PsftpRefused(ScenarioLogin Login, String Command, String Because)
        {
            var run = await Psftp(Login, [ Command ]);
            Assert.That(run.Succeeded,           Is.False,               $"{Command}\n{run}");
            Assert.That(run.StdOut + run.StdErr, Does.Contain(Because),  $"{Command}\n{run}");
        }

        private static String Quote(String Text)
            => "\"" + Text.Replace("\"", "\"\"") + "\"";

        /// <summary>The modes "ls" shows, by name.</summary>
        private static IReadOnlyDictionary<String, String> Modes(Run Run)
            => Run.StdOut.Split('\n').
                          Where       (line => line.Length > 10 && line[0] is '-' or 'd' && line[10] is ' ').
                          ToDictionary(line => line.Split(' ').Last(), line => line[..10]);

        #endregion


        #region 1. Signing in, 2. listing

        [Test(Description = "Mimir README, 'SSH': one-time passwords are 'asked for with keyboard-interactive' - PuTTY, which answers the question with what -pw gives, signs in with one; with the login's password it does not.")]
        public async Task AOneTimePassword_SignsIn_AndThePasswordDoesNot()
        {

            var secret = await Target.Administration!.NewTotpSecret(Alice.Login);

            var oneTime = await Psftp(Alice, [ "pwd", "ls /" ], Answer: OneTimePassword.Of(secret));
            Assert.That(oneTime.Succeeded, Is.True,                oneTime.ToString());
            Assert.That(oneTime.StdOut,    Does.Contain("/home"),  oneTime.ToString());
            Assert.That(oneTime.StdOut,    Does.Contain("shared"), oneTime.ToString());

            var password = await Psftp(Alice, [ "pwd", "ls /" ], Answer: Alice.Password);
            Assert.That(password.Succeeded, Is.False,                   password.ToString());
            Assert.That(password.StdOut,    Does.Not.Contain("shared"), password.ToString());

        }

        [Test(Description = "PLAN §4.4 L2 steps 1 and 2: alice signs in with her key and begins in /home; '/' has her home and exactly the mounts she may read, with the modes Mimir's README promises.")]
        public async Task SignIn_AndList_TheMounts()
        {

            var run   = await PsftpOk(Alice, "pwd", "ls /");
            var modes = Modes(run);

            Assert.That(run.StdOut,         Does.Contain("Remote directory is /home"),               run.ToString());
            Assert.That(modes.Keys,         Is.EquivalentTo(Target.Scenario.VisibleRoot(Alice)),     run.ToString());
            Assert.That(modes["shared"],    Is.EqualTo("drwxr-xr-x"));
            Assert.That(modes["readonly"],  Is.EqualTo("dr-xr-xr-x"));

        }

        [Test(Description = "PLAN §4.4 L2 step 2: carol, without a grant of /teams and /private, sees neither.")]
        public async Task Carol_SeesOnlyWhatSheMay()
        {
            var run = await PsftpOk(Carol, "ls /");
            Assert.That(Modes(run).Keys, Is.EquivalentTo(Target.Scenario.VisibleRoot(Carol)), run.ToString());
        }

        [Test(Description = "PLAN §4.4 L2 step 1: another login's key lets nobody in; and psftp, told of another host key, does not go on.")]
        public async Task AWrongKey_IsNotLetIn()
        {

            var bobs  = await Psftp(Alice, [ "ls /" ], KeyFile: Key(Bob));
            var other = await Psftp(Alice, [ "ls /" ], HostKey: "SHA256:" + Convert.ToBase64String(new Byte[32]).TrimEnd('='));

            Assert.That(bobs. Succeeded, Is.False, bobs. ToString());
            Assert.That(other.Succeeded, Is.False, other.ToString());
            Assert.That(bobs.StdOut + other.StdOut, Does.Not.Contain("shared"));

        }

        #endregion

        #region 3. Upload and download

        [Test(Description = "PLAN §4.4 L2 step 3: put of an empty, a small and a 20 MiB file and get back - the same bytes here and over the API.")]
        public async Task Put_Get_SameBytes()
        {

            var folder = Unique("psftp-copy", "");
            var big    = RandomNumberGenerator.GetBytes(20 * 1024 * 1024);

            await PsftpOk(Alice,
                          $"mkdir /shared/{folder}",
                          $"put {Quote(await LocalFile(folder + "/big.bin",   big))} /shared/{folder}/big.bin",
                          $"put {Quote(await LocalFile(folder + "/small.txt", Scenario.SmallText))} /shared/{folder}/small.txt",
                          $"put {Quote(await LocalFile(folder + "/empty.txt", []))} /shared/{folder}/empty.txt",
                          $"get /shared/{folder}/big.bin {Quote(Local(folder + "/back.bin"))}",
                          $"get /shared/{folder}/empty.txt {Quote(Local(folder + "/back.txt"))}");

            Assert.That(SHA256.HashData(await File.ReadAllBytesAsync(Local(folder + "/back.bin"))),             Is.EqualTo(SHA256.HashData(big)), "back here");
            Assert.That(await File.ReadAllBytesAsync(Local(folder + "/back.txt")),                              Is.Empty);
            Assert.That(SHA256.HashData((await ApiContent(Alice, $"/shared/{folder}/big.bin"))!),               Is.EqualTo(SHA256.HashData(big)), "over the API");
            Assert.That(await ApiContent(Alice, $"/shared/{folder}/small.txt"),                                 Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, $"/shared/{folder}/empty.txt"),                                 Is.Empty);

        }

        [Test(Description = "PLAN §4.4 L2 step 3: put -r of a tree and get -r back - every file and every folder, empty ones too.")]
        public async Task ATree_GoesUpAndComesBack()
        {

            var tree = Unique("psftp-tree", "");

            await LocalFile($"{tree}/one.txt",       Scenario.SmallText);
            await LocalFile($"{tree}/a/b/c/two.txt", Encoding.UTF8.GetBytes("deep\n"));
            Directory.CreateDirectory(Local($"{tree}/empty"));

            await PsftpOk(Alice, $"put -r {Quote(Local(tree))} /shared/{tree}", $"get -r /shared/{tree} {Quote(Local(tree + "-back"))}");

            Assert.That(await ApiNames  (Alice, "/shared/" + tree),                                         Is.EquivalentTo(new[] { "a", "empty", "one.txt" }));
            Assert.That(await ApiContent(Alice, $"/shared/{tree}/a/b/c/two.txt"),                           Is.EqualTo(Encoding.UTF8.GetBytes("deep\n")));
            Assert.That(await File.ReadAllBytesAsync(Local(Path.Combine(tree + "-back", "one.txt"))),       Is.EqualTo(Scenario.SmallText));
            Assert.That(await File.ReadAllBytesAsync(Local(Path.Combine(tree + "-back", "a", "b", "c", "two.txt"))), Is.EqualTo(Encoding.UTF8.GetBytes("deep\n")));
            Assert.That(Directory.Exists(Local(Path.Combine(tree + "-back", "empty"))),                     Is.True);

        }

        [Test(Description = "PLAN §4.4 L2 step 3, resume: reput and reget go on where a part of the file is already there.")]
        public async Task ATransfer_IsResumed()
        {

            var name  = Unique("psftp-resume", ".bin");
            var whole = RandomNumberGenerator.GetBytes(1024 * 1024 + 7);

            await ApiPut(Alice, "/shared/" + name, whole[..300_001]);
            await LocalFile("back-" + name, whole[..500_003]);

            await PsftpOk(Alice,
                          $"reput {Quote(await LocalFile(name, whole))} /shared/{name}",
                          $"reget /shared/{name} {Quote(Local("back-" + name))}");

            Assert.That(await ApiContent(Alice, "/shared/" + name),          Is.EqualTo(whole), "up");
            Assert.That(await File.ReadAllBytesAsync(Local("back-" + name)), Is.EqualTo(whole), "down");

        }

        #endregion

        #region 4. Rename, 5. read only

        [Test(Description = "PLAN §4.4 L2 step 4: mv within a mount, to a new name and into a folder.")]
        public async Task Rename_WithinAMount()
        {

            var from = Unique("psftp-from");
            var to   = Unique("psftp-to");

            await ApiPut(Alice, "/shared/" + from, Scenario.SmallText);

            await PsftpOk(Alice, $"mv /shared/{from} /shared/{to}", $"mv /shared/{to} /shared/folder");

            Assert.That(await ApiContent(Alice, "/shared/folder/" + to), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/shared/" + from),      Is.Null);
            Assert.That(await ApiContent(Alice, "/shared/" + to),        Is.Null);

        }

        [Test(Description = "Mimir README, 'SFTP': 'rename refuses where something is at the new path, as SFTP has it' - psftp knows no other rename; and a move into another mount is refused. Nothing is lost.")]
        public async Task Rename_OntoAFile_OrAcrossMounts_IsRefused()
        {

            var from = Unique("psftp-new");
            var to   = Unique("psftp-old");
            var old  = Encoding.UTF8.GetBytes("the old one\n");

            await ApiPut(Alice, "/shared/" + from, Scenario.SmallText);
            await ApiPut(Alice, "/shared/" + to,   old);

            await PsftpRefused(Alice, $"mv /shared/{from} /shared/{to}",   "failure");
            await PsftpRefused(Alice, $"mv /shared/{from} /home/{from}",   "failure");

            Assert.That(await ApiContent(Alice, "/shared/" + from), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/shared/" + to),   Is.EqualTo(old));
            Assert.That(await ApiContent(Alice, "/home/"   + from), Is.Null);

        }

        [Test(Description = "PLAN §4.4 L2 step 5: whatever would change /readonly is 'permission denied', and changes nothing.")]
        public async Task ReadOnly_IsRefused()
        {

            var local = Quote(await LocalFile(Unique("psftp-readonly"), Encoding.UTF8.GetBytes("not to be written\n")));

            foreach (var command in new[] { $"put {local} /readonly/new.txt", $"put {local} /readonly/readme.txt", "mkdir /readonly/new", "rm /readonly/readme.txt",
                                            "mv /readonly/readme.txt /readonly/other.txt", "chmod 644 /readonly/readme.txt" })
                await PsftpRefused(Alice, command, "permission denied");

            Assert.That(await ApiNames  (Alice, "/readonly"),            Is.EqualTo(new[] { "readme.txt" }));
            Assert.That(await ApiContent(Alice, "/readonly/readme.txt"), Is.EqualTo(Scenario.SmallText));

        }

        #endregion

        #region 6. Delete, 7. modes

        [Test(Description = "Mimir README, 'SFTP': 'remove is for files, rmdir for empty directories.'")]
        public async Task Remove_AndRmdir()
        {

            var file  = Unique("psftp-rm");
            var empty = Unique("psftp-empty", "");
            var full  = Unique("psftp-full", "");

            await ApiPut   (Alice, "/shared/" + file, Scenario.SmallText);
            await ApiFolder(Alice, "/shared/" + empty);
            await ApiFolder(Alice, "/shared/" + full);
            await ApiPut   (Alice, $"/shared/{full}/inner.txt", Scenario.SmallText);

            await PsftpRefused(Alice, $"rmdir /shared/{full}", "failure");
            Assert.That(await ApiContent(Alice, $"/shared/{full}/inner.txt"), Is.EqualTo(Scenario.SmallText));

            await PsftpOk(Alice, $"rm /shared/{file}", $"rmdir /shared/{empty}", $"rm /shared/{full}/*", $"rmdir /shared/{full}");

            Assert.That(await ApiNames(Alice, "/shared"), Does.Not.Contain(file).And.Not.Contain(empty).And.Not.Contain(full));

        }

        [Test(Description = "Mimir README, 'SFTP': 'a chmod seems to work, but changes nothing' - psftp asks for the mode first and sends the new one.")]
        public async Task Chmod_ChangesNothing()
        {

            var name = Unique("psftp-chmod");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            await PsftpOk(Alice, $"chmod go-r,u+x /shared/{name}");

            Assert.That(Modes(await PsftpOk(Alice, "ls /shared"))[name], Is.EqualTo("-rw-r--r--"));
            Assert.That(await ApiContent(Alice, "/shared/" + name),      Is.EqualTo(Scenario.SmallText));

        }

        #endregion

        #region 8. Names

        [Test(Description = "PLAN §4.4 L2 step 8: names with characters that mean something elsewhere, and - where psftp takes them as they are, which on Windows it does not - beyond ASCII.")]
        public async Task Names_RoundTrip()
        {

            var folder = Unique("psftp-names", "");
            var names  = SpecialNames.Where(name => !name.Contains('[') && (!OperatingSystem.IsWindows() || name.All(Char.IsAscii))).ToArray();
            var batch  = new List<String> { $"mkdir /shared/{folder}" };

            for (var i = 0; i < names.Length; i++)
            {
                batch.Add($"put {Quote(await LocalFile($"{folder}/{i}", Encoding.UTF8.GetBytes(names[i])))} {Quote($"/shared/{folder}/{names[i]}")}");
                batch.Add($"get {Quote($"/shared/{folder}/{names[i]}")} {Quote(Local($"{folder}/{i}.back"))}");
            }

            await PsftpOk(Alice, [ .. batch ]);

            Assert.That(await ApiNames(Alice, "/shared/" + folder), Is.EquivalentTo(names));

            for (var i = 0; i < names.Length; i++)
                Assert.That(await File.ReadAllTextAsync(Local($"{folder}/{i}.back")), Is.EqualTo(names[i]));

        }

        #endregion

        #region 9. Locks, 10. unavailable

        [Test(Description = "Mimir README, 'SFTP': 'what is locked over WebDAV is Permission denied here.'")]
        public async Task ALockedFile_IsNotChanged()
        {

            var name  = Unique("psftp-locked");
            var local = Quote(await LocalFile(name, Encoding.UTF8.GetBytes("another version\n")));
            await ApiPut(Bob, "/shared/" + name, Scenario.SmallText);

            using (var bob = Api(Bob))
                await bob.Lock("/shared/" + name);

            foreach (var command in new[] { $"put {local} /shared/{name}", $"rm /shared/{name}", $"mv /shared/{name} /shared/{name}.moved" })
                await PsftpRefused(Alice, command, "permission denied");

            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "PLAN §4.4 L2 step 10: /unavailable - its disk is not there - is refused at once, in words that tell it from a path that never was.")]
        public async Task Unavailable_SaysSo()
        {

            var gone  = await Psftp(Alice, [ "ls /unavailable" ]);
            var never = await Psftp(Alice, [ "ls /nowhere" ]);

            Assert.That(gone. Succeeded, Is.False, gone. ToString());
            Assert.That(never.Succeeded, Is.False, never.ToString());
            Assert.That((gone.StdOut + gone.StdErr).Replace("/unavailable", "/nowhere"), Is.Not.EqualTo(never.StdOut + never.StdErr));

        }

        #endregion

    }

}
