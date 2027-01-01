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

using System.Net;
using System.Text;
using System.Globalization;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.CrossProtocol.Tests
{

    /// <summary>
    /// PLAN §4.4, L3: "Write via X, read via Y ...: same bytes, size, mtime, and
    /// an ETag that changes when the content changes" - for the JSON API and
    /// WebDAV, both ways; what one makes, moves or removes, the other finds so.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithWebDav))]
    public sealed class ApiAndWebDavTests(String TargetName) : CrossProtocolTestBase(TargetName)
    {

        private static readonly Byte[] Other = Encoding.UTF8.GetBytes("something else, of another length\n");


        #region Bytes, size, time, ETag

        [Test(Description = "PLAN §4.4: written over the API, read over WebDAV - the same bytes, and the same ETag and Last-Modified from GET; PROPFIND's getcontentlength, getetag and getlastmodified are the API entry's size, etag and modified.")]
        public async Task WrittenOverTheApi_IsReadOverWebDav_AsItWasWritten()
        {

            using var alice = Target.Basic(Alice);

            var file  = "/shared/" + Unique("api-to-dav", ".bin");
            await ApiPut(alice, file, Scenario.Numbers);

            var api   = await ApiFile(alice, file);
            var entry = await ApiEntry(alice, file);
            var dav   = await DavFile(alice, file);
            var props = await DavProperties(alice, file);

            Assert.That(dav.Content,      Is.EqualTo(Scenario.Numbers),                 "the same bytes");
            Assert.That(dav.ETag,         Is.EqualTo(api.ETag),                         "GET's ETag");
            Assert.That(dav.LastModified, Is.EqualTo(api.LastModified),                 "GET's Last-Modified");

            Assert.That(props.Length,       Is.EqualTo(entry.GetProperty("size").GetInt64()));
            Assert.That(props.Length,       Is.EqualTo(Scenario.Numbers.Length));
            Assert.That(props.ETag,         Is.EqualTo(api.ETag),                         "DAV:getetag");
            Assert.That(entry.GetProperty("etag").GetString()!.Trim('"'), Is.EqualTo(api.ETag.Trim('"')), "the listing's etag");
            Assert.That(props.LastModified, Is.EqualTo(Seconds(ModifiedOf(entry))),     "DAV:getlastmodified");

        }

        [Test(Description = "PLAN §4.4: written over WebDAV, read over the API - the same bytes, size, ETag and time of change.")]
        public async Task WrittenOverWebDav_IsReadOverTheApi_AsItWasWritten()
        {

            using var alice = Target.Basic(Alice);

            var file  = "/home/" + Unique("dav-to-api", ".bin");
            await DavPutOk(alice, file, Scenario.Numbers);

            var dav   = await DavFile(alice, file);
            var api   = await ApiFile(alice, file);
            var entry = await ApiEntry(alice, file);

            Assert.That(api.Content,      Is.EqualTo(Scenario.Numbers));
            Assert.That(api.ETag,         Is.EqualTo(dav.ETag));
            Assert.That(api.LastModified, Is.EqualTo(dav.LastModified));
            Assert.That(entry.GetProperty("size").GetInt64(), Is.EqualTo(Scenario.Numbers.Length));
            Assert.That(entry.GetProperty("type").GetString(), Is.EqualTo("file"));

        }

        [Test(Description = "PLAN §4.4: the ETag changes when the content does - whichever protocol writes - and each protocol then sends the other's new one.")]
        public async Task TheETag_ChangesWithAWrite_FromEitherSide()
        {

            using var alice = Target.Basic(Alice);

            var file   = "/shared/" + Unique("etag-change");
            await ApiPut(alice, file, Scenario.SmallText);
            var first  = (await ApiFile(alice, file)).ETag;

            await DavPutOk(alice, file, Other);
            var second = (await ApiFile(alice, file)).ETag;

            Assert.That(second, Is.Not.EqualTo(first),                 "after a WebDAV write, the API's ETag changed");
            Assert.That((await DavFile(alice, file)).ETag, Is.EqualTo(second));

            await ApiPut(alice, file, Scenario.SmallText);
            var third  = (await DavFile(alice, file)).ETag;

            Assert.That(third, Is.Not.EqualTo(second),                 "after an API write, WebDAV's ETag changed");
            Assert.That((await ApiFile(alice, file)).ETag, Is.EqualTo(third));

        }

        [Test(Description = "PLAN §4.4: the ETag changes only when the file does - reads over either protocol, PROPFIND, and a LOCK and UNLOCK leave it as it was.")]
        public async Task TheETag_StaysForReadsAndLocks()
        {

            using var alice = Target.Basic(Alice);

            var file   = "/shared/" + Unique("etag-stays");
            await ApiPut(alice, file, Scenario.SmallText);
            var etag   = (await ApiFile(alice, file)).ETag;

            await DavFile(alice, file);
            await DavProperties(alice, file);
            await ApiEntry(alice, file);

            if (Target.Features.HasFlag(TargetFeatures.WebDav2))
            {
                var token = await alice.Lock(file);
                Assert.That(await alice.Unlock(file, token), Is.EqualTo(HttpStatusCode.NoContent));
            }

            Assert.That((await ApiFile(alice, file)).ETag, Is.EqualTo(etag));
            Assert.That((await DavFile(alice, file)).ETag, Is.EqualTo(etag));

        }

        [Test(Description = "RFC 9110 §13.1.1 across protocols: If-Match with the ETag one protocol gave holds for the other's PUT; once the file changed, it is 412 on both.")]
        public async Task IfMatch_HoldsAcrossProtocols()
        {

            using var alice = Target.Basic(Alice);

            var file = "/shared/" + Unique("if-match");
            await ApiPut(alice, file, Scenario.SmallText);
            var apiTag = (await ApiFile(alice, file)).ETag;

            var overDav = await alice.Dav("PUT", MimirDav.Route(file), "written over WebDAV\n", ("If-Match", apiTag));
            Assert.That(overDav.Code, Is.EqualTo(204), "WebDAV's PUT with the API's ETag: " + overDav);

            var davTag = (await DavProperties(alice, file)).ETag!;

            using (var overApi = await alice.Put(file, Scenario.SmallText, request => request.Headers.TryAddWithoutValidation("If-Match", davTag)))
                Assert.That(overApi.IsSuccessStatusCode, Is.True, $"the API's PUT with WebDAV's ETag: {(Int32) overApi.StatusCode}");

            var stale = await alice.Dav("PUT", MimirDav.Route(file), "too late\n", ("If-Match", apiTag));
            Assert.That(stale.Code, Is.EqualTo(412), "WebDAV's PUT with a stale ETag: " + stale);

            using (var staleApi = await alice.Put(file, Other, request => request.Headers.TryAddWithoutValidation("If-Match", davTag)))
                Assert.That((Int32) staleApi.StatusCode, Is.EqualTo(412), "the API's PUT with a stale ETag");

            Assert.That((await ApiFile(alice, file)).Content, Is.EqualTo(Scenario.SmallText));

        }

        #endregion

        #region Time of change

        [Test(Description = "PLAN §4.4, Mimir README: X-OC-Mtime on a WebDAV PUT sets the time of change the API shows - modified, and Last-Modified.")]
        public async Task XOCMtime_IsTheApisTimeOfChange()
        {

            using var alice = Target.Basic(Alice);

            var then   = new DateTimeOffset(2010, 11, 12, 13, 14, 15, TimeSpan.Zero);
            var file   = "/shared/" + Unique("oc-mtime");

            var answer = await alice.Dav("PUT", MimirDav.Route(file), "from Nextcloud\n", ("X-OC-Mtime", then.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)));
            Assert.That(answer.Code, Is.EqualTo(201), answer.ToString());

            Assert.That(ModifiedOf(await ApiEntry(alice, file)),      Is.EqualTo(then));
            Assert.That((await ApiFile(alice, file)).LastModified,    Is.EqualTo(then));

        }

        [Test(Description = "PLAN §4.4, Mimir README: PROPPATCH of Win32LastModifiedTime sets the time of change the API shows.")]
        public async Task Win32LastModifiedTime_IsTheApisTimeOfChange()
        {

            using var alice = Target.Basic(Alice);

            var then = new DateTimeOffset(1999, 12, 31, 23, 59, 58, TimeSpan.Zero);
            var file = "/shared/" + Unique("win32");
            await ApiPut(alice, file, Scenario.SmallText);

            var answer = await alice.PropPatch(file, new XElement(MimirDav.Microsoft + "Win32LastModifiedTime", then.ToString("r", CultureInfo.InvariantCulture)));
            Assert.That(answer.Code, Is.EqualTo(207), answer.ToString());

            Assert.That(ModifiedOf(await ApiEntry(alice, file)),   Is.EqualTo(then));
            Assert.That((await ApiFile(alice, file)).LastModified, Is.EqualTo(then));

        }

        [Test(Description = "Mimir README: COPY over WebDAV keeps the time of change - the API finds the copy as old as the original.")]
        public async Task ACopyOverWebDav_IsAsOldAsItsOriginal_ForTheApi()
        {

            using var alice = Target.Basic(Alice);

            var then = new DateTimeOffset(2005, 6, 7, 8, 9, 10, TimeSpan.Zero);
            var from = "/shared/" + Unique("copy-from");
            var to   = "/home/"   + Unique("copy-to");

            var put  = await alice.Dav("PUT", MimirDav.Route(from), "old\n", ("X-OC-Mtime", then.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)));
            Assert.That(put.Code, Is.EqualTo(201), put.ToString());

            var copy = await alice.Dav("COPY", MimirDav.Route(from), null, ("Destination", Target.Url(to)));
            Assert.That(copy.Code, Is.EqualTo(201), copy.ToString());

            Assert.That(ModifiedOf(await ApiEntry(alice, to)), Is.EqualTo(then));

        }

        #endregion

        #region Making, moving, removing

        [Test(Description = "PLAN §4.4: a folder made over WebDAV (MKCOL) is a directory for the API; one made over the API is a collection for WebDAV.")]
        public async Task FoldersMadeOnEitherSide_AreFoldersOnTheOther()
        {

            using var alice = Target.Basic(Alice);

            var overDav = "/shared/" + Unique("mkcol", "");
            var overApi = "/shared/" + Unique("folders", "");

            var mkcol = await alice.Dav("MKCOL", MimirDav.Route(overDav, Collection: true));
            Assert.That(mkcol.Code, Is.EqualTo(201), mkcol.ToString());

            using (var post = await alice.Send(HttpMethod.Post, MimirApi.Folders(overApi)))
                Assert.That(post.IsSuccessStatusCode, Is.True, "POST folders");

            Assert.That((await ApiEntry(alice, overDav)).GetProperty("type").GetString(), Is.EqualTo("directory"));
            Assert.That((await DavProperties(alice, overApi, Collection: true)).Collection, Is.True);

        }

        [Test(Description = "PLAN §4.4: removed over one protocol, gone for the other - 404 both ways.")]
        public async Task RemovedOnEitherSide_IsGoneOnTheOther()
        {

            using var alice = Target.Basic(Alice);

            var first  = "/shared/" + Unique("removed-over-api");
            var second = "/shared/" + Unique("removed-over-dav");
            await DavPutOk(alice, first,  Scenario.SmallText);
            await ApiPut  (alice, second, Scenario.SmallText);

            using (var delete = await alice.Send(HttpMethod.Delete, MimirApi.Files(first)))
                Assert.That(delete.IsSuccessStatusCode, Is.True, "DELETE files");

            var removed = await alice.Dav("DELETE", MimirDav.Route(second));
            Assert.That(removed.Code, Is.EqualTo(204), removed.ToString());

            Assert.That(await DavStatus(alice, first),  Is.EqualTo(404), "removed over the API, looked for over WebDAV");
            Assert.That(await ApiStatus(alice, second), Is.EqualTo(HttpStatusCode.NotFound), "removed over WebDAV, looked for over the API");

        }

        [Test(Description = "PLAN §4.4: moved over one protocol, found at its new place by the other, with its content and time of change.")]
        public async Task MovedOnEitherSide_IsFoundThereByTheOther()
        {

            using var alice = Target.Basic(Alice);

            var a = "/shared/" + Unique("move-a");
            var b = "/shared/" + Unique("move-b");
            var c = "/shared/" + Unique("move-c");
            await ApiPut(alice, a, Scenario.Numbers);
            var modified = ModifiedOf(await ApiEntry(alice, a));

            var moved = await alice.Dav("MOVE", MimirDav.Route(a), null, ("Destination", Target.Url(b)));
            Assert.That(moved.Code, Is.EqualTo(201), moved.ToString());

            Assert.That(await ApiStatus(alice, a),                    Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That((await ApiFile(alice, b)).Content,            Is.EqualTo(Scenario.Numbers));
            Assert.That(ModifiedOf(await ApiEntry(alice, b)),         Is.EqualTo(modified), "a move keeps the time of change");

            using (var apiMove = await alice.PostJson(MimirApi.Move, new { from = b, to = c, overwrite = false }))
                Assert.That(apiMove.IsSuccessStatusCode, Is.True, "POST move");

            Assert.That(await DavStatus(alice, b),                    Is.EqualTo(404));
            Assert.That((await DavFile(alice, c)).Content,            Is.EqualTo(Scenario.Numbers));

        }

        [TestCase("PUT",       TestName = "{m}(API, PUT)")]
        [TestCase("move",      TestName = "{m}(API, move onto it)")]
        [TestCase("DAV PUT",   TestName = "{m}(WebDAV, PUT)")]
        [TestCase("DAV MOVE",  TestName = "{m}(WebDAV, MOVE onto it)")]
        [Description("Mimir README, 'Mimir/Storage/': 'a file can be replaced while it is read - on Windows on NTFS and ReFS' (FINDINGS F-1). bob is in the middle of a download of 32 MiB and takes no more of it: alice replaces the file all the same, and bob gets the whole of what it was.")]
        public async Task AFileBeingDownloaded_IsReplaced_AndTheDownloadEndsWithWhatItWas(String How)
        {

            using var alice  = Target.Basic(Alice);
            using var bob    = Target.Basic(Bob);

            var file   = "/shared/" + Unique("replaced-while-read", ".bin");
            var source = file + ".new";
            var was    = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32 * 1024 * 1024);

            await ApiPut(alice, file,   was);
            await ApiPut(alice, source, Other);

            // The head is read and nothing else: what does not fit between the two stays with the server.
            using var download = await bob.SendAsync(new HttpRequestMessage(HttpMethod.Get, MimirApi.Files(file)), HttpCompletionOption.ResponseHeadersRead);
            Assert.That(download.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            var code = How switch {
                           "PUT"      => (Int32) (await alice.Put(file, Other)).StatusCode,
                           "move"     => (Int32) (await alice.PostJson(MimirApi.Move, new { from = source, to = file, overwrite = true })).StatusCode,
                           "DAV PUT"  => (Int32)  await alice.DavPut(file, Other),
                           _          => (await alice.Dav("MOVE", MimirDav.Route(source), null, ("Destination", Target.Url(file)), ("Overwrite", "T"))).Code
                       };

            Assert.That(code,                                            Is.InRange(200, 299), How);
            Assert.That((await ApiFile(alice, file)).Content,            Is.EqualTo(Other),    "replaced, for who asks now");
            Assert.That((await download.Content.ReadAsByteArrayAsync()).AsSpan().SequenceEqual(was), Is.True, "the download: what it was, all of it");

        }

        #endregion

        #region Names

        [TestCase("ärger",          TestName = "{m}(umlaut, NFC)")]
        [TestCase("with space",     TestName = "{m}(space)")]
        [TestCase("plus+and&amp",   TestName = "{m}(plus and ampersand)")]
        [TestCase("100%",           TestName = "{m}(a percent sign)")]
        [TestCase("日本語",          TestName = "{m}(CJK)")]
        [TestCase("emoji-🦊",       TestName = "{m}(outside the BMP)")]
        [Description("PLAN §4.3, §4.4: a name written over one protocol arrives at the other as it was sent - the API's listing has it, WebDAV's displayname has it, and each reads the file by it.")]
        public async Task Names_ArriveAsTheyWereSent(String Stem)
        {

            using var alice = Target.Basic(Alice);

            var overApi = Unique(Stem + "-api");
            var overDav = Unique(Stem + "-dav");

            await ApiPut  (alice, "/shared/" + overApi, Scenario.SmallText);
            await DavPutOk(alice, "/shared/" + overDav, Scenario.SmallText);

            var listing = await alice.PropFind("/shared", Collection: true, Depth: "1", MimirDav.DAV + "displayname");
            var names   = listing.Xml.Descendants(MimirDav.DAV + "displayname").Select(name => name.Value).ToArray();

            Assert.That(names,                                    Does.Contain(overApi), "WebDAV lists the name the API wrote");
            Assert.That(await alice.Names("/shared"),             Does.Contain(overDav), "the API lists the name WebDAV wrote");

            Assert.That((await DavFile(alice, "/shared/" + overApi)).Content, Is.EqualTo(Scenario.SmallText));
            Assert.That((await ApiFile(alice, "/shared/" + overDav)).Content, Is.EqualTo(Scenario.SmallText));

        }

        [TestCase("copy%20of",      TestName = "{m}(%20, as a browser leaves it in a saved name)")]
        [TestCase("50%AB",          TestName = "{m}(% and two hex digits)")]
        [Description("FINDINGS X-1: a name with '%' and two hex digits is a name like any other - written over WebDAV, listed and read over the API, moved and removed (RFC 3986 §2.1, Mimir README: 'each segment percent-encoded on its own - once: a file called copy%20of.txt is copy%2520of.txt there').")]
        public async Task ANameWithAPercentTriplet_IsANameLikeAnyOther(String Stem)
        {

            using var alice = Target.Basic(Alice);

            var name = Unique(Stem);

            var put  = await alice.Dav("PUT", MimirDav.Route("/shared/" + name), "x\n");
            Assert.That(put.Code, Is.EqualTo(201), "PUT over WebDAV: " + put);

            Assert.That(await alice.Names("/shared"), Does.Contain(name), "the API lists it");
            Assert.That(await ApiStatus(alice, "/shared/" + name), Is.EqualTo(HttpStatusCode.OK), "the API reads it");

            var moved = Unique(Stem + "-moved");

            using (var move = await alice.PostJson(MimirApi.Move, new { from = "/shared/" + name, to = "/shared/" + moved, overwrite = false }))
                Assert.That(move.IsSuccessStatusCode, Is.True, "POST move");

            Assert.That((await DavFile(alice, "/shared/" + moved)).Content, Is.EqualTo("x\n"u8.ToArray()), "WebDAV reads it at its new name");

            var delete = await alice.Dav("DELETE", MimirDav.Route("/shared/" + moved));
            Assert.That(delete.Code, Is.EqualTo(204), "DELETE over WebDAV: " + delete);

            Assert.That(await alice.Names("/shared"), Does.Not.Contain(name).And.Not.Contain(moved));

        }

        [Test(Description = "Mimir README: a segment is percent-encoded once - so 'copy%20of' and 'copy of' are two files, and neither protocol takes one for the other (FINDINGS X-1).")]
        public async Task ANameIsDecodedOnce_NotTwice()
        {

            using var alice = Target.Basic(Alice);

            var folder = "/shared/" + Unique("once", "");
            using (var made = await alice.Send(HttpMethod.Post, MimirApi.Folders(folder)))
                Assert.That(made.IsSuccessStatusCode, Is.True, "POST folder");

            await ApiPut  (alice, $"{folder}/copy of.txt",   Scenario.SmallText);
            await DavPutOk(alice, $"{folder}/copy%20of.txt", Other);

            Assert.That(await alice.Names(folder),                                  Is.EquivalentTo(new[] { "copy of.txt", "copy%20of.txt" }));
            Assert.That((await DavFile(alice, $"{folder}/copy of.txt")).Content,    Is.EqualTo(Scenario.SmallText));
            Assert.That((await ApiFile(alice, $"{folder}/copy%20of.txt")).Content,  Is.EqualTo(Other));

        }

        #endregion

    }

}
