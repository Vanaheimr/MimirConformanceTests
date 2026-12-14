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

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.WebDav.Tests
{

    /// <summary>
    /// The time of change over WebDAV, which no RFC lets a client set (PLAN §7,
    /// open decision 3) - Mimir README, "WebDAV": "PROPPATCH sets the time of
    /// change through Windows' Win32LastModifiedTime, takes Windows' other
    /// Win32... properties and forgets them - Windows takes a refusal for a
    /// failed upload - and refuses everything else; all of it, or none." And:
    /// "X-OC-Mtime, as ownCloud's and Nextcloud's clients send it, sets the
    /// time of change."
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithWebDav))]
    public sealed class ModificationTimeTests(String TargetName) : WebDavTestBase(TargetName)
    {

        private static readonly XNamespace     MS    = MimirDav.Microsoft;
        private static readonly DateTimeOffset Then  = new (2001, 2, 3, 4, 5, 6, TimeSpan.Zero);

        private static XElement Win32(String Name, String Value)
            => new (MS + Name, Value);

        private static String Rfc1123(DateTimeOffset Time)
            => Time.ToString("r", CultureInfo.InvariantCulture);

        private static Task<DavAnswer> PutWithMtime(HttpClient Client, String VirtualPath, String Mtime)
            => Client.Dav("PUT", MimirDav.Route(VirtualPath), "with a time of its own\n", ("X-OC-Mtime", Mtime));


        #region Win32LastModifiedTime

        [Test(Description = "Mimir README: PROPPATCH of Win32LastModifiedTime (RFC 1123, as Windows sends it) sets the time of change - 207 with 200 for it, and DAV:getlastmodified is that time.")]
        public async Task Win32LastModifiedTime_SetsTheTimeOfChange()
        {

            using var alice = Target.Basic(Alice);

            var file   = "/shared/" + Unique("win32-time");
            await Seed(alice, file);

            var answer = await alice.PropPatch(file, Win32("Win32LastModifiedTime", Rfc1123(Then)));

            Assert.That(answer.Code, Is.EqualTo(207), answer.ToString());
            Assert.That(answer.PropertyStatus(MimirDav.Href(file))[MS + "Win32LastModifiedTime"], Is.EqualTo(200), answer.ToString());
            Assert.That(await LastModifiedOf(alice, file), Is.EqualTo(Then));

        }

        [Test(Description = "Mimir README: a directory's time of change is set as a file's.")]
        public async Task Win32LastModifiedTime_OfADirectory()
        {

            using var alice = Target.Basic(Alice);

            var folder = "/shared/" + Unique("win32-folder", "");
            await Collection(alice, folder);

            var answer = await alice.Dav("PROPPATCH", MimirDav.Route(folder, true),
                                         new XDocument(new XElement(MimirDav.DAV + "propertyupdate",
                                                           new XElement(MimirDav.DAV + "set",
                                                               new XElement(MimirDav.DAV + "prop",
                                                                   Win32("Win32LastModifiedTime", Rfc1123(Then)))))).ToString());

            Assert.That(answer.Code, Is.EqualTo(207), answer.ToString());
            Assert.That(await LastModifiedOf(alice, folder, Collection: true), Is.EqualTo(Then));

        }

        [Test(Description = "Mimir README: Windows' other Win32 properties, which it sets after every upload, are taken (200) and forgotten - PROPFIND does not find them (404).")]
        public async Task OtherWin32Properties_AreTakenAndForgotten()
        {

            using var alice = Target.Basic(Alice);

            var file = "/shared/" + Unique("win32-others");
            await Seed(alice, file);

            var answer = await alice.PropPatch(file,
                                               Win32("Win32CreationTime",   Rfc1123(Then)),
                                               Win32("Win32LastAccessTime", Rfc1123(Then)),
                                               Win32("Win32FileAttributes", "00000020"));

            Assert.That(answer.Code, Is.EqualTo(207), answer.ToString());

            var status = answer.PropertyStatus(MimirDav.Href(file));
            Assert.That(status.Values, Is.All.EqualTo(200), answer.ToString());
            Assert.That(status, Has.Count.EqualTo(3));

            var found = await alice.PropFind(file, false, "0", MS + "Win32CreationTime", MS + "Win32FileAttributes");
            Assert.That(found.PropertyStatus(MimirDav.Href(file)).Values, Is.All.EqualTo(404), "not kept: " + found);

        }

        [Test(Description = "RFC 4918 §9.2: all of it or none - a Win32LastModifiedTime together with a dead property: the dead one 403, Win32LastModifiedTime 424 Failed Dependency, and the time of change is as it was.")]
        public async Task WithADeadProperty_NothingIsSet()
        {

            using var alice = Target.Basic(Alice);

            var file   = "/shared/" + Unique("win32-and-dead");
            await Seed(alice, file);
            var before = await LastModifiedOf(alice, file);

            XNamespace other = "urn:example:dead";

            var answer = await alice.PropPatch(file, Win32("Win32LastModifiedTime", Rfc1123(Then)), new XElement(other + "colour", "blue"));

            Assert.That(answer.Code, Is.EqualTo(207), answer.ToString());

            var status = answer.PropertyStatus(MimirDav.Href(file));
            Assert.That(status[other + "colour"],                Is.EqualTo(403), answer.ToString());
            Assert.That(status[MS + "Win32LastModifiedTime"],     Is.EqualTo(424), answer.ToString());
            Assert.That(await LastModifiedOf(alice, file),        Is.EqualTo(before), "the time of change is as it was");

        }

        [Test(Description = "Mimir: a Win32LastModifiedTime that is no RFC 1123 date is a conflict (409) for that property, and sets nothing.")]
        public async Task AWin32LastModifiedTime_ThatIsNoDate_Is409()
        {

            using var alice = Target.Basic(Alice);

            var file   = "/shared/" + Unique("win32-garbage");
            await Seed(alice, file);
            var before = await LastModifiedOf(alice, file);

            var answer = await alice.PropPatch(file, Win32("Win32LastModifiedTime", "yesterday, more or less"));

            Assert.That(answer.Code, Is.EqualTo(207), answer.ToString());
            Assert.That(answer.PropertyStatus(MimirDav.Href(file))[MS + "Win32LastModifiedTime"], Is.EqualTo(409), answer.ToString());
            Assert.That(await LastModifiedOf(alice, file), Is.EqualTo(before));

        }

        [Test(Description = "RFC 4918 §15.7: DAV:getlastmodified is protected - setting it is 403, as Mimir README has it: 'refuses everything else'.")]
        public async Task GetLastModified_IsProtected()
        {

            using var alice = Target.Basic(Alice);

            var file   = "/shared/" + Unique("getlastmodified");
            await Seed(alice, file);
            var before = await LastModifiedOf(alice, file);

            var answer = await alice.PropPatch(file, new XElement(MimirDav.DAV + "getlastmodified", Rfc1123(Then)));

            Assert.That(answer.Code, Is.EqualTo(207), answer.ToString());
            Assert.That(answer.PropertyStatus(MimirDav.Href(file))[MimirDav.DAV + "getlastmodified"], Is.EqualTo(403), answer.ToString());
            Assert.That(await LastModifiedOf(alice, file), Is.EqualTo(before));

        }

        [Test(Description = "Mimir README: where the login may not write, PROPPATCH is refused for every property (403) - Win32LastModifiedTime too.")]
        public async Task InAMountTheLoginMayOnlyRead_EverythingIs403()
        {

            using var alice = Target.Basic(Alice);

            var before = await LastModifiedOf(alice, "/readonly/readme.txt");

            var answer = await alice.PropPatch("/readonly/readme.txt", Win32("Win32LastModifiedTime", Rfc1123(Then)), Win32("Win32FileAttributes", "00000020"));

            Assert.That(answer.Code, Is.EqualTo(207), answer.ToString());
            Assert.That(answer.PropertyStatus("/dav/readonly/readme.txt").Values, Is.All.EqualTo(403), answer.ToString());
            Assert.That(await LastModifiedOf(alice, "/readonly/readme.txt"), Is.EqualTo(before));

        }

        #endregion

        #region X-OC-Mtime

        [Test(Description = "Mimir README: X-OC-Mtime on a PUT - seconds since 1970, as ownCloud's and Nextcloud's clients send it - sets the time of change, and the answer says 'X-OC-MTime: accepted'.")]
        public async Task XOCMtime_SetsTheTimeOfChange()
        {

            using var alice = Target.Basic(Alice);

            var file   = "/shared/" + Unique("oc-mtime");
            var answer = await PutWithMtime(alice, file, Then.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));

            Assert.That(answer.Code, Is.EqualTo(201), answer.ToString());
            Assert.That(answer.Header("X-OC-MTime"), Is.EqualTo("accepted"));
            Assert.That(await LastModifiedOf(alice, file), Is.EqualTo(Then));

        }

        [Test(Description = "Mimir README: X-OC-Mtime on a PUT over a file sets its time of change as on a new one (204).")]
        public async Task XOCMtime_OverAFile()
        {

            using var alice = Target.Basic(Alice);

            var file   = "/shared/" + Unique("oc-mtime-over");
            await Seed(alice, file);

            var answer = await PutWithMtime(alice, file, Then.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));

            Assert.That(answer.Code, Is.EqualTo(204), answer.ToString());
            Assert.That(answer.Header("X-OC-MTime"), Is.EqualTo("accepted"));
            Assert.That(await LastModifiedOf(alice, file), Is.EqualTo(Then));

        }

        [Test(Description = "Mimir: X-OC-Mtime with a fraction of a second, as rclone sends it, is taken - DAV:getlastmodified has whole seconds.")]
        public async Task XOCMtime_WithAFraction()
        {

            using var alice = Target.Basic(Alice);

            var file   = "/shared/" + Unique("oc-mtime-fraction");
            var answer = await PutWithMtime(alice, file, Then.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture) + ".75");

            Assert.That(answer.Header("X-OC-MTime"), Is.EqualTo("accepted"), answer.ToString());
            Assert.That(await LastModifiedOf(alice, file), Is.EqualTo(Then));

        }

        [TestCase("yesterday",     TestName = "{m}(no number)")]
        [TestCase("0",             TestName = "{m}(1970 itself)")]
        [TestCase("-86400",        TestName = "{m}(before 1970)")]
        [TestCase("253402300800",  TestName = "{m}(after the year 9999)")]
        [Description("Mimir: an X-OC-Mtime that is no time Mimir takes leaves the upload as it is - written, with no 'X-OC-MTime: accepted', and its time of change now.")]
        public async Task AnXOCMtime_ThatIsNoTime_IsLeftAside(String Mtime)
        {

            using var alice = Target.Basic(Alice);

            var file   = "/shared/" + Unique("oc-mtime-not");
            var start  = DateTimeOffset.UtcNow.AddSeconds(-5);
            var answer = await PutWithMtime(alice, file, Mtime);

            Assert.That(answer.Code,                 Is.EqualTo(201), answer.ToString());
            Assert.That(answer.Header("X-OC-MTime"), Is.Null,         "not accepted");
            Assert.That(await LastModifiedOf(alice, file), Is.GreaterThanOrEqualTo(start.AddTicks(-start.Ticks % TimeSpan.TicksPerSecond)), "the time of the upload");

        }

        #endregion

    }

}
