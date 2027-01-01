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

using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.Sftp.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// A file that is written and not closed yet: the session that writes it has
    /// it at once, everybody else what it was (Mimir README, "SFTP"; FINDINGS
    /// S-4). sshfs needs that, as its CLOSE comes after the program has gone on.
    /// SshfsTests has it from a program's side; here each request is sent by hand,
    /// so that the order is not a matter of chance.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithSftp))]
    public sealed class UnfinishedFileTests(String TargetName) : SftpClientFixture(TargetName)
    {

        private const SftpOpen New = SftpOpen.Write | SftpOpen.Create | SftpOpen.Truncate;

        #region Helpers

        private Task<RawSftp> Connect(ScenarioLogin Login)
            => RawSftp.Connect(Target, Login.Login);

        private static async Task<Byte[]> Opened(RawSftp Session, String Path, SftpOpen How)
        {
            var (status, handle) = await Session.Open(Path, How);
            Assert.That(status, Is.EqualTo(SftpStatus.Ok), $"OPEN {Path} ({How})");
            return handle;
        }

        /// <summary>A handle on a file this much of which is written.</summary>
        private static async Task<Byte[]> Begun(RawSftp Session, String Path, String Text, SftpOpen How = New)
        {
            var handle = await Opened(Session, Path, How);
            Assert.That(await Session.Write(handle, 0, Text), Is.EqualTo(SftpStatus.Ok), $"WRITE {Path}");
            return handle;
        }

        private async Task<String> Folder(String Stem)
        {
            var folder = "/shared/" + Unique(Stem, "");
            await ApiFolder(Alice, folder);
            return folder;
        }

        private async Task<String?> ApiText(String VirtualPath)
            => await ApiContent(Alice, VirtualPath) is Byte[] bytes ? Encoding.UTF8.GetString(bytes) : null;

        /// <summary>Nothing is left on the disk but what the API lists.</summary>
        private async Task NothingElseIsLeft(String Folder, params String[] Names)
        {
            Assert.That(await ApiNames(Alice, Folder), Is.EquivalentTo(Names));
            Assert.That(Directory.GetFileSystemEntries(SharedOnDisk(Path.GetFileName(Folder))).Select(Path.GetFileName), Is.EquivalentTo(Names), "on the disk");
        }

        #endregion


        [Test(Description = "Mimir README, 'SFTP': 'The session that writes a file sees it at once, as far as it is written: stat, listings and another open show it' - and 'until then everybody else reads what it was': another session of the same login, and the API. A file that is there is there for OPEN with EXCL and for MKDIR, too (draft-ietf-secsh-filexfer-02, 6.3).")]
        public async Task AFileBeingWritten_IsThere_ForItsSession_AndForNobodyElse()
        {

            var folder = await Folder("sftp-unfinished");
            await ApiPut(Alice, $"{folder}/old.txt", Encoding.UTF8.GetBytes("as it was"));

            await using var writer  = await Connect(Alice);
            await using var other   = await Connect(Alice);

            var created   = await Begun(writer, $"{folder}/new.txt", "one");
            var replaced  = await Begun(writer, $"{folder}/old.txt", "other");

            Assert.That(await writer.Content($"{folder}/new.txt"),       Is.EqualTo("one"));
            Assert.That(await writer.Content($"{folder}/old.txt"),       Is.EqualTo("other"));
            Assert.That(await writer.Stat   ($"{folder}/new.txt"),       Is.EqualTo((SftpStatus.Ok, (UInt64?) 3)));
            Assert.That(await writer.Stat   ($"{folder}/old.txt"),       Is.EqualTo((SftpStatus.Ok, (UInt64?) 5)));
            Assert.That(await writer.List   (folder),                    Is.EquivalentTo(new Dictionary<String, UInt64?> { ["new.txt"] = 3, ["old.txt"] = 5 }));
            Assert.That((await writer.Open  ($"{folder}/new.txt", SftpOpen.Write | SftpOpen.Create | SftpOpen.Exclusive)).Status, Is.Not.EqualTo(SftpStatus.Ok), "EXCL");
            Assert.That(await writer.MakeDirectory($"{folder}/new.txt"), Is.Not.EqualTo(SftpStatus.Ok), "MKDIR");

            Assert.That((await other.Stat   ($"{folder}/new.txt")).Status, Is.EqualTo(SftpStatus.NoSuchFile));
            Assert.That(await other.Content ($"{folder}/old.txt"),         Is.EqualTo("as it was"));
            Assert.That(await other.List    (folder),                      Is.EquivalentTo(new Dictionary<String, UInt64?> { ["old.txt"] = 9 }));
            Assert.That(await ApiText       ($"{folder}/old.txt"),         Is.EqualTo("as it was"));
            Assert.That(await ApiNames      (Alice, folder),               Is.EqualTo(new[] { "old.txt" }));

            Assert.That(await writer.Close(created),  Is.EqualTo(SftpStatus.Ok));
            Assert.That(await writer.Close(replaced), Is.EqualTo(SftpStatus.Ok));

            Assert.That(await other.Content($"{folder}/new.txt"), Is.EqualTo("one"));
            Assert.That(await ApiText      ($"{folder}/old.txt"), Is.EqualTo("other"));
            await NothingElseIsLeft(folder, "new.txt", "old.txt");

        }

        [TestCase(true,  TestName = "{m}(the first closes first)")]
        [TestCase(false, TestName = "{m}(the second closes first)")]
        [Description("Mimir README, 'SFTP': 'all handles opened since share it. Each close makes the file what is written by then.' As sshfs sends 'printf one > t; printf two >> t' when its CLOSE is overtaken; neither's writes are lost.")]
        public async Task TwoHandles_WriteOneFile(Boolean FirstClosesFirst)
        {

            var folder = await Folder("sftp-two");
            var file   = $"{folder}/log.txt";

            await using var session = await Connect(Alice);

            var first   = await Begun (session, file, "one\n");
            var second  = await Opened(session, file, SftpOpen.Write | SftpOpen.Create | SftpOpen.Append);

            if (FirstClosesFirst)
            {
                Assert.That(await session.Close(first), Is.EqualTo(SftpStatus.Ok));
                Assert.That(await ApiText(file),        Is.EqualTo("one\n"), "what is written by then");
            }

            Assert.That(await session.Write(second, 0, "two\n"), Is.EqualTo(SftpStatus.Ok));
            Assert.That(await session.Content(file),             Is.EqualTo("one\ntwo\n"));
            Assert.That(await session.Close(second),             Is.EqualTo(SftpStatus.Ok));
            Assert.That(await ApiText(file),                     Is.EqualTo("one\ntwo\n"));

            if (!FirstClosesFirst)
                Assert.That(await session.Close(first), Is.EqualTo(SftpStatus.Ok));

            Assert.That(await ApiText(file), Is.EqualTo("one\ntwo\n"), "when both are closed");
            await NothingElseIsLeft(folder, "log.txt");

        }

        [Test(Description = "Mimir README, 'SFTP': 'It can be renamed ... before it is closed, and a close that comes late brings nothing back; a rename makes it the file under its new name' - a file that was not there before, and one over another, as an editor saves.")]
        public async Task RenamedBeforeItsClose_IsThereUnderItsNewNameOnly()
        {

            var folder = await Folder("sftp-renamed");
            await ApiPut(Alice, $"{folder}/text.txt", Encoding.UTF8.GetBytes("as it was"));

            await using var session = await Connect(Alice);

            var plain  = await Begun(session, $"{folder}/a", "one");
            Assert.That(await session.Rename($"{folder}/a", $"{folder}/b"), Is.EqualTo(SftpStatus.Ok));
            Assert.That(await ApiText($"{folder}/b"),                       Is.EqualTo("one"), "before the CLOSE");

            var saved  = await Begun(session, $"{folder}/text.tmp", "saved");
            Assert.That(await session.PosixRename($"{folder}/text.tmp", $"{folder}/text.txt"), Is.EqualTo(SftpStatus.Ok));

            await session.Close(plain);
            await session.Close(saved);

            Assert.That(await ApiText($"{folder}/b"),        Is.EqualTo("one"));
            Assert.That(await ApiText($"{folder}/text.txt"), Is.EqualTo("saved"));
            await NothingElseIsLeft(folder, "b", "text.txt");

        }

        [Test(Description = "Mimir README, 'SFTP': 'It can be ... removed before it is closed, and a close that comes late brings nothing back' - a file that was not there before, and one that was.")]
        public async Task RemovedBeforeItsClose_StaysRemoved()
        {

            var folder = await Folder("sftp-removed");
            await ApiPut(Alice, $"{folder}/old.txt", Encoding.UTF8.GetBytes("as it was"));

            await using var session = await Connect(Alice);

            var created   = await Begun(session, $"{folder}/new.txt", "one");
            var replaced  = await Begun(session, $"{folder}/old.txt", "other");

            Assert.That(await session.Remove($"{folder}/new.txt"),        Is.EqualTo(SftpStatus.Ok));
            Assert.That(await session.Remove($"{folder}/old.txt"),        Is.EqualTo(SftpStatus.Ok));
            Assert.That((await session.Stat($"{folder}/old.txt")).Status, Is.EqualTo(SftpStatus.NoSuchFile));
            Assert.That(await ApiNames(Alice, folder),                    Is.Empty);

            await session.Close(created);
            await session.Close(replaced);

            await NothingElseIsLeft(folder);

        }

        [Test(Description = "Mimir README, 'SFTP': 'a session that ends with a file still open ... throws it away, and the file stays as it was' - also where the session has seen it already.")]
        public async Task LeftOpen_IsThrownAway_ThoughItsSessionHasSeenIt()
        {

            var folder = await Folder("sftp-left");
            await ApiPut(Alice, $"{folder}/old.txt", Encoding.UTF8.GetBytes("as it was"));

            await using (var session = await Connect(Alice))
            {
                await Begun(session, $"{folder}/new.txt", "one");
                await Begun(session, $"{folder}/old.txt", "other");
                Assert.That(await session.Content($"{folder}/old.txt"), Is.EqualTo("other"));
            }

            Assert.That(await Eventually(() => Directory.GetFileSystemEntries(SharedOnDisk(Path.GetFileName(folder))).Length == 1, TimeSpan.FromSeconds(30)), Is.True, "nothing is left of them");
            Assert.That(await ApiText($"{folder}/old.txt"), Is.EqualTo("as it was"));
            await NothingElseIsLeft(folder, "old.txt");

        }

    }

}
