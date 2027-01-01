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

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.HttpApi.Tests
{

    /// <summary>
    /// Paths and names: what VirtualPath refuses (Mimir README: "the only way a
    /// path gets in, refusing .., device names, trailing dots, control
    /// characters"; "400 for a path that is none"), sent byte for byte so that
    /// no client library tidies them first - and names that have to arrive as
    /// they were sent (RFC 3986 §2.1, UTF-8 percent-encoded).
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.Selected))]
    public sealed class PathAndNameTests(String TargetName) : TargetTestBase(TargetName)
    {

        private Task<RawResponse> RawGet(ScenarioLogin Login, String RequestTarget)

            => RawHttp.Exchange(Target,
                                RawHttp.Head(Target, "GET", RequestTarget,
                                             "Authorization: " + MimirApi.BasicCredentials(Login.Login, Login.Password),
                                             "Connection: close"));


        [TestCase("/api/v1/files/shared/%2E%2E/private/secret.txt",   TestName = "{m}(dot-dot segment, encoded)")]
        [TestCase("/api/v1/files/shared/%2e%2e%2fprivate%2fsecret.txt", TestName = "{m}(dot-dot and slashes inside one segment)")]
        [TestCase("/api/v1/files/shared/folder%2Finner.txt",          TestName = "{m}(slash inside a segment)")]
        [TestCase("/api/v1/files/shared/%2E",                         TestName = "{m}(dot segment, encoded)")]
        [TestCase("/api/v1/files/shared/CON",                         TestName = "{m}(device name CON)")]
        [TestCase("/api/v1/files/shared/lpt1.txt",                    TestName = "{m}(device name LPT1 with an extension)")]
        [TestCase("/api/v1/files/shared/trailing.",                   TestName = "{m}(trailing dot)")]
        [TestCase("/api/v1/files/shared/a%01b.txt",                   TestName = "{m}(control character U+0001)")]
        [TestCase("/api/v1/files/shared/a%00b.txt",                   TestName = "{m}(NUL)")]
        [TestCase("/api/v1/files/shared/a%0Ab.txt",                   TestName = "{m}(line feed)")]
        [Description("Mimir README: VirtualPath refuses these, and the API answers 400 for a path that is none.")]
        public async Task PathThatIsNone_Is400(String RequestTarget)
        {

            var response = await RawGet(Alice, RequestTarget);

            Assert.That(response.StatusCode, Is.EqualTo(400), response.StatusLine);

        }

        [TestCase("/api/v1/files/shared/../private/secret.txt",       TestName = "{m}(literal dot-dot)")]
        [TestCase("/api/v1/files/shared/%2E%2E/private/secret.txt",   TestName = "{m}(encoded dot-dot)")]
        [TestCase("/api/v1/files/shared/..%2Fprivate%2Fsecret.txt",   TestName = "{m}(dot-dot with encoded slashes)")]
        [TestCase("/api/v1/files/shared/..%5Cprivate%5Csecret.txt",   TestName = "{m}(dot-dot with encoded backslashes)")]
        [TestCase("/api/v1/files/shared/..\\private\\secret.txt",     TestName = "{m}(dot-dot with literal backslashes)")]
        [TestCase("/api/v1/files/home/../../private/secret.txt",      TestName = "{m}(out of home)")]
        [Description("Whatever a server makes of dot segments and backslashes, bob - who may not see /private - must not get alice's secret by walking out of a mount he may read.")]
        public async Task Traversal_NeverReachesAnInvisibleMount(String RequestTarget)
        {

            var response = await RawGet(Bob, RequestTarget);

            Assert.That(response.StatusCode, Is.Not.InRange(200, 299), response.StatusLine);

        }


        [TestCase("/api/v1/files/shared/%252E%252E/private/secret.txt",       TestName = "{m}(API, dot-dot)")]
        [TestCase("/api/v1/files/shared/..%252Fprivate%252Fsecret.txt",       TestName = "{m}(API, dot-dot and slashes)")]
        [TestCase("/api/v1/files/shared/%252E%252E%255Cprivate%255Csecret.txt", TestName = "{m}(API, dot-dot and backslashes)")]
        [TestCase("/dav/shared/%252E%252E/private/secret.txt",                TestName = "{m}(WebDAV, dot-dot)")]
        [TestCase("/dav/shared/..%252Fprivate%252Fsecret.txt",                TestName = "{m}(WebDAV, dot-dot and slashes)")]
        [Description("Mimir README: each segment is percent-encoded once. Encoded twice, '..' and '/' are a name that is not there, 404 - and no way out of the mount, not even for alice, who may read /private (FINDINGS X-1: such names were refused before).")]
        public async Task EncodedTwice_IsANameThatIsNotThere(String RequestTarget)
        {

            var root     = RequestTarget[..RequestTarget.IndexOf("/shared/", StringComparison.Ordinal)];
            Assert.That((await RawGet(Alice, root + "/private/secret.txt")).StatusCode, Is.EqualTo(200), "she may read it, by its name");

            var response = await RawGet(Alice, RequestTarget);

            Assert.That(response.StatusCode, Is.EqualTo(404), response.StatusLine);

        }


        [TestCase("a%2Fb.txt",                                          TestName = "{m}(encoded slash)")]
        [TestCase("a%5Cb.txt",                                          TestName = "{m}(encoded backslash)")]
        [TestCase("CON",                                                TestName = "{m}(device name)")]
        [TestCase("trailing.",                                          TestName = "{m}(trailing dot)")]
        [TestCase("a%01b.txt",                                          TestName = "{m}(control character)")]
        [Description("Mimir README: 'Errors are {\"error\": ..., \"message\": ...} with the status code that fits: 400 for a path that is none' - also when the path is refused before it reaches the API.")]
        public async Task PathThatIsNone_Is400_WithTheJsonErrorBody(String EncodedName)
        {

            using var alice    = Target.Basic(Alice);
            using var response = await alice.GetAsync("api/v1/files/shared/" + EncodedName);

            Assert.That(response.StatusCode,     Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await ErrorOf(response), Is.EqualTo("InvalidPath"));

        }


        public static IEnumerable<TestCaseData> PortableNames()
        {
            yield return new TestCaseData("a b.txt")                         .SetName("{m}(space)");
            yield return new TestCaseData("100% sure.txt")                   .SetName("{m}(percent sign)");
            yield return new TestCaseData("#hash.txt")                       .SetName("{m}(number sign)");
            yield return new TestCaseData("semi;colon,comma.txt")            .SetName("{m}(semicolon and comma)");
            yield return new TestCaseData("plus+and=equals&amp.txt")         .SetName("{m}(plus, equals, ampersand)");
            yield return new TestCaseData("brackets[1](2){3}.txt")           .SetName("{m}(brackets)");
            yield return new TestCaseData("it's.txt")                        .SetName("{m}(apostrophe)");
            yield return new TestCaseData(".hidden")                         .SetName("{m}(leading dot)");
            yield return new TestCaseData("文件.txt")                .SetName("{m}(CJK)");
            yield return new TestCaseData("\U0001F4C1 Ordner.txt")           .SetName("{m}(emoji outside the BMP)");
            yield return new TestCaseData("ärger-nfd.txt")             .SetName("{m}(NFD: a and a combining diaeresis)");
            yield return new TestCaseData(new String('ä', 125) + ".txt").SetName("{m}(254 bytes of UTF-8)");
        }

        [TestCaseSource(nameof(PortableNames))]
        [Description("RFC 3986 §2.1 and Mimir README ('each segment percent-encoded on its own'): a name every file system can hold arrives as it was sent - same code points, same normalisation - and lists and reads back under that name.")]
        public async Task PortableName_RoundTrips(String Name)
        {

            using var alice = Target.Basic(Alice);

            var folder = "/shared/" + Unique("names", "");
            using (var mkdir = await alice.Send(HttpMethod.Post, MimirApi.Folders(folder)))
                Assert.That(Code(mkdir), Is.InRange(200, 299));

            using (var put = await alice.Put(folder + "/" + Name, Encoding.UTF8.GetBytes(Name)))
                Assert.That(Code(put), Is.InRange(200, 299), "PUT " + Name);

            Assert.That(await alice.Names(folder), Is.EqualTo(new[] { Name }), "listed under exactly that name");

            using var get = await alice.Get(folder + "/" + Name);
            Assert.That(get.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await get.Content.ReadAsStringAsync(), Is.EqualTo(Name));

        }


        public static IEnumerable<TestCaseData> NonPortableNames()
        {
            yield return new TestCaseData("question?.txt")  .SetName("{m}(question mark)");
            yield return new TestCaseData("star*.txt")      .SetName("{m}(asterisk)");
            yield return new TestCaseData("colon:a.txt")    .SetName("{m}(colon - an NTFS stream)");
            yield return new TestCaseData("pipe|.txt")      .SetName("{m}(vertical bar)");
            yield return new TestCaseData("angle<>.txt")    .SetName("{m}(angle brackets)");
            yield return new TestCaseData("quote\".txt")    .SetName("{m}(double quote)");
            yield return new TestCaseData("back\\slash.txt").SetName("{m}(backslash)");
            yield return new TestCaseData("trailing ")      .SetName("{m}(trailing space)");
        }

        [TestCaseSource(nameof(NonPortableNames))]
        [Description("A name some file system cannot hold is either taken as it is - and then lists and reads back under exactly that name - or refused with 400. It is never stored under another name: on Windows 'colon:a.txt' would write a stream of 'colon', and 'trailing ' would be 'trailing'.")]
        public async Task NonPortableName_IsKeptExactly_OrRefusedWith400(String Name)
        {

            using var alice = Target.Basic(Alice);

            var folder = "/shared/" + Unique("odd", "");
            using (var mkdir = await alice.Send(HttpMethod.Post, MimirApi.Folders(folder)))
                Assert.That(Code(mkdir), Is.InRange(200, 299));

            using var put = await alice.Put(folder + "/" + Name, Encoding.UTF8.GetBytes(Name));

            if (Code(put) == 400)
            {
                Assert.That(await alice.Names(folder), Is.Empty, "refused, and nothing was written under another name");
                return;
            }

            Assert.That(Code(put), Is.InRange(200, 299), "either 2xx or 400");
            Assert.That(await alice.Names(folder), Is.EqualTo(new[] { Name }), "taken - then listed under exactly that name");

            using var get = await alice.Get(folder + "/" + Name);
            Assert.That(await get.Content.ReadAsStringAsync(), Is.EqualTo(Name));

        }

    }

}
