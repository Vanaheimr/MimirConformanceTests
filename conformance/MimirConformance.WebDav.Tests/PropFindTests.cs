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

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.WebDav.Tests
{

    /// <summary>
    /// PROPFIND (RFC 4918 §9.1; Mimir README, "WebDAV"): "PROPFIND to Depth 0
    /// or 1. Depth: infinity - the whole tree in one answer - is refused with
    /// propfind-finite-depth, as RFC 4918 allows", and "live properties only".
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithWebDav))]
    public sealed class PropFindTests(String TargetName) : WebDavTestBase(TargetName)
    {

        private static readonly XNamespace DAV = MimirDav.DAV;

        private static readonly XName[] LiveProperties = [
            DAV + "resourcetype",
            DAV + "displayname",
            DAV + "getcontentlength",
            DAV + "getcontenttype",
            DAV + "getetag",
            DAV + "getlastmodified",
            DAV + "creationdate",
            DAV + "supportedlock",
            DAV + "lockdiscovery"
        ];


        #region Depth

        [TestCase("infinity", TestName = "{m}(Depth: infinity)")]
        [TestCase(null,       TestName = "{m}(no Depth, which is infinity)")]
        [Description("RFC 4918 §9.1, §16: a server may refuse Depth: infinity with 403 and the precondition DAV:propfind-finite-depth - and a PROPFIND without Depth is one of infinity.")]
        public async Task DepthInfinity_IsRefused_WithPropfindFiniteDepth(String? Depth)
        {

            using var alice = Target.Basic(Alice);

            var answer = await alice.PropFind("/shared", Collection: true, Depth: Depth);

            AssertError(answer, 403, $"PROPFIND with Depth {Depth ?? "(none)"}");
            Assert.That(answer.Condition, Is.EqualTo(DAV + "propfind-finite-depth"), answer.ToString());

        }

        [Test(Description = "RFC 4918 §10.2: Depth is 0, 1 or infinity - anything else is a bad request (400).")]
        public async Task DepthTwo_IsABadRequest()
        {

            using var alice = Target.Basic(Alice);

            AssertError(await alice.PropFind("/shared", Collection: true, Depth: "2"), 400, "PROPFIND with Depth: 2");

        }

        [Test(Description = "RFC 4918 §9.1: Depth 0 of a collection answers for the collection alone, with its href ending in '/' and DAV:collection as its resourcetype.")]
        public async Task Depth0_AnswersForTheCollectionAlone()
        {

            using var alice = Target.Basic(Alice);

            var answer = await alice.PropFind("/shared/folder", Collection: true, Depth: "0", DAV + "resourcetype");

            Assert.That(answer.Code,  Is.EqualTo(207), answer.ToString());
            Assert.That(answer.Hrefs, Is.EqualTo(new[] { "/dav/shared/folder/" }));
            Assert.That(answer.Property("/dav/shared/folder/", DAV + "resourcetype")?.Element(DAV + "collection"), Is.Not.Null);

        }

        [Test(Description = "RFC 4918 §9.1: Depth 1 answers for the collection and each member - a member collection with '/' and DAV:collection, a file without either.")]
        public async Task Depth1_AnswersForEachMember()
        {

            using var alice = Target.Basic(Alice);

            var folder = "/shared/" + Unique("depth1", "");
            await Collection(alice, folder);
            await Collection(alice, folder + "/sub");
            await Seed(alice, folder + "/file.txt");

            var answer = await alice.PropFind(folder, Collection: true, Depth: "1", DAV + "resourcetype");

            Assert.That(answer.Code,  Is.EqualTo(207), answer.ToString());
            Assert.That(answer.Hrefs, Is.EquivalentTo(new[] { MimirDav.Href(folder, true), MimirDav.Href(folder + "/sub", true), MimirDav.Href(folder + "/file.txt") }));

            Assert.That(answer.Property(MimirDav.Href(folder + "/sub", true), DAV + "resourcetype")?.Element(DAV + "collection"), Is.Not.Null, "sub/ is a collection");
            Assert.That(answer.Property(MimirDav.Href(folder + "/file.txt"),  DAV + "resourcetype")?.HasElements, Is.False, "file.txt is none");

        }

        [Test(Description = "RFC 4918 §8.3.1: hrefs are URLs - a name beyond ASCII comes percent-encoded as UTF-8, as the name is stored (NFC).")]
        public async Task Hrefs_ArePercentEncoded()
        {

            using var alice = Target.Basic(Alice);

            var answer = await alice.PropFind("/shared", Collection: true, Depth: "1", DAV + "resourcetype");

            Assert.That(answer.Hrefs, Does.Contain("/dav/shared/%C3%A4rger.txt"), answer.ToString());

        }

        [Test(Description = "Mimir README: a login sees the mounts it may read, never one it may not - carol, without a grant of /teams, finds it nowhere in /dav/.")]
        public async Task TheRoot_ShowsTheMountsTheLoginMayRead()
        {

            using var carol = Target.Basic(Carol);
            using var alice = Target.Basic(Alice);

            var hers  = await alice.PropFind("/", Collection: true, Depth: "1", DAV + "resourcetype");
            var carols = await carol.PropFind("/", Collection: true, Depth: "1", DAV + "resourcetype");

            Assert.That(hers.Hrefs,   Does.Contain("/dav/teams/"),     "alice may read /teams/sales");
            Assert.That(carols.Hrefs, Does.Not.Contain("/dav/teams/"), "carol may not");
            Assert.That(carols.Hrefs, Does.Contain("/dav/shared/"));
            Assert.That(carols.Hrefs, Does.Contain("/dav/home/"));

        }

        #endregion

        #region Properties

        [Test(Description = "RFC 4918 §9.1, Mimir README: DAV:allprop gives the live properties - a file has all nine.")]
        public async Task AllProp_GivesTheLiveProperties()
        {

            using var alice = Target.Basic(Alice);

            var answer = await alice.PropFind("/shared/small.txt");

            Assert.That(answer.Code, Is.EqualTo(207), answer.ToString());

            foreach (var name in LiveProperties)
                Assert.That(answer.Property("/dav/shared/small.txt", name), Is.Not.Null, $"{name.LocalName}: {answer.Text}");

            Assert.That(answer.Property("/dav/shared/small.txt", DAV + "getcontentlength")!.Value, Is.EqualTo(Scenario.SmallText.Length.ToString()));
            Assert.That(answer.Property("/dav/shared/small.txt", DAV + "displayname")!.Value,      Is.EqualTo("small.txt"));
            Assert.That(answer.Property("/dav/shared/small.txt", DAV + "getcontenttype")!.Value,   Does.StartWith("text/plain"));

        }

        [Test(Description = "RFC 4918 §9.1: DAV:propname gives the names alone - empty elements - of the properties the resource has.")]
        public async Task PropName_GivesNamesAlone()
        {

            using var alice = Target.Basic(Alice);

            var answer = await alice.Dav("PROPFIND", MimirDav.Route("/shared/small.txt"),
                                         """<?xml version="1.0" encoding="utf-8"?><D:propfind xmlns:D="DAV:"><D:propname/></D:propfind>""",
                                         ("Depth", "0"));

            Assert.That(answer.Code, Is.EqualTo(207), answer.ToString());

            foreach (var name in LiveProperties)
            {
                var property = answer.Property("/dav/shared/small.txt", name);
                Assert.That(property,                                      Is.Not.Null, name.LocalName);
                Assert.That(property!.IsEmpty || property.Value.Length == 0, Is.True,   $"{name.LocalName} without its value");
            }

        }

        [Test(Description = "RFC 4918 §9.1: a property asked for that the resource does not have comes in a propstat of its own with 404 - the others with 200.")]
        public async Task APropertyNotThere_Is404_InItsOwnPropstat()
        {

            using var alice = Target.Basic(Alice);

            XNamespace other = "urn:example:not-kept";

            var answer = await alice.PropFind("/shared/small.txt", false, "0", DAV + "getetag", other + "colour", DAV + "quota-used-bytes");

            Assert.That(answer.Code, Is.EqualTo(207), answer.ToString());

            var status = answer.PropertyStatus("/dav/shared/small.txt");
            Assert.That(status[DAV + "getetag"],          Is.EqualTo(200));
            Assert.That(status[other + "colour"],         Is.EqualTo(404));
            Assert.That(status[DAV + "quota-used-bytes"], Is.EqualTo(404));

        }

        [Test(Description = "RFC 4918 §15.5, §15.10: a directory has no DAV:getcontentlength and no DAV:getetag - asked for, they are 404.")]
        public async Task ADirectory_HasNoLengthAndNoETag()
        {

            using var alice = Target.Basic(Alice);

            var answer = await alice.PropFind("/shared/folder", true, "0", DAV + "getcontentlength", DAV + "getetag", DAV + "getlastmodified");

            var status = answer.PropertyStatus("/dav/shared/folder/");
            Assert.That(status[DAV + "getcontentlength"], Is.EqualTo(404), answer.ToString());
            Assert.That(status[DAV + "getetag"],          Is.EqualTo(404), answer.ToString());
            Assert.That(status[DAV + "getlastmodified"],  Is.EqualTo(200), answer.ToString());

        }

        [Test(Description = "RFC 4918 §15.10, Mimir README 'Locks': DAV:supportedlock offers exclusive and shared write locks.")]
        public async Task SupportedLock_IsExclusiveAndSharedWrite()
        {

            using var alice = Target.Basic(Alice);

            var answer    = await alice.PropFind("/shared/small.txt", false, "0", DAV + "supportedlock");
            var entries   = answer.Property("/dav/shared/small.txt", DAV + "supportedlock")!.Elements(DAV + "lockentry").ToArray();

            Assert.That(entries.Select(entry => entry.Element(DAV + "lockscope")!.Elements().Single().Name),
                        Is.EquivalentTo(new[] { DAV + "exclusive", DAV + "shared" }));
            Assert.That(entries.All(entry => entry.Element(DAV + "locktype")!.Element(DAV + "write") is not null), Is.True);

        }

        [TestCase("/",            TestName = "{m}(the root)")]
        [TestCase("/teams",       TestName = "{m}(a directory of Mimir's own above a mount)")]
        [TestCase("/unavailable", TestName = "{m}(a mount whose directory is missing)")]
        [Category(TestCategories.KnownIssue)]
        [Description("FINDINGS W-2: a directory that has no time of change of its own does not claim 1 January 1970 - neither as DAV:getlastmodified (RFC 4918 §15.7: the Last-Modified a GET would give, RFC 9110 §8.8.2) nor as the API's 'modified' - as a client sees them, in the listing of the root. File managers and sync clients show and compare it.")]
        public async Task ADirectoryWithoutATimeOfChange_DoesNotClaim1970(String VirtualPath)
        {

            using var alice = Target.Basic(Alice);

            // As a client sees them: in the listing of the root - a missing
            // mount itself answers 503, as it should.
            var answer  = await alice.PropFind("/", Collection: true, Depth: "1", DAV + "getlastmodified");
            var href    = MimirDav.Href(VirtualPath, Collection: true);
            var webDav  = answer.Property(href, DAV + "getlastmodified")?.Value;

            Assert.That(answer.Code, Is.EqualTo(207), answer.ToString());

            using var json  = await ListingOf(alice, "/");

            var entry = VirtualPath == "/"
                            ? json.RootElement.GetProperty("entry")
                            : MimirApi.EntriesOf(json.RootElement).Single(entry => entry.GetProperty("name").GetString() == VirtualPath.Trim('/'));

            var api    = entry.GetProperty("modified").GetString()!;
            var claims = new List<String>();

            if (webDav is not null &&
                DateTimeOffset.ParseExact(webDav, "r", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal) == DateTimeOffset.UnixEpoch)
                claims.Add($"WebDAV: DAV:getlastmodified {webDav}");

            if (DateTimeOffset.Parse(api, System.Globalization.CultureInfo.InvariantCulture) == DateTimeOffset.UnixEpoch)
                claims.Add($"API: \"modified\": \"{api}\"");

            Assert.That(claims, Is.Empty, $"{VirtualPath} claims the Unix epoch as its time of change");

        }

        private static async Task<System.Text.Json.JsonDocument> ListingOf(HttpClient Client, String VirtualPath)
        {
            using var response = await Client.GetAsync(MimirApi.List(VirtualPath));
            Assert.That((Int32) response.StatusCode, Is.EqualTo(200), $"GET {MimirApi.List(VirtualPath)}");
            return await MimirApi.Json(response);
        }

        #endregion

        #region What is no PROPFIND

        [Test(Description = "RFC 4918 §9.1: PROPFIND of nothing is 404.")]
        public async Task OfNothing_Is404()
        {

            using var alice = Target.Basic(Alice);

            AssertError(await alice.PropFind("/shared/" + Unique("nothing")), 404, "PROPFIND of nothing");

        }

        [TestCase("<not xml",                                                                    TestName = "{m}(no XML)")]
        [TestCase("""<?xml version="1.0"?><D:lockinfo xmlns:D="DAV:"/>""",                        TestName = "{m}(no DAV:propfind)")]
        [TestCase("""<?xml version="1.0"?><D:propfind xmlns:D="DAV:"><D:nothing/></D:propfind>""", TestName = "{m}(neither prop, allprop nor propname)")]
        [Description("RFC 4918 §9.1: a body that is no DAV:propfind is a bad request (400).")]
        public async Task ABodyThatIsNoPropfind_IsABadRequest(String Body)
        {

            using var alice = Target.Basic(Alice);

            AssertError(await alice.Dav("PROPFIND", MimirDav.Route("/shared/small.txt"), Body, ("Depth", "0")), 400, "PROPFIND with " + Body);

        }

        [Test(Description = "Mimir reads the XML of a body 'without a DTD - nothing in it reaches out to anywhere' (MimirServer.WebDAV.cs): a document with one is refused (400), its entity not followed.")]
        public async Task ADoctype_IsRefused()
        {

            using var alice = Target.Basic(Alice);

            var body = """
                       <?xml version="1.0"?>
                       <!DOCTYPE D:propfind [ <!ENTITY x SYSTEM "file:///etc/passwd"> ]>
                       <D:propfind xmlns:D="DAV:"><D:prop><D:displayname>&x;</D:displayname></D:prop></D:propfind>
                       """;

            AssertError(await alice.Dav("PROPFIND", MimirDav.Route("/shared/small.txt"), body, ("Depth", "0")), 400, "PROPFIND with a DTD");

        }

        #endregion

    }

}
