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

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.HttpApi.Tests
{

    /// <summary>
    /// Validators and conditional requests on files/{path} (RFC 9110 §8.8,
    /// §13; Mimir README: "304 with If-None-Match or If-Modified-Since, 412
    /// with If-Match"; "If-None-Match: * only where nothing is, If-Match only
    /// over that version").
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.Selected))]
    public sealed partial class ConditionalRequestTests(String TargetName) : TargetTestBase(TargetName)
    {

        [GeneratedRegex("^(W/)?\"[\\x21\\x23-\\x7E\\x80-\\xFF]*\"$")]
        private static partial Regex EntityTag();

        /// <summary>
        /// A file of this test's own, with its validators.
        /// </summary>
        private async Task<(String Path, EntityTagHeaderValue ETag, DateTimeOffset LastModified)> FreshFile(Byte[]? Content = null)
        {

            using var alice = Target.Basic(Alice);

            var path = "/shared/" + Unique("conditional");

            using (var put = await alice.Put(path, Content ?? Scenario.SmallText))
                Assert.That(Code(put), Is.InRange(200, 299));

            using var head = await alice.Head(path);

            return (path,
                    head.Headers.ETag                    ?? throw new AssertionException("no ETag"),
                    head.Content.Headers.LastModified    ?? throw new AssertionException("no Last-Modified"));

        }


        [Test(Description = "RFC 9110 §8.8.3: an ETag is a quoted opaque-tag, optionally W/; §8.8.2.1: Last-Modified is never later than Date; §6.6.1: an origin server with a clock sends Date.")]
        public async Task Validators_AreWellFormed()
        {

            using var alice    = Target.Basic(Alice);
            using var response = await alice.Get("/shared/small.txt");

            var etag = response.Headers.TryGetValues("ETag", out var values) ? values.Single() : null;

            Assert.That(etag,                                 Is.Not.Null.And.Match(EntityTag()));
            Assert.That(response.Headers.Date,                Is.Not.Null, "Date");
            Assert.That(response.Content.Headers.LastModified, Is.Not.Null, "Last-Modified");
            Assert.That(response.Content.Headers.LastModified, Is.LessThanOrEqualTo(response.Headers.Date));

        }

        [Test(Description = "RFC 9110 §9.3.2: HEAD sends the header fields GET would - the same Content-Length, ETag and Last-Modified - and no content.")]
        public async Task Head_HasTheHeadersOfGet()
        {

            using var alice = Target.Basic(Alice);
            using var get   = await alice.Get ("/shared/numbers.bin");
            using var head  = await alice.Head("/shared/numbers.bin");

            Assert.That(head.StatusCode,                         Is.EqualTo(HttpStatusCode.OK));
            Assert.That(head.Content.Headers.ContentLength,      Is.EqualTo(get.Content.Headers.ContentLength));
            Assert.That(head.Headers.ETag,                       Is.EqualTo(get.Headers.ETag));
            Assert.That(head.Content.Headers.LastModified,       Is.EqualTo(get.Content.Headers.LastModified));
            Assert.That(await head.Content.ReadAsByteArrayAsync(), Is.Empty);

        }

        [Test(Description = "RFC 9110 §13.1.2, §15.4.5: If-None-Match with the current tag is 304 without content, and the 304 carries the ETag a 200 would have.")]
        public async Task IfNoneMatch_Current_Is304_WithETag()
        {

            var file = await FreshFile();

            using var alice    = Target.Basic(Alice);
            using var response = await alice.Get(file.Path, request => request.Headers.IfNoneMatch.Add(file.ETag));

            Assert.That(response.StatusCode,                         Is.EqualTo(HttpStatusCode.NotModified));
            Assert.That(response.Headers.ETag,                       Is.EqualTo(file.ETag));
            Assert.That(await response.Content.ReadAsByteArrayAsync(), Is.Empty);

        }

        [Test(Description = "RFC 9110 §13.1.2: If-None-Match compares weakly - W/ in front of the current tag still matches.")]
        public async Task IfNoneMatch_ComparesWeakly()
        {

            var file = await FreshFile();
            var weak = new EntityTagHeaderValue(file.ETag.Tag, isWeak: true);

            using var alice    = Target.Basic(Alice);
            using var response = await alice.Get(file.Path, request => request.Headers.IfNoneMatch.Add(weak));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotModified));

        }

        [Test(Description = "RFC 9110 §13.1.2: If-None-Match: * matches any current representation - 304 on GET.")]
        public async Task IfNoneMatch_Star_OnExisting_Is304()
        {

            var file = await FreshFile();

            using var alice    = Target.Basic(Alice);
            using var response = await alice.Get(file.Path, request => request.Headers.TryAddWithoutValidation("If-None-Match", "*"));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotModified));

        }

        [Test(Description = "RFC 9110 §13.1.2: If-None-Match with another tag is 200.")]
        public async Task IfNoneMatch_Other_Is200()
        {

            var file = await FreshFile();

            using var alice    = Target.Basic(Alice);
            using var response = await alice.Get(file.Path, request => request.Headers.TryAddWithoutValidation("If-None-Match", "\"another-version\""));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        }

        [Test(Description = "RFC 9110 §13.1.3: If-Modified-Since with the Last-Modified date is 304; a date before it is 200.")]
        public async Task IfModifiedSince()
        {

            var file = await FreshFile();

            using var alice = Target.Basic(Alice);

            using (var same = await alice.Get(file.Path, request => request.Headers.IfModifiedSince = file.LastModified))
                Assert.That(same.StatusCode, Is.EqualTo(HttpStatusCode.NotModified));

            using (var earlier = await alice.Get(file.Path, request => request.Headers.IfModifiedSince = file.LastModified.AddHours(-1)))
                Assert.That(earlier.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        }

        [Test(Description = "RFC 9110 §13.1.3, §13.2.2: a recipient MUST ignore If-Modified-Since when the request has If-None-Match - a tag that does not match wins over a date that would.")]
        public async Task IfNoneMatch_TakesPrecedenceOver_IfModifiedSince()
        {

            var file = await FreshFile();

            using var alice    = Target.Basic(Alice);
            using var response = await alice.Get(file.Path, request => {
                                                                 request.Headers.TryAddWithoutValidation("If-None-Match", "\"another-version\"");
                                                                 request.Headers.IfModifiedSince = file.LastModified;
                                                             });

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        }

        [Test(Description = "RFC 9110 §13.1.1: If-Match with another tag is 412 - the method is not applied.")]
        public async Task IfMatch_Other_Is412()
        {

            var file = await FreshFile();

            using var alice    = Target.Basic(Alice);
            using var response = await alice.Get(file.Path, request => request.Headers.TryAddWithoutValidation("If-Match", "\"another-version\""));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.PreconditionFailed));

        }

        [Test(Description = "RFC 9110 §13.1.1: If-Match compares strongly - a weak tag never matches, so a W/ version of the current tag is 412.")]
        public async Task IfMatch_ComparesStrongly()
        {

            var file = await FreshFile();
            var weak = new EntityTagHeaderValue(file.ETag.Tag, isWeak: true);

            using var alice    = Target.Basic(Alice);
            using var response = await alice.Get(file.Path, request => request.Headers.IfMatch.Add(weak));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.PreconditionFailed));

        }

        [Test(Description = "RFC 9110 §9.3.4: a PUT that creates a file MUST answer 201; one that replaces it 200 or 204.")]
        public async Task Put_Creates201_Replaces200Or204()
        {

            using var alice = Target.Basic(Alice);

            var path = "/shared/" + Unique("put");

            using (var create = await alice.Put(path, Scenario.SmallText))
                Assert.That(create.StatusCode, Is.EqualTo(HttpStatusCode.Created));

            using (var replace = await alice.Put(path, [ 1, 2, 3 ]))
                Assert.That(Code(replace), Is.AnyOf(200, 204));

        }

        [Test(Description = "Mimir README, RFC 9110 §13.1.2: PUT with If-None-Match: * only where nothing is - 412 over an existing file, which stays as it was; 201 where nothing is.")]
        public async Task Put_IfNoneMatchStar()
        {

            var file = await FreshFile();

            using var alice = Target.Basic(Alice);

            using (var over = await alice.Put(file.Path, [ 9, 9, 9 ], request => request.Headers.TryAddWithoutValidation("If-None-Match", "*")))
                Assert.That(over.StatusCode, Is.EqualTo(HttpStatusCode.PreconditionFailed));

            using (var get = await alice.Get(file.Path))
                Assert.That(await get.Content.ReadAsByteArrayAsync(), Is.EqualTo(Scenario.SmallText));

            using (var fresh = await alice.Put("/shared/" + Unique("star"), [ 1 ], request => request.Headers.TryAddWithoutValidation("If-None-Match", "*")))
                Assert.That(fresh.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        }

        [Test(Description = "Mimir README, RFC 9110 §13.1.1: PUT with If-Match only over that version - the current tag replaces, a stale one is 412 and changes nothing.")]
        public async Task Put_IfMatch_LostUpdateIsPrevented()
        {

            var file = await FreshFile();

            using var alice = Target.Basic(Alice);

            using (var first = await alice.Put(file.Path, Encoding.UTF8.GetBytes("first writer"), request => request.Headers.IfMatch.Add(file.ETag)))
                Assert.That(Code(first), Is.AnyOf(200, 204));

            using (var second = await alice.Put(file.Path, Encoding.UTF8.GetBytes("second writer"), request => request.Headers.IfMatch.Add(file.ETag)))
                Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.PreconditionFailed), "the second writer still holds the old tag");

            using var get = await alice.Get(file.Path);
            Assert.That(await get.Content.ReadAsStringAsync(), Is.EqualTo("first writer"));

        }

        [Test(Description = "RFC 9110 §13.1.1: If-Match: * is false where there is no current representation - a PUT with it onto a free name is 412 and creates nothing.")]
        public async Task Put_IfMatchStar_OnMissing_Is412()
        {

            using var alice = Target.Basic(Alice);

            var path = "/shared/" + Unique("ifmatch-star");

            using (var put = await alice.Put(path, [ 1 ], request => request.Headers.TryAddWithoutValidation("If-Match", "*")))
                Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.PreconditionFailed));

            using var get = await alice.Get(path);
            Assert.That(get.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        }

        [Test(Description = "RFC 9110 §13.1.4: 'the origin server MUST NOT perform the requested method if the selected representation's last modification date is more recent than the date provided' in If-Unmodified-Since - 412.")]
        [Category(TestCategories.KnownIssue)]   // A-2
        public async Task Put_IfUnmodifiedSince_Earlier_Is412()
        {

            var file = await FreshFile();

            using var alice = Target.Basic(Alice);

            using (var put = await alice.Put(file.Path, [ 7, 7, 7 ], request => request.Headers.IfUnmodifiedSince = file.LastModified.AddDays(-1)))
                Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.PreconditionFailed));

            using var get = await alice.Get(file.Path);
            Assert.That(await get.Content.ReadAsByteArrayAsync(), Is.EqualTo(Scenario.SmallText));

        }

        [Test(Description = "RFC 9110 §8.8.3: the entity tag changes when the content does.")]
        public async Task ETag_ChangesWithTheContent()
        {

            var file = await FreshFile();

            using var alice = Target.Basic(Alice);

            using (var put = await alice.Put(file.Path, Encoding.UTF8.GetBytes("other content")))
                Assert.That(Code(put), Is.InRange(200, 299));

            using var head = await alice.Head(file.Path);
            Assert.That(head.Headers.ETag, Is.Not.EqualTo(file.ETag));

        }

        [Test(Description = "RFC 9110 §8.8.3: the entity tag changes when the content does - also when the new content has the same length and is written within the same second, which a tag made of size and a time in seconds would miss, and with it every If-Match.")]
        public async Task ETag_ChangesWithTheContent_SameLengthSameSecond()
        {

            var file = await FreshFile(Encoding.UTF8.GetBytes("AAAA"));

            using var alice = Target.Basic(Alice);

            using (var put = await alice.Put(file.Path, Encoding.UTF8.GetBytes("BBBB")))
                Assert.That(Code(put), Is.InRange(200, 299));

            using var head = await alice.Head(file.Path);
            Assert.That(head.Headers.ETag, Is.Not.EqualTo(file.ETag));

        }

    }

}
