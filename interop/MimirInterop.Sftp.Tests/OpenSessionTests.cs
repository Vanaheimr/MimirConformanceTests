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

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.Sftp.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// What happens to an SFTP session that is open while something is changed
    /// elsewhere: a grant taken away, a login removed, a lock taken (PLAN §4.4
    /// L3). OpenSSH's sftp reads its batch from its input, one command when the
    /// test says so; each test has a target of its own.
    /// <para>
    /// What the client did is seen over the API, not read from its output,
    /// which arrives when its buffer is full or it ends.
    /// </para>
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithSftp))]
    public sealed class OpenSessionTests(String TargetName) : SftpClientFixture(TargetName)
    {

        protected override Boolean TargetPerTest => true;

        #region An open session

        private sealed class Session : IAsyncDisposable
        {

            private readonly Process       process;
            private readonly Task<String>  stdout;
            private readonly Task<String>  stderr;

            public Session(IEnumerable<String> Arguments)
            {

                var start = new ProcessStartInfo(OpenSsh.Sftp) {
                                UseShellExecute         = false,
                                RedirectStandardInput   = true,
                                RedirectStandardOutput  = true,
                                RedirectStandardError   = true
                            };

                foreach (var argument in Arguments)
                    start.ArgumentList.Add(argument);

                process = Process.Start(start)!;
                stdout  = process.StandardOutput.ReadToEndAsync();
                stderr  = process.StandardError. ReadToEndAsync();

            }

            public Boolean HasEnded
                => process.HasExited;

            public async Task Send(String Command)
            {
                await process.StandardInput.WriteAsync(Command + "\n");
                await process.StandardInput.FlushAsync();
            }

            /// <summary>The end of the commands, and what came of them.</summary>
            public async Task<Run> End(TimeSpan Within)
            {

                try { process.StandardInput.Close(); } catch (IOException) { }

                try
                {
                    await process.WaitForExitAsync().WaitAsync(Within);
                }
                catch (TimeoutException)
                {
                    process.Kill(entireProcessTree: true);
                    Assert.Fail($"sftp did not end within {Within}:\n{await stdout}\n{await stderr}");
                }

                var run = new Run("sftp", process.ExitCode, (await stdout).Replace("\r", ""), (await stderr).Replace("\r", ""));
                TestContext.Out.WriteLine(run);
                return run;

            }

            public async ValueTask DisposeAsync()
            {
                if (!process.HasExited)
                {
                    try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                    await process.WaitForExitAsync();
                }
                process.Dispose();
            }

        }

        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(90);

        private Session Open(ScenarioLogin Login, params String[] More)
            => new ([ "-b", "-", .. More, .. TransferArguments(Login), "127.0.0.1" ]);

        private static String Quote(String Text)
            => "\"" + Text.Replace('\\', '/') + "\"";

        /// <summary>
        /// An upload of 8 MiB at 4 Mbit/s - a quarter of a minute -, once some of
        /// it has arrived next to where it belongs.
        /// </summary>
        private async Task<Session> UploadOnItsWay(ScenarioLogin Login, String Folder)
        {

            var disk    = SharedOnDisk(Folder);
            var local   = await LocalFile(Folder + ".bin", RandomNumberGenerator.GetBytes(8 * 1024 * 1024));
            var session = Open(Login, "-l", "4000");

            await session.Send($"put {Quote(local)} /shared/{Folder}/file.bin");

            Assert.That(await Eventually(() => Directory.GetFiles(disk).Any(file => new FileInfo(file).Length > 128 * 1024), Patience), Is.True, "the upload is on its way");

            return session;

        }

        private async Task<String> FolderWithAFile(String Stem)
        {
            var folder = Unique(Stem, "");
            await ApiFolder(Alice, "/shared/" + folder);
            await ApiPut   (Alice, $"/shared/{folder}/file.bin", Scenario.SmallText);
            return folder;
        }

        #endregion


        [Test(Description = "Mimir README, 'SFTP': 'the same FileSystemView, asked anew for every request' - a grant taken away counts at once in an open session: the mount is gone, as if it had never been. The session itself goes on.")]
        public async Task AGrantTakenAway_CountsAtOnce()
        {

            var local = Quote(await LocalFile("grant.txt", Scenario.SmallText));

            await using var session = Open(Alice);

            await session.Send($"put {local} /shared/before.txt");
            Assert.That(await EventuallyThere("/shared/before.txt"), Is.True, "the session is open, and may write");

            await Target.Administration!.Grant("/shared", "*", ScenarioAccess.None);

            await session.Send($"-put {local} /shared/after.txt");
            await session.Send("-ls /shared");
            await session.Send($"put {local} /home/after.txt");

            var run = await session.End(Patience);

            await Target.Administration!.Grant("/shared", "*", ScenarioAccess.Write);

            Assert.That(run.Succeeded, Is.True, run.ToString());
            Assert.That(run.StdErr,    Does.Contain("/shared/after.txt").And.Contain("\"/shared\" not found"), run.ToString());
            Assert.That(await ApiContent(Alice, "/shared/after.txt"), Is.Null);
            Assert.That(await ApiContent(Alice, "/home/after.txt"),   Is.EqualTo(Scenario.SmallText), "the session went on");

        }

        [Test(Description = "The same for a login that may read on, but no longer write: 'Permission denied' at the next command.")]
        public async Task ARightToWriteTakenAway_CountsAtOnce()
        {

            var local = Quote(await LocalFile("write.txt", Scenario.SmallText));

            await using var session = Open(Alice);

            await session.Send($"put {local} /shared/before.txt");
            Assert.That(await EventuallyThere("/shared/before.txt"), Is.True);

            await Target.Administration!.Grant("/shared", "*", ScenarioAccess.Read);

            await session.Send($"-put {local} /shared/after.txt");
            await session.Send($"get /shared/before.txt {Quote(Local("back.txt"))}");

            var run = await session.End(Patience);

            Assert.That(run.Succeeded, Is.True,                           run.ToString());
            Assert.That(run.StdErr,    Does.Contain("Permission denied"), run.ToString());
            Assert.That(await ApiContent(Alice, "/shared/after.txt"),    Is.Null);
            Assert.That(await File.ReadAllBytesAsync(Local("back.txt")), Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "A right to write taken away while an upload is on its way: the file is not replaced when the client closes it, and what was written is thrown away.")]
        public async Task ARightToWriteTakenAway_DuringAnUpload()
        {

            var folder = await FolderWithAFile("sftp-revoked");

            await using var session = await UploadOnItsWay(Alice, folder);

            await Target.Administration!.Grant("/shared", "*", ScenarioAccess.Read);
            Assert.That(session.HasEnded, Is.False, "the upload was still on its way");

            var run = await session.End(Patience);

            Assert.That(run.Succeeded, Is.False, run.ToString());
            Assert.That(await ApiContent(Alice, $"/shared/{folder}/file.bin"), Is.EqualTo(Scenario.SmallText));
            Assert.That(await Eventually(() => Directory.GetFileSystemEntries(SharedOnDisk(folder)).Length == 1, TimeSpan.FromSeconds(30)), Is.True, "nothing is left of it");

        }

        [Test(Description = "Mimir README, 'SSH': 'a removed login ... end the sessions it has open at once' - in the middle of an upload, too: the file stays as it was, and nothing is left of the new one.")]
        public async Task ALoginRemoved_EndsItsSession_AndItsUpload()
        {

            var folder = await FolderWithAFile("sftp-removed");

            await using var session = await UploadOnItsWay(Alice, folder);

            await Target.Administration!.RemoveLogin(Alice.Login);

            var ended = await Eventually(() => session.HasEnded, TimeSpan.FromSeconds(30));
            var run   = await session.End(Patience);

            Assert.That(ended,         Is.True,  "at once: the upload alone would have gone on for a quarter of a minute, and the session until its input ends");
            Assert.That(run.Succeeded, Is.False, run.ToString());
            Assert.That(await ApiContent(Bob, $"/shared/{folder}/file.bin"), Is.EqualTo(Scenario.SmallText));
            Assert.That(await Eventually(() => Directory.GetFileSystemEntries(SharedOnDisk(folder)).Length == 1, TimeSpan.FromSeconds(30)), Is.True, "nothing is left of it");

        }

        [Test(Description = "Mimir README, 'SFTP': what is locked over WebDAV is refused 'at the open, and again at the close, should somebody have locked the file meanwhile'.")]
        public async Task ALockTakenDuringAnUpload_HoldsAtTheClose()
        {

            var folder = await FolderWithAFile("sftp-lock");

            await using var session = await UploadOnItsWay(Alice, folder);

            using (var bob = Api(Bob))
                await bob.Lock($"/shared/{folder}/file.bin");

            Assert.That(session.HasEnded, Is.False, "the upload was still on its way");

            var run = await session.End(Patience);

            Assert.That(run.Succeeded, Is.False,                          run.ToString());
            Assert.That(run.StdErr,    Does.Contain("Permission denied"), run.ToString());
            Assert.That(await ApiContent(Alice, $"/shared/{folder}/file.bin"), Is.EqualTo(Scenario.SmallText));
            Assert.That(await Eventually(() => Directory.GetFileSystemEntries(SharedOnDisk(folder)).Length == 1, TimeSpan.FromSeconds(30)), Is.True, "nothing is left of it");

        }


        private async Task<Boolean> EventuallyThere(String VirtualPath)
        {
            var until = DateTime.UtcNow + Patience;
            while (DateTime.UtcNow < until)
            {
                if (await ApiContent(Alice, VirtualPath) is not null)
                    return true;
                await Task.Delay(200);
            }
            return false;
        }

    }

}
