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

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.HttpApi.Tests
{

    /// <summary>
    /// Range requests on GET files/{path} (RFC 9110 §14; Mimir README: "one
    /// byte range with Range"), on /shared/numbers.bin - 65536 bytes.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.Selected))]
    public sealed class RangeTests(String TargetName) : TargetTestBase(TargetName)
    {

        private const String Path    = "/shared/numbers.bin";
        private const Int64  Length  = 65536;

        private async Task<HttpResponseMessage> GetRange(String Range, Action<HttpRequestMessage>? More = null)
        {
            using var alice = Target.Basic(Alice);
            return await alice.Get(Path, request => {
                                             request.Headers.TryAddWithoutValidation("Range", Range);
                                             More?.Invoke(request);
                                         });
        }

        private static Byte[] Slice(Int64 First, Int64 Last)
            => Scenario.Numbers[(Int32) First..(Int32) (Last + 1)];


        [TestCase("bytes=0-9",            0L,     9L,    TestName = "{m}(first ten bytes)")]
        [TestCase("bytes=65530-",         65530L, 65535L, TestName = "{m}(open end)")]
        [TestCase("bytes=-5",             65531L, 65535L, TestName = "{m}(suffix)")]
        [TestCase("bytes=100-99999999",   100L,   65535L, TestName = "{m}(last-pos beyond the end is clipped, §14.1.2)")]
        [TestCase("bytes=-99999999",      0L,     65535L, TestName = "{m}(suffix longer than the file is the whole file, §14.1.2)")]
        [TestCase("bytes=32768-32768",    32768L, 32768L, TestName = "{m}(one byte)")]
        [Description("RFC 9110 §14.4, §15.3.7: a satisfiable single range is 206 with Content-Range 'bytes first-last/complete' and exactly those bytes.")]
        public async Task SingleRange_Is206_WithContentRange(String Range, Int64 First, Int64 Last)
        {

            using var response = await GetRange(Range);

            Assert.That(response.StatusCode,                         Is.EqualTo(HttpStatusCode.PartialContent));
            Assert.That(response.Content.Headers.ContentRange?.Unit, Is.EqualTo("bytes"));
            Assert.That(response.Content.Headers.ContentRange?.From, Is.EqualTo(First));
            Assert.That(response.Content.Headers.ContentRange?.To,   Is.EqualTo(Last));
            Assert.That(response.Content.Headers.ContentRange?.Length, Is.EqualTo(Length));
            Assert.That(response.Content.Headers.ContentLength,      Is.EqualTo(Last - First + 1));
            Assert.That(await response.Content.ReadAsByteArrayAsync(), Is.EqualTo(Slice(First, Last)));

        }

        [TestCase("bytes=65536-",   TestName = "{m}(first-pos at the end)")]
        [TestCase("bytes=70000-70010", TestName = "{m}(wholly beyond the end)")]
        [Description("RFC 9110 §15.5.17: an unsatisfiable range is 416, and a server SHOULD send Content-Range 'bytes */complete-length' with it.")]
        public async Task UnsatisfiableRange_Is416_WithUnsatisfiedRange(String Range)
        {

            using var response = await GetRange(Range);

            Assert.That(response.StatusCode,                           Is.EqualTo(HttpStatusCode.RequestedRangeNotSatisfiable));
            Assert.That(response.Content.Headers.ContentRange?.HasRange, Is.False);
            Assert.That(response.Content.Headers.ContentRange?.Length, Is.EqualTo(Length));

        }

        [Test(Description = "RFC 9110 §14.2: a server MUST ignore a Range field with a range unit it does not understand - 200 and the whole file.")]
        public async Task UnknownRangeUnit_IsIgnored()
        {

            using var response = await GetRange("lines=1-2");

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await response.Content.ReadAsByteArrayAsync(), Is.EqualTo(Scenario.Numbers));

        }

        [Test(Description = "RFC 9110 §14.2: with several ranges a server answers all of them (206 multipart/byteranges, or one part that covers them all) or ignores Range (200, the whole file) - never just the first of them.")]
        public async Task SeveralRanges_AreAllAnswered_OrIgnored()
        {

            using var response = await GetRange("bytes=0-1,100-101");

            if (response.StatusCode == HttpStatusCode.OK)
            {
                Assert.That(await response.Content.ReadAsByteArrayAsync(), Is.EqualTo(Scenario.Numbers));
                return;
            }

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.PartialContent));

            if (response.Content.Headers.ContentType?.MediaType == "multipart/byteranges")
                return;

            var range = response.Content.Headers.ContentRange!;
            Assert.That(range.From <= 0 && range.To >= 101, Is.True, $"one part must cover both ranges, not {range}");

        }

        [Test(Description = "RFC 9110 §13.1.5: If-Range with the current entity tag gives the range.")]
        public async Task IfRange_WithTheCurrentETag_GivesTheRange()
        {

            var etag = await CurrentETag();

            Assume.That(etag.IsWeak, Is.False, "If-Range needs a strong validator (RFC 9110 §13.1.5)");

            using var response = await GetRange("bytes=0-9", request => request.Headers.TryAddWithoutValidation("If-Range", etag.ToString()));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.PartialContent));

        }

        [Test(Description = "RFC 9110 §13.1.5: If-Range with an entity tag that does not match gives the whole file with 200.")]
        public async Task IfRange_WithAnotherETag_GivesTheWholeFile()
        {

            using var response = await GetRange("bytes=0-9", request => request.Headers.TryAddWithoutValidation("If-Range", "\"not-the-current-version\""));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await response.Content.ReadAsByteArrayAsync(), Is.EqualTo(Scenario.Numbers));

        }

        [Test(Description = "RFC 9110 §14.1.2: a zero-length file has no satisfiable range of the form first-pos - it is never 206 for bytes=0-.")]
        public async Task EmptyFile_IsNever206()
        {

            using var alice    = Target.Basic(Alice);
            using var response = await alice.Get("/shared/empty.txt", request => request.Headers.TryAddWithoutValidation("Range", "bytes=0-"));

            Assert.That(Code(response), Is.AnyOf(200, 416));

        }

        private async Task<EntityTagHeaderValue> CurrentETag()
        {
            using var alice = Target.Basic(Alice);
            using var head  = await alice.Head(Path);
            return head.Headers.ETag ?? throw new AssertionException("no ETag on HEAD " + Path);
        }

    }

}
