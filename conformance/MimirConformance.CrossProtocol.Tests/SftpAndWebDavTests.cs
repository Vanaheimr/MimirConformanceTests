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

using System.Globalization;
using System.Net;
using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.CrossProtocol.Tests
{

    /// <summary>
    /// L3 of PLAN §4.4 between SFTP and WebDAV: the same bytes, sizes, times,
    /// names and rights, one error each way (PLAN §4.5), and WebDAV's locks,
    /// which hold over SFTP (Mimir README, "SFTP"). SFTP request by request, as
    /// a client would hide what the server answered.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithSftp))]
    public sealed class SftpAndWebDavTests(String TargetName) : CrossProtocolTestBase(TargetName)
    {

        protected override Boolean WithSsh => true;

        private Task<RawSftp> Sftp(ScenarioLogin Login)
            => RawSftp.Connect((IMimirSshTarget) Target, Login.Login);

        private static readonly Byte[] Changed = Encoding.UTF8.GetBytes("Changed since.\n");

        /// <summary>An SFTP time is in whole seconds, and an HTTP date as well.</summary>
        private static readonly DateTimeOffset Then = new (2019, 7, 4, 12, 34, 56, TimeSpan.Zero);


        #region Content, sizes, times

        [Test(Description = "PLAN §4.4: written over SFTP, read over WebDAV - the same bytes, size and time of change, and the ETag the API gives, too.")]
        public async Task WrittenOverSftp_IsReadOverWebDav_AsItWasWritten()
        {

            await using var sftp = await Sftp(Alice);
            using var       http = Target.Basic(Alice);
            var path = "/shared/" + Unique("sftp", ".bin");

            Assert.That(await sftp.Put(path, Scenario.Numbers), Is.EqualTo(SftpStatus.Ok));

            var file  = await DavFile(http, path);
            var found = await DavProperties(http, path);
            var api   = await ApiFile(http, path);
            var stat  = await sftp.Attributes(path);

            Assert.That(file.Content,        Is.EqualTo(Scenario.Numbers));
            Assert.That(found.Length,        Is.EqualTo(Scenario.Numbers.Length));
            Assert.That(stat.Size,           Is.EqualTo((UInt64) Scenario.Numbers.Length));
            Assert.That(found.LastModified,  Is.EqualTo(stat.Modified));
            Assert.That(file.LastModified,   Is.EqualTo(stat.Modified));
            Assert.That(found.ETag,          Is.EqualTo(file.ETag));
            Assert.That(api.ETag,            Is.EqualTo(file.ETag));

        }

        [Test(Description = "PLAN §4.4: written over WebDAV, read over SFTP - the same bytes, size and time of change.")]
        public async Task WrittenOverWebDav_IsReadOverSftp_AsItWasWritten()
        {

            await using var sftp = await Sftp(Alice);
            using var       http = Target.Basic(Alice);
            var path = "/shared/" + Unique("dav", ".bin");

            await DavPutOk(http, path, Scenario.Numbers);

            var (status, content) = await sftp.Get(path);
            var stat              = await sftp.Attributes(path);

            Assert.That(status,        Is.EqualTo(SftpStatus.Ok));
            Assert.That(content,       Is.EqualTo(Scenario.Numbers));
            Assert.That(stat.Size,     Is.EqualTo((UInt64) Scenario.Numbers.Length));
            Assert.That(stat.Modified, Is.EqualTo((await DavProperties(http, path)).LastModified));

        }

        [Test(Description = "PLAN §4.4 and RFC 9110 §13.1.1: the ETag changes with a write over SFTP, and only then - a WebDAV PUT with If-Match of the one before is 412, and what was written over SFTP stays.")]
        public async Task AWriteOverSftp_ChangesTheETag_AndIfMatchFails()
        {

            await using var sftp = await Sftp(Alice);
            using var       http = Target.Basic(Alice);
            var path = "/shared/" + Unique("etag");

            await DavPutOk(http, path, Scenario.SmallText);
            var before = (await DavFile(http, path)).ETag;

            await sftp.Get(path);
            await sftp.Attributes(path);
            Assert.That((await DavFile(http, path)).ETag, Is.EqualTo(before), "read over SFTP");

            Assert.That(await sftp.Put(path, Changed), Is.EqualTo(SftpStatus.Ok));
            Assert.That((await DavFile(http, path)).ETag, Is.Not.EqualTo(before), "written over SFTP");

            var put = await http.Dav("PUT", MimirDav.Route(path), "mine", ("If-Match", before));
            Assert.That(put.Code, Is.EqualTo(412), put.ToString());
            Assert.That((await DavFile(http, path)).Content, Is.EqualTo(Changed));

        }

        [Test(Description = "Mimir README: SFTP's SETSTAT sets the time of the last change, and so do X-OC-Mtime and Win32LastModifiedTime over WebDAV - each protocol shows the other's.")]
        public async Task ATimeOfChange_SetOnEitherSide_IsShownOnTheOther()
        {

            await using var sftp = await Sftp(Alice);
            using var       http = Target.Basic(Alice);

            var path = "/shared/" + Unique("time");
            await DavPutOk(http, path, Scenario.SmallText);

            Assert.That(await sftp.SetModified(path, Then),                  Is.EqualTo(SftpStatus.Ok));
            Assert.That((await DavProperties(http, path)).LastModified,      Is.EqualTo(Then), "set over SFTP");
            Assert.That((await DavFile(http, path)).Content,                 Is.EqualTo(Scenario.SmallText));

            var later = Then.AddYears(2);
            var patch = await http.PropPatch(path, new XElement(MimirDav.Microsoft + "Win32LastModifiedTime", later.ToString("r", CultureInfo.InvariantCulture)));
            Assert.That(patch.Code, Is.EqualTo(207), patch.ToString());
            Assert.That((await sftp.Attributes(path)).Modified, Is.EqualTo(later), "set with Win32LastModifiedTime");

            var put = await http.Dav("PUT", MimirDav.Route(path), "x", ("X-OC-Mtime", Then.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)));
            Assert.That(put.Code, Is.InRange(200, 204), put.ToString());
            Assert.That((await sftp.Attributes(path)).Modified, Is.EqualTo(Then), "set with X-OC-Mtime");

        }

        #endregion

        #region Names, folders, moving

        [TestCase("ärger",          TestName = "{m}(umlaut, NFC)")]
        [TestCase("with space",     TestName = "{m}(space)")]
        [TestCase("plus+and&amp#",  TestName = "{m}(plus, ampersand, number sign)")]
        [TestCase("copy%20of",      TestName = "{m}(%20 as it stands)")]
        [TestCase("日本語",          TestName = "{m}(CJK)")]
        [TestCase("emoji-🦊",       TestName = "{m}(outside the BMP)")]
        [Description("PLAN §4.4: a name arrives as it was sent - percent-encoded over WebDAV, as it stands over SFTP, each way.")]
        public async Task Names_ArriveAsTheyWereSent(String Stem)
        {

            await using var sftp = await Sftp(Alice);
            using var       http = Target.Basic(Alice);
            var folder = "/shared/" + Unique("names", "");

            Assert.That(await sftp.MakeDirectory(folder),                                  Is.EqualTo(SftpStatus.Ok));
            Assert.That(await sftp.Put($"{folder}/{Stem}-sftp.txt", Scenario.SmallText),   Is.EqualTo(SftpStatus.Ok));
            await DavPutOk(http, $"{folder}/{Stem}-dav.txt", Changed);

            Assert.That((await sftp.List(folder)).Keys,                          Is.EquivalentTo(new[] { $"{Stem}-sftp.txt", $"{Stem}-dav.txt" }));
            Assert.That(await http.Names(folder),                                Is.EquivalentTo(new[] { $"{Stem}-sftp.txt", $"{Stem}-dav.txt" }));
            Assert.That((await DavFile(http, $"{folder}/{Stem}-sftp.txt")).Content, Is.EqualTo(Scenario.SmallText));
            Assert.That((await sftp.Get($"{folder}/{Stem}-dav.txt")).Content,       Is.EqualTo(Changed));

        }

        [Test(Description = "PLAN §4.4: made, moved and removed over one protocol - there, at its new place and gone for the other, a file's content and time of change along with it.")]
        public async Task MadeMovedAndRemoved_OnEitherSide()
        {

            await using var sftp = await Sftp(Alice);
            using var       http = Target.Basic(Alice);
            var folder = "/shared/" + Unique("folder", "");

            // Made over WebDAV, filled over SFTP.
            Assert.That((await http.Dav("MKCOL", MimirDav.Route(folder, Collection: true))).Code, Is.EqualTo(201));
            Assert.That(await sftp.Put(folder + "/a.txt", Scenario.SmallText), Is.EqualTo(SftpStatus.Ok));
            Assert.That(await sftp.SetModified(folder + "/a.txt", Then),       Is.EqualTo(SftpStatus.Ok));

            // Moved over SFTP, then over WebDAV.
            Assert.That(await sftp.Rename(folder + "/a.txt", folder + "/b.txt"), Is.EqualTo(SftpStatus.Ok));
            Assert.That(await DavStatus(http, folder + "/a.txt"),                Is.EqualTo(404));
            Assert.That((await DavProperties(http, folder + "/b.txt")).LastModified, Is.EqualTo(Then));

            var move = await http.Dav("MOVE", MimirDav.Route(folder + "/b.txt"), null, ("Destination", Target.Url(folder + "/c.txt")));
            Assert.That(move.Code, Is.EqualTo(201), move.ToString());
            Assert.That((await sftp.Attributes(folder + "/b.txt")).Status,   Is.EqualTo(SftpStatus.NoSuchFile));
            Assert.That((await sftp.Attributes(folder + "/c.txt")).Modified, Is.EqualTo(Then));
            Assert.That((await sftp.Get(folder + "/c.txt")).Content,         Is.EqualTo(Scenario.SmallText));

            // Removed: the file over WebDAV, the folder over SFTP.
            Assert.That((await http.Dav("DELETE", MimirDav.Route(folder + "/c.txt"))).Code, Is.EqualTo(204));
            Assert.That(await sftp.List(folder),                                            Is.Empty);
            Assert.That(await sftp.RemoveDirectory(folder),                                 Is.EqualTo(SftpStatus.Ok));
            Assert.That(await DavStatus(http, folder, Collection: true),                    Is.EqualTo(404));

        }

        #endregion

        #region Who sees and may do what

        [Test(Description = "Mimir README, 'SFTP': 'What a login sees and may do is what it may over HTTP and WebDAV' - for every login and every mount: the same names, and a file's mode is 0644 exactly where a PUT over WebDAV is taken.")]
        public async Task EveryLogin_SeesAndMayDoTheSame()
        {

            foreach (var login in new[] { Alice, Bob, Carol })
            {

                await using var sftp = await Sftp(login);
                using var       http = Target.Basic(login);

                Assert.That((await sftp.List("/")).Keys, Is.EquivalentTo(Scenario.Standard.VisibleRoot(login)), $"{login.Login} in /");

                foreach (var mount in Scenario.Standard.Mounts.Where(mount => !mount.Missing))
                {

                    var file = Scenario.Standard.Files.First(file => file.Path.StartsWith(mount.Path + "/", StringComparison.Ordinal)).Path;
                    var what = $"{login.Login} and {file}";
                    var stat = await sftp.Attributes(file);

                    if (!Scenario.MayRead(login, mount))
                    {
                        Assert.That(stat.Status,                 Is.EqualTo(SftpStatus.NoSuchFile), what);
                        Assert.That(await DavStatus(http, file), Is.EqualTo(404),                   what);
                        continue;
                    }

                    var mine  = $"{mount.Path}/{Unique("may")}";
                    var write = await http.DavPut(mine, Scenario.SmallText);
                    var may   = Scenario.MayWrite(login, mount);

                    Assert.That(await http.Names(mount.Path),         Is.EquivalentTo((await sftp.List(mount.Path)).Keys),           what);
                    Assert.That(stat.Mode & 0x1FF,                    Is.EqualTo(Convert.ToUInt32(may ? "644" : "444", 8)),         what);
                    Assert.That(write,                                Is.EqualTo(may ? HttpStatusCode.Created : HttpStatusCode.Forbidden), what);
                    Assert.That(await sftp.Put(mine, Changed),        Is.EqualTo(may ? SftpStatus.Ok : SftpStatus.PermissionDenied), what);

                }

            }

        }

        #endregion

        #region Locks

        [TestCase("write",        TestName = "{m}(written)")]
        [TestCase("size",         TestName = "{m}(cut short)")]
        [TestCase("time",         TestName = "{m}(its time set)")]
        [TestCase("rename",       TestName = "{m}(renamed)")]
        [TestCase("rename onto",  TestName = "{m}(another renamed onto it)")]
        [TestCase("remove",       TestName = "{m}(removed)")]
        [Description("Mimir README, 'SFTP': 'SFTP has no lock tokens to give along, so what is locked over WebDAV is Permission denied here' - for the login that took the lock as for any other. It can be read; unlocked, it is done.")]
        public async Task WhatIsLockedOverWebDav_IsNot(String Done)
        {

            await using var sftp = await Sftp(Alice);
            using var       http = Target.Basic(Alice);

            var path  = "/shared/" + Unique("locked");
            var other = "/shared/" + Unique("other");
            await DavPutOk(http, path,  Scenario.SmallText);
            await DavPutOk(http, other, Changed);

            Task<SftpStatus> Do() => Done switch {
                "write"        => sftp.Put(path, Changed),
                "size"         => sftp.SetSize(path, 3),
                "time"         => sftp.SetModified(path, Then),
                "rename"       => sftp.Rename(path, path + ".new"),
                "rename onto"  => sftp.PosixRename(other, path),
                "remove"       => sftp.Remove(path),
                _              => throw new ArgumentException(Done)
            };

            var modified = (await DavProperties(http, path)).LastModified;
            var token    = await http.Lock(path);

            Assert.That(await Do(),                                     Is.EqualTo(SftpStatus.PermissionDenied), "while it is locked");
            Assert.That((await sftp.Get(path)).Content,                 Is.EqualTo(Scenario.SmallText),          "it can be read, and is as it was");
            Assert.That((await sftp.Attributes(path)).Modified,         Is.EqualTo(modified));
            Assert.That((await sftp.Attributes(other)).Status,          Is.EqualTo(SftpStatus.Ok));

            Assert.That(await http.Unlock(path, token),                 Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(await Do(),                                     Is.EqualTo(SftpStatus.Ok), "unlocked");

        }

        [Test(Description = "Mimir README, 'Locks': 'Depth 0 on a directory keeps what is in it: nothing added to it, nothing taken from it without the token. A file in it may change.' - over SFTP as well, and for another login.")]
        public async Task AFolderLockedToDepth0_KeepsItsNames_OverSftp()
        {

            await using var sftp = await Sftp(Bob);
            using var       http = Target.Basic(Alice);

            var folder = "/shared/" + Unique("folder", "");
            Assert.That(await sftp.MakeDirectory(folder),                        Is.EqualTo(SftpStatus.Ok));
            Assert.That(await sftp.Put(folder + "/in.txt", Scenario.SmallText),  Is.EqualTo(SftpStatus.Ok));

            var token = await http.Lock(folder, Collection: true, Depth: "0");

            using (Assert.EnterMultipleScope())
            {
                Assert.That(await sftp.Put(folder + "/new.txt", Changed),               Is.EqualTo(SftpStatus.PermissionDenied), "a new file");
                Assert.That(await sftp.MakeDirectory(folder + "/sub"),                  Is.EqualTo(SftpStatus.PermissionDenied), "a new folder");
                Assert.That(await sftp.Rename(folder + "/in.txt", folder + "/out.txt"), Is.EqualTo(SftpStatus.PermissionDenied), "renamed");
                Assert.That(await sftp.Remove(folder + "/in.txt"),                      Is.EqualTo(SftpStatus.PermissionDenied), "removed");
                Assert.That(await sftp.Put(folder + "/in.txt", Changed),                Is.EqualTo(SftpStatus.Ok),               "changed");
            }

            Assert.That((await sftp.List(folder)).Keys,                         Is.EquivalentTo(new[] { "in.txt" }));
            Assert.That(await http.Unlock(folder, token, Collection: true),     Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(await sftp.Put(folder + "/new.txt", Changed),           Is.EqualTo(SftpStatus.Ok), "unlocked");

        }

        [Test(Description = "RFC 4918 §7.4 and Mimir README, 'SFTP': a lock of Depth infinity holds for all that is below; and a folder is not moved away over SFTP from above a file somebody has locked (RFC 4918 §9.9: a MOVE is a COPY and a DELETE, which the lock forbids).")]
        public async Task ALockBelow_AndALockAbove_HoldOverSftp()
        {

            await using var sftp = await Sftp(Bob);
            using var       http = Target.Basic(Alice);

            var folder = "/shared/" + Unique("folder", "");
            Assert.That(await sftp.MakeDirectory(folder),                             Is.EqualTo(SftpStatus.Ok));
            Assert.That(await sftp.MakeDirectory(folder + "/sub"),                    Is.EqualTo(SftpStatus.Ok));
            Assert.That(await sftp.Put(folder + "/sub/in.txt", Scenario.SmallText),   Is.EqualTo(SftpStatus.Ok));

            var above = await http.Lock(folder, Collection: true, Depth: "infinity");

            Assert.That(await sftp.Put(folder + "/sub/in.txt", Changed),              Is.EqualTo(SftpStatus.PermissionDenied), "a file two below the lock");
            Assert.That(await http.Unlock(folder, above, Collection: true),           Is.EqualTo(HttpStatusCode.NoContent));

            var below = await http.Lock(folder + "/sub/in.txt");

            Assert.That(await sftp.Rename(folder, folder + "-moved"),                 Is.EqualTo(SftpStatus.PermissionDenied), "the folder above a locked file");
            Assert.That((await sftp.Get(folder + "/sub/in.txt")).Content,             Is.EqualTo(Scenario.SmallText));
            Assert.That(await http.Unlock(folder + "/sub/in.txt", below),             Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(await sftp.Rename(folder, folder + "-moved"),                 Is.EqualTo(SftpStatus.Ok), "unlocked");

        }

        #endregion

        #region At the same time

        [Test(Description = "Mimir README, 'SFTP': a file being written 'becomes the file when the client closes it, all of it at once. Until then everybody else reads what it was' - over WebDAV: PROPFIND shows neither its name nor another one, a PUT meanwhile is taken, and the CLOSE that comes after it makes the file what was written over SFTP.")]
        public async Task AnUploadOverSftp_IsNotSeenOverWebDav_UntilItIsClosed()
        {

            await using var sftp = await Sftp(Alice);
            using var       http = Target.Basic(Alice);

            var folder = "/shared/" + Unique("upload", "");
            var path   = folder + "/file.txt";
            Assert.That(await sftp.MakeDirectory(folder), Is.EqualTo(SftpStatus.Ok));

            var (status, handle) = await sftp.Open(path, SftpOpen.Write | SftpOpen.Create | SftpOpen.Truncate);
            Assert.That(status,                                    Is.EqualTo(SftpStatus.Ok));
            Assert.That(await sftp.Write(handle, 0, "over SFTP"),  Is.EqualTo(SftpStatus.Ok));

            Assert.That(await DavStatus(http, path), Is.EqualTo(404), "not closed yet");

            var listing = await http.PropFind(folder, Collection: true, Depth: "1");
            Assert.That(listing.Xml.Descendants(MimirDav.DAV + "response").Count(), Is.EqualTo(1), $"the folder and nothing in it: {listing}");

            await DavPutOk(http, path, Changed);
            Assert.That((await DavFile(http, path)).Content, Is.EqualTo(Changed), "a PUT meanwhile");

            Assert.That(await sftp.Close(handle),            Is.EqualTo(SftpStatus.Ok));
            Assert.That((await DavFile(http, path)).Content, Is.EqualTo(Encoding.UTF8.GetBytes("over SFTP")), "closed");

        }

        #endregion

        #region One error, three answers

        [Test(Description = "PLAN §4.5, the column for SFTP beside WebDAV's: NO_SUCH_FILE for what is not there and for a mount the login may not see, PERMISSION_DENIED for what it may not do, FAILURE for the rest - and nothing is changed.")]
        public async Task OneError_OverSftpAndWebDav()
        {

            await using var sftp  = await Sftp(Alice);
            await using var carol = await Sftp(Carol);
            using var       http  = Target.Basic(Alice);
            using var       other = Target.Basic(Carol);

            var name = Unique("row");
            await DavPutOk(http, "/shared/" + name, Scenario.SmallText);

            using (Assert.EnterMultipleScope())
            {

                Assert.That((await sftp.Get("/shared/nothing-here.txt")).Status,       Is.EqualTo(SftpStatus.NoSuchFile),        "not there");
                Assert.That(await DavStatus(http, "/shared/nothing-here.txt"),         Is.EqualTo(404),                          "not there");

                Assert.That((await carol.Get("/teams/sales/q4.txt")).Status,           Is.EqualTo(SftpStatus.NoSuchFile),        "a mount carol may not see");
                Assert.That(await DavStatus(other, "/teams/sales/q4.txt"),             Is.EqualTo(404),                          "a mount carol may not see");

                Assert.That(await sftp.Put("/readonly/" + name, Changed),              Is.EqualTo(SftpStatus.PermissionDenied),  "a write into /readonly");
                Assert.That(await http.DavPut("/readonly/" + name, Changed),           Is.EqualTo(HttpStatusCode.Forbidden),     "a write into /readonly");

                Assert.That(await sftp.RemoveDirectory("/shared"),                     Is.EqualTo(SftpStatus.PermissionDenied),  "a mount removed");
                Assert.That((await http.Dav("DELETE", MimirDav.Route("/shared", Collection: true))).Code, Is.EqualTo(403),      "a mount removed");

                Assert.That(await sftp.MakeDirectory("/shared/folder"),                Is.EqualTo(SftpStatus.Failure),           "there already");
                Assert.That((await http.Dav("MKCOL", MimirDav.Route("/shared/folder", Collection: true))).Code, Is.EqualTo(405), "there already");

                Assert.That(await sftp.Put("/shared/no-parent/" + name, Changed),      Is.EqualTo(SftpStatus.Failure),           "its parent missing");
                Assert.That(await http.DavPut("/shared/no-parent/" + name, Changed),   Is.EqualTo(HttpStatusCode.Conflict),      "its parent missing");

                Assert.That(await sftp.RemoveDirectory("/shared/folder"),              Is.EqualTo(SftpStatus.Failure),           "a folder with something in it");

                Assert.That(await sftp.Rename("/shared/" + name, "/home/" + name),     Is.EqualTo(SftpStatus.Failure),           "into another mount");
                Assert.That((await http.Dav("MOVE", MimirDav.Route("/shared/" + name), null, ("Destination", Target.Url("/home/" + name)))).Code, Is.EqualTo(502), "into another mount");

            }

            Assert.That((await sftp.Get("/shared/" + name)).Content, Is.EqualTo(Scenario.SmallText));

        }

        #endregion

    }

}
