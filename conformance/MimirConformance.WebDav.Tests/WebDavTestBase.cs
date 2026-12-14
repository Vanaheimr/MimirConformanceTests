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
using System.Text;
using System.Globalization;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.WebDav.Tests
{

    /// <summary>
    /// Own probes of Mimir's WebDAV below /dav (Mimir README, "WebDAV"), from
    /// RFC 4918 and what the README promises beyond it. Everything here is
    /// done over WebDAV alone; what WebDAV and the JSON API see of each other
    /// is in MimirConformance.CrossProtocol.Tests.
    /// </summary>
    public abstract class WebDavTestBase(String TargetName) : TargetTestBase(TargetName)
    {

        protected static readonly Byte[] Before  = Encoding.UTF8.GetBytes("before\n");
        protected static readonly Byte[] After   = Encoding.UTF8.GetBytes("after, and longer\n");

        [SetUp]
        public void RequireWebDav()
            => Require(TargetFeatures.WebDav1);

        /// <summary>
        /// A file put there over WebDAV: 201 where nothing was, 204 over a file.
        /// </summary>
        protected static async Task Seed(HttpClient Client, String VirtualPath, Byte[]? Content = null)
        {
            var status = await Client.DavPut(VirtualPath, Content ?? Before);
            Assert.That(status, Is.EqualTo(HttpStatusCode.Created).Or.EqualTo(HttpStatusCode.NoContent), $"PUT /dav{VirtualPath} to set the test up");
        }

        /// <summary>
        /// A directory made over WebDAV (MKCOL, 201).
        /// </summary>
        protected static async Task Collection(HttpClient Client, String VirtualPath)
        {
            var answer = await Client.Dav("MKCOL", MimirDav.Route(VirtualPath, Collection: true));
            Assert.That(answer.Code, Is.EqualTo(201), $"MKCOL to set the test up: {answer}");
        }

        /// <summary>
        /// What GET over WebDAV gives of a file, or null for 404.
        /// </summary>
        protected static async Task<Byte[]?> ContentOf(HttpClient Client, String VirtualPath)
        {

            using var response = await Client.GetAsync(MimirDav.Route(VirtualPath));

            if (response.StatusCode == HttpStatusCode.NotFound)
                return null;

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"GET /dav{VirtualPath}");

            return await response.Content.ReadAsByteArrayAsync();

        }

        /// <summary>
        /// Whether there is something at the path, as PROPFIND Depth 0 says.
        /// </summary>
        protected static async Task<Boolean> Exists(HttpClient Client, String VirtualPath, Boolean Collection = false)
        {

            var answer = await Client.PropFind(VirtualPath, Collection, "0", MimirDav.DAV + "resourcetype");

            Assert.That(answer.Code, Is.EqualTo(207).Or.EqualTo(404), answer.ToString());

            return answer.Code == 207;

        }

        /// <summary>
        /// The DAV:getetag of a file.
        /// </summary>
        protected static async Task<String> ETagOf(HttpClient Client, String VirtualPath)
        {
            var answer = await Client.PropFind(VirtualPath, Properties: MimirDav.DAV + "getetag");
            Assert.That(answer.Code, Is.EqualTo(207), answer.ToString());
            return answer.Property(MimirDav.Href(VirtualPath), MimirDav.DAV + "getetag")?.Value
                       ?? throw new AssertionException("no DAV:getetag: " + answer);
        }

        /// <summary>
        /// The DAV:getlastmodified of a path (RFC 1123, whole seconds).
        /// </summary>
        protected static async Task<DateTimeOffset> LastModifiedOf(HttpClient Client, String VirtualPath, Boolean Collection = false)
        {

            var answer = await Client.PropFind(VirtualPath, Collection, "0", MimirDav.DAV + "getlastmodified");
            Assert.That(answer.Code, Is.EqualTo(207), answer.ToString());

            var text = answer.Property(MimirDav.Href(VirtualPath, Collection), MimirDav.DAV + "getlastmodified")?.Value
                           ?? throw new AssertionException("no DAV:getlastmodified: " + answer);

            return DateTimeOffset.ParseExact(text, "r", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

        }

        /// <summary>
        /// The Destination header of COPY and MOVE: the absolute URL of the path.
        /// </summary>
        protected (String, String) Destination(String VirtualPath, Boolean Collection = false)
            => ("Destination", Target.Url(VirtualPath, Collection));

        /// <summary>
        /// The answer has the status, and Mimir's DAV:error body with a message.
        /// </summary>
        protected static void AssertError(DavAnswer Answer, Int32 Status, String What)
        {

            Assert.That(Answer.Code, Is.EqualTo(Status), $"{What}: {Answer}");
            Assert.That(Answer.Xml.Root?.Name, Is.EqualTo(MimirDav.DAV + "error"), $"{What}: a DAV:error body (RFC 4918 §8.7)");
            Assert.That(Answer.Message, Is.Not.Null.And.Not.Empty, $"{What}: Mimir's message in the DAV:error");

        }

    }

}
