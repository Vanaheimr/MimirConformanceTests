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

using NUnit.Framework;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// Mimir's WebDAV below /dav (Mimir README, "WebDAV") as RFC 4918 has it -
    /// what the suite needs of it to set up a situation, such as a lock; the
    /// WebDAV conformance tests themselves go further.
    /// </summary>
    public static class MimirDav
    {

        /// <summary>
        /// The /dav route of a path of the virtual file system, each segment
        /// percent-encoded on its own - a collection with a trailing slash.
        /// </summary>
        public static String Route(String VirtualPath, Boolean Collection = false)
            => "dav" + MimirApi.Encode(VirtualPath) + (Collection ? "/" : "");

        /// <summary>
        /// An exclusive write lock (RFC 4918 §9.10) of this path, for the login
        /// of the client - Depth 0 or infinity, for the seconds asked for.
        /// Returns the lock token, without the angle brackets of the
        /// Lock-Token header.
        /// </summary>
        public static async Task<String> Lock(this HttpClient  Client,
                                              String           VirtualPath,
                                              Boolean          Collection    = false,
                                              String           Depth         = "0",
                                              Int32?           Seconds       = 600,
                                              Boolean          Shared        = false)
        {

            var request = new HttpRequestMessage(new HttpMethod("LOCK"), Route(VirtualPath, Collection)) {
                              Content = new StringContent($"""
                                                           <?xml version="1.0" encoding="utf-8"?>
                                                           <D:lockinfo xmlns:D="DAV:">
                                                             <D:lockscope><D:{(Shared ? "shared" : "exclusive")}/></D:lockscope>
                                                             <D:locktype><D:write/></D:locktype>
                                                             <D:owner>mimir-conformance</D:owner>
                                                           </D:lockinfo>
                                                           """,
                                                           Encoding.UTF8, "application/xml")
                          };

            request.Headers.Add("Depth", Depth);

            if (Seconds is Int32 seconds)
                request.Headers.Add("Timeout", $"Second-{seconds}");

            using var response = await Client.SendAsync(request);

            var body = await response.Content.ReadAsStringAsync();

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK).Or.EqualTo(HttpStatusCode.Created),
                        $"LOCK {VirtualPath} (Depth {Depth}) is granted: {body}");

            Assert.That(response.Headers.TryGetValues("Lock-Token", out var tokens), Is.True,
                        "RFC 4918 §10.5: a LOCK that makes a lock answers with its Lock-Token");

            return tokens!.First().Trim().TrimStart('<').TrimEnd('>');

        }

        /// <summary>
        /// UNLOCK (RFC 4918 §9.11): 204 when the lock was the client's to end.
        /// </summary>
        public static async Task<HttpStatusCode> Unlock(this HttpClient  Client,
                                                        String           VirtualPath,
                                                        String           Token,
                                                        Boolean          Collection = false)
        {

            var request = new HttpRequestMessage(new HttpMethod("UNLOCK"), Route(VirtualPath, Collection));
            request.Headers.TryAddWithoutValidation("Lock-Token", $"<{Token}>");

            using var response = await Client.SendAsync(request);

            return response.StatusCode;

        }

        /// <summary>
        /// PUT over WebDAV, with the lock token given along in an If header
        /// (RFC 4918 §10.4) where there is one.
        /// </summary>
        public static async Task<HttpStatusCode> DavPut(this HttpClient  Client,
                                                        String           VirtualPath,
                                                        Byte[]           Content,
                                                        String?          Token = null)
        {

            var request = new HttpRequestMessage(HttpMethod.Put, Route(VirtualPath)) { Content = new ByteArrayContent(Content) };

            if (Token is not null)
                request.Headers.TryAddWithoutValidation("If", $"(<{Token}>)");

            using var response = await Client.SendAsync(request);

            return response.StatusCode;

        }

    }

}
