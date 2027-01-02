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
using System.Text.Json;
using System.Globalization;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.CrossProtocol.Tests
{

    /// <summary>
    /// L3 of PLAN §4.4: one virtual file system behind every protocol - what
    /// one protocol writes, another reads as it was written. The JSON API and
    /// WebDAV, and SFTP in <see cref="SftpAndWebDavTests"/>.
    /// </summary>
    public abstract class CrossProtocolTestBase(String TargetName) : TargetTestBase(TargetName)
    {

        [SetUp]
        public void RequireWebDav()
            => Require(TargetFeatures.WebDav1);


        #region The API's view

        /// <summary>
        /// The entry of a path as GET list/{path} gives it.
        /// </summary>
        protected static async Task<JsonElement> ApiEntry(HttpClient Client, String VirtualPath)
        {

            using var response = await Client.GetAsync(MimirApi.List(VirtualPath));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"GET {MimirApi.List(VirtualPath)}");

            using var json = await MimirApi.Json(response);

            return json.RootElement.GetProperty("entry").Clone();

        }

        /// <summary>
        /// A file as GET files/{path} sends it: content, ETag, Last-Modified.
        /// </summary>
        protected static async Task<(Byte[] Content, String ETag, DateTimeOffset LastModified)> ApiFile(HttpClient Client, String VirtualPath)
        {

            using var response = await Client.Get(VirtualPath);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"GET {MimirApi.Files(VirtualPath)}");

            return (await response.Content.ReadAsByteArrayAsync(),
                    response.Headers.ETag?.ToString()         ?? throw new AssertionException("the API sends no ETag"),
                    response.Content.Headers.LastModified     ?? throw new AssertionException("the API sends no Last-Modified"));

        }

        protected static async Task<HttpStatusCode> ApiStatus(HttpClient Client, String VirtualPath)
        {
            using var response = await Client.Get(VirtualPath);
            return response.StatusCode;
        }

        protected static async Task ApiPut(HttpClient Client, String VirtualPath, Byte[] Content)
        {
            using var response = await Client.Put(VirtualPath, Content);
            Assert.That(response.IsSuccessStatusCode, Is.True, $"PUT {MimirApi.Files(VirtualPath)}: {(Int32) response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        }

        #endregion

        #region WebDAV's view

        /// <summary>
        /// A file as GET below /dav sends it: content, ETag, Last-Modified.
        /// </summary>
        protected static async Task<(Byte[] Content, String ETag, DateTimeOffset LastModified)> DavFile(HttpClient Client, String VirtualPath)
        {

            using var response = await Client.GetAsync(MimirDav.Route(VirtualPath));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"GET /dav{VirtualPath}");

            return (await response.Content.ReadAsByteArrayAsync(),
                    response.Headers.ETag?.ToString()         ?? throw new AssertionException("WebDAV's GET sends no ETag"),
                    response.Content.Headers.LastModified     ?? throw new AssertionException("WebDAV's GET sends no Last-Modified"));

        }

        /// <summary>
        /// The live properties of a file or folder, PROPFIND Depth 0.
        /// </summary>
        protected static async Task<(Int64? Length, String? ETag, DateTimeOffset LastModified, Boolean Collection)> DavProperties(HttpClient Client, String VirtualPath, Boolean Collection = false)
        {

            var answer = await Client.PropFind(VirtualPath, Collection, "0");

            Assert.That(answer.Code, Is.EqualTo(207), answer.ToString());

            var href     = MimirDav.Href(VirtualPath, Collection);
            var length   = answer.Property(href, MimirDav.DAV + "getcontentlength")?.Value;
            var etag     = answer.Property(href, MimirDav.DAV + "getetag")?.Value;
            var modified = answer.Property(href, MimirDav.DAV + "getlastmodified")?.Value
                               ?? throw new AssertionException("no DAV:getlastmodified: " + answer);
            var type     = answer.Property(href, MimirDav.DAV + "resourcetype");

            return (length is null ? null : Int64.Parse(length, CultureInfo.InvariantCulture),
                    etag,
                    DateTimeOffset.ParseExact(modified, "r", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal),
                    type?.Element(MimirDav.DAV + "collection") is not null);

        }

        protected static async Task<Int32> DavStatus(HttpClient Client, String VirtualPath, Boolean Collection = false)
            => (await Client.PropFind(VirtualPath, Collection, "0", MimirDav.DAV + "resourcetype")).Code;

        protected static async Task DavPutOk(HttpClient Client, String VirtualPath, Byte[] Content)
        {
            var status = await Client.DavPut(VirtualPath, Content);
            Assert.That(status, Is.EqualTo(HttpStatusCode.Created).Or.EqualTo(HttpStatusCode.NoContent), $"PUT /dav{VirtualPath}");
        }

        #endregion

        /// <summary>
        /// A time to the whole second, as HTTP dates carry it (RFC 9110 §5.6.7).
        /// </summary>
        protected static DateTimeOffset Seconds(DateTimeOffset Time)
            => new (Time.UtcTicks - Time.UtcTicks % TimeSpan.TicksPerSecond, TimeSpan.Zero);

        protected static DateTimeOffset ModifiedOf(JsonElement Entry)
            => DateTimeOffset.Parse(Entry.GetProperty("modified").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    }

}
