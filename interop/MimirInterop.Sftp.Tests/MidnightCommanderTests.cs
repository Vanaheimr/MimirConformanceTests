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

using System.Globalization;
using System.Security.Cryptography;
using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.Sftp.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// L2 with Midnight Commander over sftp:// (PLAN §4.11): its own SFTP client
    /// on libssh2, as a person at the keyboard uses it. Each test has a folder of
    /// its own on both sides, with nothing in it but what it is about.
    /// <para>
    /// What a step did is looked at over the API and on the disk; what mc said
    /// about it - an error dialog is something the user has to answer - is part
    /// of what is tested.
    /// </para>
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithSftp))]
    [Category(TestCategories.WSL)]
    public sealed class MidnightCommanderTests(String TargetName) : LinuxSftpClientFixture(TargetName)
    {

        protected override Task<String?> WhyNotReady()
            => MidnightCommander.WhyUnavailable();

        #region Starting mc

        private readonly Dictionary<String, String>  keys        = [];
        private          String                      knownHosts  = "";

        [OneTimeSetUp]
        public async Task PutTheKeysIntoLinux()
        {

            knownHosts = await KnownHostsLine();

            foreach (var login in new[] { Alice, Bob, Carol })
                keys[login.Login] = await LinuxKey(login);

        }

        private String Url(ScenarioLogin Login, String VirtualPath)
            => $"sftp://{Login.Login}@{Target.SshHost}:{Target.SshPort}{VirtualPath}";

        /// <summary>
        /// mc with a directory of Linux on the left, active, and a path of the
        /// server on the right.
        /// </summary>
        private async Task<MidnightCommander> Open(String Local, String VirtualPath, ScenarioLogin? Login = null)
        {
            var mc = await MidnightCommander.Start(Work, Local, Url(Login ?? Alice, VirtualPath), keys[(Login ?? Alice).Login], knownHosts);

            try
            {
                await mc.Connected();
                return mc;
            }
            catch
            {
                await mc.DisposeAsync();
                throw;
            }

        }

        /// <summary>
        /// A folder in /shared, and one in Linux.
        /// </summary>
        private async Task<(String Local, String Remote)> Folders(String Stem)
        {
            var name = Unique(Stem);
            await ApiFolder(Alice, "/shared/" + name);
            await Linux($"mkdir -p {Work}/{name}");
            return ($"{Work}/{name}", "/shared/" + name);
        }

        /// <summary>F5 or F6 on what the cursor is on, to the other panel.</summary>
        private static async Task CopyOrMove(MidnightCommander Mc, String Key = "F5")
        {
            await Mc.Press(Key);
            await Mc.UntilDialog(Key == "F5" ? "Copy" : "Move");
            await Mc.Press("Enter");
        }

        private static Byte[] Bytes(String Text)
            => Encoding.UTF8.GetBytes(Text);

        #endregion


        #region Connecting, and what is there

        [Test(Description = "PLAN §4.11: mc asks about a host key it does not know and keeps it - the one Mimir's banner names -, and does not ask again.")]
        public async Task TheHostKey_IsAskedForOnce()
        {

            var sha1 = Convert.ToHexStringLower(SHA1.HashData(Convert.FromBase64String(knownHosts.Split(' ')[2])));

            await using var mc = await MidnightCommander.Start(Work, Work, Url(Alice, "/home"), keys[Alice.Login], KnownHosts: "");

            var question = await mc.UntilDialog("Warning");

            Assert.That(question.Replace(":", ""), Does.Contain(sha1), question);

            await mc.Press("y");
            await mc.UntilDialog("Information");
            await mc.Press("Enter");
            await mc.Connected();

            var kept = (await Linux($"cat {mc.Home}/.ssh/known_hosts")).Trim();

            Assert.That(await Linux($"ssh-keygen -lf {mc.Home}/.ssh/known_hosts"), Does.Contain(Target.HostKeyFingerprint.Split(' ')[1]));

            await using var again = await MidnightCommander.Start(Work, Work, Url(Alice, "/home"), keys[Alice.Login], kept);
            await again.Connected();

        }

        private static IEnumerable<TestCaseData> SomeLogins
            => new[] { Alice, Bob, Carol }.Select(login => new TestCaseData(login).SetArgDisplayNames(login.Login));

        [TestCaseSource(nameof(SomeLogins))]
        [Description("Mimir README, 'SFTP': 'What a login sees and may do is what it may over HTTP and WebDAV'; '/' has its home and the mounts it may read.")]
        public async Task TheRoot_ShowsWhatTheLoginMaySee(ScenarioLogin Login)
        {
            // mc asks after every name it was given. For /unavailable, whose disk
            // is not there, the answer is Failure - version 3 knows no better
            // one -, and mc shows that before it shows the rest.
            await using var mc = await MidnightCommander.Start(Work, Work, Url(Login, "/"), keys[Login.Login], knownHosts);
            await mc.Finish();
            await mc.Connected();

            Assert.That(mc.LastScreen.Right, Is.EquivalentTo(Target.Scenario.VisibleRoot(Login)), mc.LastScreen.ToString());
        }

        [Test(Description = "Mimir README, 'SSH': 'Passwords are taken over SSH never.' mc has no key, and the login's right password does not let it in.")]
        public async Task ThePassword_DoesNotLetIn()
        {

            await using var mc = await MidnightCommander.Start(Work, Work, Url(Alice, "/"), KeyFile: null, knownHosts);

            // It asks where the server offers keyboard-interactive - mimir-cli,
            // for one-time passwords -, and gives up where there are only keys.
            var asked = (await mc.Until("the question for the password, or no server",
                                        screen => screen.IsIdle || screen.Dialogs.Any(title => title.Contains("Enter password for alice")))).Dialogs.Count > 0;

            if (asked)
            {
                await mc.Type(Alice.Password);
                await mc.Press("Enter");
                await mc.Finish();
            }

            Assert.That(mc.LastScreen.RightPath, Does.Not.Contain("@"), mc.LastScreen.ToString());

        }

        #endregion

        #region F5: up and down

        [Test(Description = "PLAN §4.11: F5 to the server - the file arrives with its time of change, and mc has nothing to say.")]
        public async Task ACopy_Up()
        {

            var (local, remote) = await Folders("up");
            var content         = await RandomLinuxFile(local + "/file.bin", 300_000);

            await using var mc = await Open(local, remote);
            await mc.Select("file.bin");
            await CopyOrMove(mc);
            var errors = await mc.Finish();

            Assert.That(await ApiContent(Alice, remote + "/file.bin"),   Is.EqualTo(content));
            Assert.That(await ApiModified(Alice, remote + "/file.bin"),  Is.EqualTo(Then).Within(TimeSpan.FromSeconds(1)));
            Assert.That(errors,                                          Is.Empty);
            Assert.That(mc.LastScreen.Right,                             Is.EqualTo(new[] { "file.bin" }));

        }

        [Test(Description = "PLAN §4.11: F5 from the server - content and time of change arrive.")]
        public async Task ACopy_Down()
        {

            var (local, remote) = await Folders("down");
            var content         = RandomNumberGenerator.GetBytes(300_000);
            await ApiPut(Alice, remote + "/file.bin", content);
            File.SetLastWriteTimeUtc(Path.Combine(SharedOnDisk(remote[8..]), "file.bin"), Then.UtcDateTime);

            await using var mc = await Open(local, remote);
            await mc.Press("Tab");
            await mc.Select("file.bin");
            await CopyOrMove(mc);
            var errors = await mc.Finish();

            Assert.That(await LinuxContent (local + "/file.bin"),  Is.EqualTo(content));
            Assert.That(await LinuxModified(local + "/file.bin"),  Is.EqualTo(Then));
            Assert.That(errors,                                    Is.Empty);

        }

        [TestCase("755", Description = "FINDINGS S-1: a script. mc sets the mode after every copy; what Mimir refuses it shows as an error the user has to answer.")]
        [TestCase("664", Description = "FINDINGS S-1: a file made with umask 002.")]
        [TestCase("600", Description = "FINDINGS S-1: a file made with umask 077.")]
        [Category(TestCategories.KnownIssue)]
        public async Task ACopy_Up_OfAFileWithAnotherMode_WithoutAnError(String Mode)
        {

            var (local, remote) = await Folders("mode");
            await LinuxFile(local + "/file.txt", Scenario.SmallText, Mode);

            await using var mc = await Open(local, remote);
            await mc.Select("file.txt");
            await CopyOrMove(mc);

            Assert.That(await mc.Finish(), Is.Empty);

        }

        [TestCase("755")]
        [TestCase("664")]
        [TestCase("600")]
        [Description("Whatever mc says about the mode (FINDINGS S-1): the file is there, whole, with its time of change.")]
        public async Task ACopy_Up_OfAFileWithAnotherMode_Arrives(String Mode)
        {

            var (local, remote) = await Folders("mode");
            await LinuxFile(local + "/file.txt", Scenario.SmallText, Mode);

            await using var mc = await Open(local, remote);
            await mc.Select("file.txt");
            await CopyOrMove(mc);
            await mc.Finish();

            Assert.That(await ApiContent (Alice, remote + "/file.txt"),  Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiModified(Alice, remote + "/file.txt"),  Is.EqualTo(Then).Within(TimeSpan.FromSeconds(1)));

        }

        /// <summary>Names beyond ASCII, and with characters a URL or a shell would take for something else.</summary>
        private static readonly String[] SpecialNames = [ "ärger.txt", "with space.txt", "日本語.txt", "plus+and&amp.txt", "emoji-🦊.txt", "100%.txt", "copy%20of.txt",
                                                          "brackets[1].txt", "it's.txt", "#hash.txt", ".hidden", "at@sign.txt", new String('ä', 125) + ".txt" ];

        [Test(Description = "PLAN §4.11 and §4.3: a tree with every special name, F5 to the server and F5 back - all of it arrives, under the same names, both times.")]
        public async Task ATree_WithSpecialNames_UpAndDown()
        {

            var (local, remote) = await Folders("tree");

            await Task.WhenAll(SpecialNames.Select(name => LinuxFile($"{local}/tree/sub/{name}", Bytes(name))).
                                            Append(LinuxFile($"{local}/tree/top.txt", Bytes("top"))));
            await Linux($"find {local}/tree -type d -exec chmod 755 {{}} + && mkdir {local}-back");

            await using (var up = await Open(local, remote))
            {
                await up.Select("tree");
                await CopyOrMove(up);
                Assert.That(await up.Finish(), Is.Empty);
            }

            Assert.That(await ApiNames(Alice, remote + "/tree"),      Is.EquivalentTo(new[] { "sub", "top.txt" }));
            Assert.That(await ApiNames(Alice, remote + "/tree/sub"),  Is.EquivalentTo(SpecialNames));

            // On the disk, not over the API, which takes no "%20" within a name (X-1).
            foreach (var name in SpecialNames)
                Assert.That(await File.ReadAllTextAsync(Path.Combine(SharedOnDisk(remote[8..]), "tree", "sub", name)), Is.EqualTo(name));

            await using (var down = await Open(local + "-back", remote))
            {
                await down.Press("Tab");
                await down.Select("tree");
                await CopyOrMove(down);
                Assert.That(await down.Finish(), Is.Empty);
            }

            Assert.That(await Linux($"diff -r {local}/tree {local}-back/tree && echo same"), Is.EqualTo("same\n"));

        }

        [Test(Description = "FINDINGS S-1: a tree whose folders have another mode than the 0755 Mimir shows (umask 002).")]
        [Category(TestCategories.KnownIssue)]
        public async Task ATree_WithFoldersOfAnotherMode_WithoutAnError()
        {

            var (local, remote) = await Folders("tree775");
            await LinuxFile($"{local}/tree/file.txt", Scenario.SmallText);
            await Linux($"chmod 775 {local}/tree");

            await using var mc = await Open(local, remote);
            await mc.Select("tree");
            await CopyOrMove(mc);

            Assert.That(await mc.Finish(), Is.Empty);

        }

        [Test(Description = "F5 onto a file that is there: mc asks, 'Yes' replaces it whole - also where the old one was longer.")]
        public async Task ACopy_OntoAnExistingFile_ReplacesIt()
        {

            var (local, remote) = await Folders("replace");
            await LinuxFile(local + "/file.txt", Bytes("new"));
            await ApiPut(Alice, remote + "/file.txt", Bytes("what was there before, and longer"));

            await using var mc = await Open(local, remote);
            await mc.Select("file.txt");
            await CopyOrMove(mc);
            await mc.UntilDialog("File exists");
            await mc.Press("y");

            Assert.That(await mc.Finish(),                              Is.Empty);
            Assert.That(await ApiText(Alice, remote + "/file.txt"),     Is.EqualTo("new"));

        }

        #endregion

        #region Going on with a copy

        [Test(Description = "PLAN §4.11: 'Reget' sends what the server's file does not have yet, and leaves what it has.")]
        public async Task ACopy_Up_GoesOn()
        {

            var (local, remote) = await Folders("resume");
            var content         = await RandomLinuxFile(local + "/file.bin", 3 * 1024 * 1024);
            await ApiPut(Alice, remote + "/file.bin", content[..(1024 * 1024 + 7)]);

            await using var mc = await Open(local, remote);
            await mc.Select("file.bin");
            await CopyOrMove(mc);
            await mc.UntilDialog("File exists");
            await mc.Press("r");

            Assert.That(await mc.Finish(),                               Is.Empty);
            Assert.That(await ApiContent(Alice, remote + "/file.bin"),   Is.EqualTo(content));

        }

        [Test(Description = "PLAN §4.11: a copy from the server goes on past 4 GiB - an offset that needs more than 32 bits.")]
        [Category(TestCategories.Slow)]
        public async Task ACopy_Down_GoesOnBeyond4GiB()
        {

            const Int64 There = 4L * 1024 * 1024 * 1024;

            var (local, remote) = await Folders("4GiB");
            var tail            = RandomNumberGenerator.GetBytes(1024 * 1024);
            var disk            = Path.Combine(SharedOnDisk(remote[8..]), "file.bin");

            try
            {

                // Zeros, that nobody has to send: both sides have them already.
                await using (var file = new FileStream(disk, FileMode.CreateNew))
                {
                    file.SetLength(There);
                    file.Position = There;
                    await file.WriteAsync(tail);
                }

                await Linux($"truncate -s {There} {local}/file.bin");

                await using var mc = await Open(local, remote);
                await mc.Press("Tab");
                await mc.Select("file.bin");
                await CopyOrMove(mc);
                await mc.UntilDialog("File exists");
                await mc.Press("r");

                Assert.That(await mc.Finish(), Is.Empty);

                Assert.That((await Linux($"stat -c %s {local}/file.bin")).Trim(),                                      Is.EqualTo((There + tail.Length).ToString(CultureInfo.InvariantCulture)));
                Assert.That((await Linux($"tail -c {tail.Length} {local}/file.bin | sha256sum | cut -d' ' -f1")).Trim(),  Is.EqualTo(Convert.ToHexStringLower(SHA256.HashData(tail))));

            }
            finally
            {
                File.Delete(disk);
                await LinuxPeer.RunAsync($"rm -f {local}/file.bin", TimeSpan.FromSeconds(30));
            }

        }

        #endregion

        #region F6: rename and move

        /// <summary>F6 on what the cursor is on, to a target typed into the dialog.</summary>
        private static async Task MoveTo(MidnightCommander Mc, String Target)
        {

            await Mc.Press("F6");
            await Mc.UntilDialog("Move");

            // The field is filled with the other panel's path.
            await Mc.Press("C-a", "C-k");
            await Mc.Type(Target);
            await Mc.Until("the target in the dialog", screen => screen.Dialog("Move")?.Contains(Target.Split('/')[^1]) == true);
            await Mc.Press("Enter");

        }

        [Test(Description = "PLAN §4.11: F6 within a mount renames - content and time of change stay.")]
        public async Task ARename()
        {

            var (local, remote) = await Folders("rename");
            await ApiPut(Alice, remote + "/old.txt", Scenario.SmallText);
            File.SetLastWriteTimeUtc(Path.Combine(SharedOnDisk(remote[8..]), "old.txt"), Then.UtcDateTime);

            await using var mc = await Open(local, remote);
            await mc.Press("Tab");
            await mc.Select("old.txt");
            await MoveTo(mc, "new name.txt");

            Assert.That(await mc.Finish(),                                 Is.Empty);
            Assert.That(await ApiNames   (Alice, remote),                  Is.EqualTo(new[] { "new name.txt" }));
            Assert.That(await ApiContent (Alice, remote + "/new name.txt"),  Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiModified(Alice, remote + "/new name.txt"),  Is.EqualTo(Then).Within(TimeSpan.FromSeconds(1)));

        }

        [Test(Description = "Mimir README, 'SFTP': 'rename refuses where something is at the new path, as SFTP has it'. mc shows that - as with OpenSSH's server - and then copies and removes: nothing is lost, and the new name has the new content.")]
        public async Task ARename_OntoAnExistingName_LosesNothing()
        {

            var (local, remote) = await Folders("onto");
            await ApiPut(Alice, remote + "/a.txt", Bytes("a"));
            await ApiPut(Alice, remote + "/b.txt", Bytes("what b was"));

            await using var mc = await Open(local, remote);
            await mc.Press("Tab");
            await mc.Select("a.txt");
            await MoveTo(mc, "b.txt");
            await mc.UntilDialog("File exists");
            await mc.Press("y");
            await mc.Finish();

            Assert.That(await ApiNames(Alice, remote),              Is.EqualTo(new[] { "b.txt" }));
            Assert.That(await ApiText (Alice, remote + "/b.txt"),   Is.EqualTo("a"));

        }

        [Test(Description = "Mimir README, 'SFTP': 'A move into another mount is refused, as everywhere - the client copies.' mc does: the file is in the other mount, whole, and gone from the first.")]
        public async Task AMove_IntoAnotherMount_CopiesAndRemoves()
        {

            var (_, remote) = await Folders("across");
            var name        = Unique("across") + ".txt";
            await ApiPut(Alice, $"{remote}/{name}", Scenario.SmallText);

            await using var mc = await Open(Url(Alice, remote), "/teams/sales");
            await mc.Select(name);
            await CopyOrMove(mc, "F6");
            await mc.Finish();

            Assert.That(await ApiContent(Alice, "/teams/sales/" + name),  Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiNames  (Alice, remote),                  Is.Empty);

        }

        #endregion

        #region F7, F8, F3, F4

        [Test(Description = "PLAN §4.11: F7 makes a folder.")]
        public async Task AFolder_IsMade()
        {

            var (local, remote) = await Folders("mkdir");

            await using var mc = await Open(local, remote);
            await mc.Press("Tab", "F7");
            await mc.Until("the question for the name", screen => screen.Dialogs.Any(title => title.Contains("Create a new")));
            await mc.Type("new folder ü");
            await mc.Press("Enter");

            Assert.That(await mc.Finish(),                Is.Empty);
            Assert.That(await ApiNames(Alice, remote),    Is.EqualTo(new[] { "new folder ü" }));

        }

        [Test(Description = "PLAN §4.11: F8 removes a file, and a folder with everything in it once asked - and nothing beside them.")]
        public async Task AFile_AndATree_AreDeleted()
        {

            var (local, remote) = await Folders("delete");
            await ApiFolder(Alice, remote + "/tree");
            await ApiFolder(Alice, remote + "/tree/sub");
            await ApiPut(Alice, remote + "/tree/one.txt",     Scenario.SmallText);
            await ApiPut(Alice, remote + "/tree/sub/two.txt", Scenario.SmallText);
            await ApiPut(Alice, remote + "/file.txt",         Scenario.SmallText);
            await ApiPut(Alice, remote + "/stays.txt",        Scenario.SmallText);

            await using var mc = await Open(local, remote);
            await mc.Press("Tab");

            await mc.Select("file.txt");
            await mc.Press("F8");
            await mc.UntilDialog("Delete");
            await mc.Press("y");
            Assert.That(await mc.Finish(),                Is.Empty);
            Assert.That(await ApiNames(Alice, remote),    Is.EquivalentTo(new[] { "stays.txt", "tree" }));

            await mc.Select("tree");
            await mc.Press("F8");
            await mc.UntilDialog("Delete");
            await mc.Press("y");
            await mc.Until("the question for the tree", screen => screen.Text.Contains("Delete it recursively?"));
            await mc.Press("l");                                                      // "All"
            Assert.That(await mc.Finish(),                Is.Empty);
            Assert.That(await ApiNames(Alice, remote),    Is.EqualTo(new[] { "stays.txt" }));

        }

        [Test(Description = "PLAN §4.11: F3 shows a file; F4 changes it in mc's editor, and F2 saves it on the server.")]
        public async Task AFile_IsViewed_AndEdited()
        {

            var (local, remote) = await Folders("edit");
            await ApiPut(Alice, remote + "/file.txt", Bytes("Hello, Mimir!\nThe second line.\n"));

            await using var mc = await Open(local, remote);
            await mc.Press("Tab");
            await mc.Select("file.txt");

            await mc.Press("F3");
            await mc.Until("the file", screen => screen.Text.Contains("The second line.") && screen.Text.Contains("3Quit"));
            await mc.Press("F10");
            await mc.Until("its panels again", screen => screen.IsIdle);

            await mc.Press("F4");
            await mc.Until("the file in the editor", screen => screen.Text.Contains("The second line.") && screen.Text.Contains("2Save"));
            await mc.Type("Edited: ");
            await mc.Press("F2");
            await mc.UntilDialog("Save file");
            await mc.Press("Enter");
            await mc.Until("the file as saved", screen => screen.Dialogs.Count == 0 && screen.Text.Contains("[----]"));
            await mc.Press("F10");

            Assert.That(await mc.Finish(),                             Is.Empty);
            Assert.That(await ApiText(Alice, remote + "/file.txt"),    Is.EqualTo("Edited: Hello, Mimir!\nThe second line.\n"));

        }

        #endregion

        #region What the login may not

        [Test(Description = "PLAN §4.11: F5, F7 and F8 in /readonly are refused with an error in mc, not a hang, and nothing changes there.")]
        public async Task ReadOnly_RefusesEverything()
        {

            var (local, _) = await Folders("readonly");
            var before     = await ApiNames(Alice, "/readonly");
            await LinuxFile(local + "/file.txt", Scenario.SmallText);

            await using var mc = await Open(local, "/readonly");

            await mc.Select("file.txt");
            await CopyOrMove(mc);
            Assert.That(await mc.Finish(), Is.Not.Empty, "F5");

            await mc.Press("Tab");
            await mc.Select("readme.txt");
            await mc.Press("F8");
            await mc.UntilDialog("Delete");
            await mc.Press("y");
            Assert.That(await mc.Finish(), Is.Not.Empty, "F8");

            await mc.Press("F7");
            await mc.Until("the question for the name", screen => screen.Dialogs.Any(title => title.Contains("Create a new")));
            await mc.Type("folder");
            await mc.Press("Enter");
            Assert.That(await mc.Finish(), Is.Not.Empty, "F7");

            Assert.That(await ApiNames(Alice, "/readonly"), Is.EquivalentTo(before));

        }

        [Test(Description = "L3 (PLAN §4.11): a grant taken away while mc is connected - what mc still shows can neither be read again nor copied.")]
        public async Task AGrantTakenAway_WhileConnected()
        {

            var (local, _) = await Folders("revoked");

            await Target.Administration!.Grant("/private", Bob.Login, ScenarioAccess.Read);

            try
            {

                await using var mc = await Open(local, "/private", Bob);
                Assert.That(mc.LastScreen.Right, Is.EqualTo(new[] { "secret.txt" }));

                await Target.Administration!.Grant("/private", Bob.Login, ScenarioAccess.None);

                await mc.Press("Tab");
                await mc.Select("secret.txt");
                await mc.Press("F5");                       // no dialog to copy: mc looks at the file first
                await mc.UntilDialog("Error");
                Assert.That(await mc.Finish(),                             Is.Not.Empty, "F5");
                Assert.That(await LinuxContent(local + "/secret.txt"),     Is.Null.Or.Empty);

                await mc.Press("C-r");
                Assert.That(await mc.Finish(),                             Is.Not.Empty, "C-r");

            }
            finally
            {
                await Target.Administration!.Grant("/private", Bob.Login, ScenarioAccess.None);
            }

        }

        #endregion

    }

}
