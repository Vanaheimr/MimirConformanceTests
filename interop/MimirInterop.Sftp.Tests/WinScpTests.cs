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

using System.Security.Cryptography;
using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.Sftp.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// L2 with WinSCP over SFTP, on Windows: the steps of PLAN §4.4 as with
    /// WebDAV, in the protocol WinSCP was made for. A file of more than 100 KB
    /// goes up as "name.filepart" and is renamed then, WinSCP's default; the
    /// time of change is sent along unless it is told not to.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithSftp))]
    public sealed class WinScpTests(String TargetName) : SftpClientFixture(TargetName)
    {

        private String Program = "";

        #region Start, and running WinSCP

        [OneTimeSetUp]
        public async Task FindTheProgram_AndMakeTheKeys()
        {

            if (WinScp.WhyUnavailable(out Program) is String why)
                Assert.Ignore(why);

            foreach (var login in new[] { Alice, Bob, Carol })
                await PuttyKey.WriteAsync(Target.KeyFileOf(login.Login)!, Key(login));

        }

        private String Key(ScenarioLogin Login)
            => Local($"{Login.Login}.ppk");

        private static String Quote(String Text)
            => WinScp.Quote(Text);

        private Task<WinScp.Session> Session(ScenarioLogin Login, IEnumerable<String> Commands, String? KeyFile = null)
            => WinScp.RunAsync(Program, Work,
                               $"open sftp://{Login.Login}@127.0.0.1:{Target.SshPort}/ -privatekey={Quote(KeyFile ?? Key(Login))} -hostkey={Quote($"ssh-ed25519 255 {Target.HostKeyFingerprint.Split(' ')[1]["SHA256:".Length..]}")}",
                               Commands);

        private async Task<WinScp.Session> SessionOk(ScenarioLogin Login, params String[] Commands)
        {
            var session = await Session(Login, Commands);
            Assert.That(session.Succeeded, Is.True, session.ToString());
            return session;
        }

        #endregion


        #region 1. Signing in, 2. listing

        [Test(Description = "PLAN §4.4 L2 steps 1 and 2: alice signs in with her key; '/' has her home and exactly the mounts she may read, with the modes Mimir's README promises.")]
        public async Task SignIn_AndList_TheMounts()
        {

            var session = await SessionOk(Alice, "ls /");

            Assert.That(session.Names,              Is.EquivalentTo(Target.Scenario.VisibleRoot(Alice)), session.ToString());
            Assert.That(session.Modes["shared"],    Is.EqualTo("drwxr-xr-x"));
            Assert.That(session.Modes["readonly"],  Is.EqualTo("dr-xr-xr-x"));

        }

        [Test(Description = "PLAN §4.4 L2 step 1: another login's key lets nobody in.")]
        public async Task AWrongKey_IsNotLetIn()
        {

            var session = await Session(Alice, [ "ls /" ], Key(Bob));

            Assert.That(session.Succeeded, Is.False,                       session.ToString());
            Assert.That(session.Output,    Does.Not.Contain("readonly"),   session.ToString());

        }

        [Test(Description = "PLAN §4.4 L2 step 2: carol, without a grant of /teams and /private, sees neither.")]
        public async Task Carol_SeesOnlyWhatSheMay()
        {
            var session = await SessionOk(Carol, "ls /");
            Assert.That(session.Names, Is.EquivalentTo(Target.Scenario.VisibleRoot(Carol)), session.ToString());
        }

        #endregion

        #region 3. Upload and download, synchronize

        [Test(Description = "PLAN §4.4 L2 step 3: put of a small and a 20 MiB file and get back - the same bytes here and over the API, no '.filepart' left over; and once more over the files that are there now.")]
        public async Task Put_Get_SameBytes()
        {

            var name = Unique("winscp-copy", "");
            var big  = RandomNumberGenerator.GetBytes(20 * 1024 * 1024);

            await LocalFile($"{name}/small.txt", Scenario.SmallText);
            await LocalFile($"{name}/big.bin",   RandomNumberGenerator.GetBytes(300_000));

            await SessionOk(Alice, $"mkdir /shared/{name}", $"put {Quote(Path.Combine(Local(name), "*"))} /shared/{name}/");

            await LocalFile($"{name}/big.bin",   big);

            await SessionOk(Alice,
                            $"put {Quote(Path.Combine(Local(name), "*"))} /shared/{name}/",
                            $"get /shared/{name}/big.bin {Quote(Local($"{name}-back.bin"))}");

            Assert.That(SHA256.HashData(await File.ReadAllBytesAsync(Local($"{name}-back.bin"))),  Is.EqualTo(SHA256.HashData(big)), "back here");
            Assert.That(SHA256.HashData((await ApiContent(Alice, $"/shared/{name}/big.bin"))!),    Is.EqualTo(SHA256.HashData(big)), "over the API");
            Assert.That(await ApiContent(Alice, $"/shared/{name}/small.txt"),                      Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiNames  (Alice, $"/shared/{name}"),                                Is.EquivalentTo(new[] { "big.bin", "small.txt" }));

        }

        [Test(Description = "PLAN §4.4 L2 step 3, resume: where a '.filepart' of an earlier try is there, put -resume goes on with it.")]
        public async Task AnUpload_IsResumed()
        {

            var name  = Unique("winscp-resume", ".bin");
            var whole = RandomNumberGenerator.GetBytes(1024 * 1024 + 7);

            await ApiPut(Alice, $"/shared/{name}.filepart", whole[..300_001]);

            await SessionOk(Alice, $"put -resume {Quote(await LocalFile(name, whole))} /shared/{name}");

            Assert.That(await ApiContent(Alice, "/shared/" + name),                Is.EqualTo(whole));
            Assert.That(await ApiContent(Alice, $"/shared/{name}.filepart"),       Is.Null);

        }

        [Test(Description = "PLAN §4.4 L2: synchronize remote of a tree, then a file changed, one removed and one added here and synchronized again with -delete - the API sees exactly the local tree, and a third time there is nothing to do: the times of change were kept.")]
        public async Task Synchronize_ATree_AndItsChanges()
        {

            var name  = Unique("winscp-sync", "");
            var local = Local(name);

            for (var i = 1; i <= 6; i++)
            {
                await LocalFile($"{name}/f{i}.txt",       Encoding.UTF8.GetBytes($"file {i}\n"));
                await LocalFile($"{name}/a/a{i}.bin",     RandomNumberGenerator.GetBytes(i * 1000));
                await LocalFile($"{name}/a/b/c/c{i}.txt", Encoding.UTF8.GetBytes($"deep {i}\n"));
            }
            Directory.CreateDirectory(Path.Combine(local, "d"));

            await SessionOk(Alice, $"mkdir /shared/{name}", $"synchronize remote {Quote(local)} /shared/{name}");

            await LocalFile($"{name}/f1.txt", Encoding.UTF8.GetBytes("changed, and longer than before\n"));
            File.SetLastWriteTimeUtc(Path.Combine(local, "f1.txt"), DateTime.UtcNow.AddMinutes(5));
            File.Delete(Path.Combine(local, "f2.txt"));
            await LocalFile($"{name}/d/new.txt", Encoding.UTF8.GetBytes("new\n"));

            await SessionOk(Alice, $"synchronize remote -delete {Quote(local)} /shared/{name}");

            Assert.That(await ApiNames  (Alice, $"/shared/{name}"),            Is.EquivalentTo(new[] { "a", "d", "f1.txt", "f3.txt", "f4.txt", "f5.txt", "f6.txt" }));
            Assert.That(await ApiContent(Alice, $"/shared/{name}/f1.txt"),     Is.EqualTo(Encoding.UTF8.GetBytes("changed, and longer than before\n")));
            Assert.That(await ApiContent(Alice, $"/shared/{name}/d/new.txt"),  Is.EqualTo(Encoding.UTF8.GetBytes("new\n")));
            Assert.That(await ApiNames  (Alice, $"/shared/{name}/a/b/c"),      Has.Count.EqualTo(6));

            var third = await SessionOk(Alice, $"synchronize remote -delete {Quote(local)} /shared/{name}");

            Assert.That(third.Output, Does.Not.Contain("f3.txt").And.Not.Contain("new.txt"), third.ToString());

        }

        #endregion

        #region 4. Rename and move, 5. read only

        [Test(Description = "PLAN §4.4 L2 step 4: mv within a mount, to a new name and into a folder.")]
        public async Task Rename_AndMove_WithinAMount()
        {

            var from = Unique("winscp-from");
            var to   = Unique("winscp-to");
            await ApiPut(Alice, "/shared/" + from, Scenario.SmallText);

            await SessionOk(Alice, $"mv /shared/{from} /shared/{to}", $"mv /shared/{to} /shared/folder/");

            Assert.That(await ApiContent(Alice, "/shared/folder/" + to), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/shared/" + from),      Is.Null);
            Assert.That(await ApiContent(Alice, "/shared/" + to),        Is.Null);

        }

        [Test(Description = "Mimir README, 'SFTP': 'A move into another mount is refused' - WinSCP reports it, and nothing is lost.")]
        public async Task Move_AcrossMounts_LosesNothing()
        {

            var name    = Unique("winscp-across");
            await ApiPut(Alice, "/shared/" + name, Scenario.SmallText);

            var session = await Session(Alice, [ $"mv /shared/{name} /home/{name}" ]);

            Assert.That(session.Succeeded, Is.False, session.ToString());
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));
            Assert.That(await ApiContent(Alice, "/home/"   + name), Is.Null);

        }

        [Test(Description = "PLAN §4.4 L2 step 5: put, mkdir and rm in /readonly are refused, and nothing is changed.")]
        public async Task ReadOnly_IsRefused()
        {

            var local = Quote(await LocalFile(Unique("winscp-readonly"), Encoding.UTF8.GetBytes("not to be written\n")));

            foreach (var command in new[] { $"put {local} /readonly/new.txt", $"put {local} /readonly/readme.txt", "mkdir /readonly/new", "rm /readonly/readme.txt" })
            {
                var session = await Session(Alice, [ command ]);
                Assert.That(session.Succeeded, Is.False, command + "\n" + session);
            }

            Assert.That(await ApiNames  (Alice, "/readonly"),            Is.EqualTo(new[] { "readme.txt" }));
            Assert.That(await ApiContent(Alice, "/readonly/readme.txt"), Is.EqualTo(Scenario.SmallText));

        }

        #endregion

        #region 6. Delete, 7. time of change and modes

        [Test(Description = "PLAN §4.4 L2 step 6: rm of a file and rmdir of an empty folder and of a full one, which WinSCP empties itself - all gone for the API.")]
        public async Task Delete_FileEmptyAndFullFolder()
        {

            var file  = Unique("winscp-rm");
            var empty = Unique("winscp-empty", "");
            var full  = Unique("winscp-full", "");

            await ApiPut   (Alice, "/shared/" + file, Scenario.SmallText);
            await ApiFolder(Alice, "/shared/" + empty);
            await ApiFolder(Alice, "/shared/" + full);
            await ApiFolder(Alice, $"/shared/{full}/a");
            await ApiPut   (Alice, $"/shared/{full}/a/inner.txt", Scenario.SmallText);

            await SessionOk(Alice, $"rm /shared/{file}", $"rmdir /shared/{empty}", $"rmdir /shared/{full}");

            Assert.That(await ApiNames(Alice, "/shared"), Does.Not.Contain(file).And.Not.Contain(empty).And.Not.Contain(full));

        }

        [Test(Description = "PLAN §4.4 L2 step 7: an upload keeps the local file's time of change, a small one and one that goes by way of '.filepart'; a download keeps Mimir's.")]
        public async Task TheTimeOfChange_IsKept()
        {

            var small = Unique("winscp-mtime");
            var large = Unique("winscp-mtime", ".bin");

            File.SetLastWriteTimeUtc(await LocalFile(small, Scenario.SmallText),                         Then.UtcDateTime);
            File.SetLastWriteTimeUtc(await LocalFile(large, RandomNumberGenerator.GetBytes(300_000)),    Then.UtcDateTime);

            await SessionOk(Alice,
                            $"put {Quote(Local(small))} /shared/{small}",
                            $"put {Quote(Local(large))} /shared/{large}",
                            $"get /shared/{small} {Quote(Local(small + ".back"))}");

            Assert.That(await ApiModified(Alice, "/shared/" + small),        Is.EqualTo(Then));
            Assert.That(await ApiModified(Alice, "/shared/" + large),        Is.EqualTo(Then));
            Assert.That(File.GetLastWriteTimeUtc(Local(small + ".back")),    Is.EqualTo(Then.UtcDateTime));

        }

        [Test(Description = "Mimir README, 'SFTP': another mode is passed over where the login may write - put -permissions and chmod go without an error, and the mode stays what Mimir shows.")]
        public async Task OtherPermissions_ArePassedOver()
        {

            var name = Unique("winscp-mode");

            await SessionOk(Alice, $"put -permissions=600 {Quote(await LocalFile(name, Scenario.SmallText))} /shared/{name}", $"chmod 777 /shared/{name}");

            var session = await SessionOk(Alice, "ls /shared");

            Assert.That(session.Modes[name],                             Is.EqualTo("-rw-r--r--"), session.ToString());
            Assert.That(await ApiContent(Alice, "/shared/" + name),      Is.EqualTo(Scenario.SmallText));

        }

        #endregion

        #region 8. Names

        [Test(Description = "PLAN §4.4 L2 step 8: names beyond ASCII and with characters that mean something elsewhere go up as they are and come back.")]
        public async Task Names_RoundTrip()
        {

            var name = Unique("winscp-names", "");

            foreach (var file in SpecialNames)
                await LocalFile($"{name}/{file}", Encoding.UTF8.GetBytes(file));

            await SessionOk(Alice, $"put {Quote(Local(name))} /shared/", $"get /shared/{name} {Quote(Local(name + "-back"))}");

            Assert.That(await ApiNames(Alice, "/shared/" + name),                                  Is.EquivalentTo(SpecialNames));
            Assert.That(Directory.GetFiles(Local(name + "-back")).Select(Path.GetFileName),        Is.EquivalentTo(SpecialNames));

            foreach (var file in SpecialNames)
                Assert.That(await File.ReadAllTextAsync(Path.Combine(Local(name + "-back"), file)), Is.EqualTo(file));

        }

        #endregion

        #region 9. Locks, 10. unavailable

        [Test(Description = "Mimir README, 'SFTP': 'what is locked over WebDAV is Permission denied here' - the file stays as it was, by way of '.filepart' too.")]
        public async Task ALockedFile_IsNotOverwritten()
        {

            var name = Unique("winscp-locked");
            await ApiPut(Bob, "/shared/" + name, Scenario.SmallText);

            using (var bob = Api(Bob))
                await bob.Lock("/shared/" + name);

            var small = await Session(Alice, [ $"put {Quote(await LocalFile(name, Encoding.UTF8.GetBytes("alice's version\n")))} /shared/{name}" ]);
            var large = await Session(Alice, [ $"put {Quote(await LocalFile(name, RandomNumberGenerator.GetBytes(300_000)))} /shared/{name}" ]);

            Assert.That(small.Succeeded, Is.False, small.ToString());
            Assert.That(large.Succeeded, Is.False, large.ToString());
            Assert.That(await ApiContent(Alice, "/shared/" + name), Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "PLAN §4.4 L2 step 10: /unavailable - its disk is not there - is refused, and is not listed as an empty folder.")]
        public async Task Unavailable_IsNoEmptyFolder()
        {
            var session = await Session(Alice, [ "ls /unavailable" ]);
            Assert.That(session.Succeeded, Is.False, session.ToString());
        }

        #endregion

    }

}
