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
using System.Xml.Linq;
using System.Net.Http.Headers;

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


        #region Requests and answers

        /// <summary>
        /// The DAV: namespace of RFC 4918.
        /// </summary>
        public static readonly XNamespace DAV        = "DAV:";

        /// <summary>
        /// Mimir's own namespace, of the message in a DAV:error.
        /// </summary>
        public static readonly XNamespace Own        = "urn:vanaheimr:mimir";

        /// <summary>
        /// Windows' namespace, of Win32LastModifiedTime and its siblings.
        /// </summary>
        public static readonly XNamespace Microsoft  = "urn:schemas-microsoft-com:";

        /// <summary>
        /// The href of a path as Mimir gives it in a multistatus: below /dav,
        /// each segment percent-encoded, a collection with a trailing slash.
        /// </summary>
        public static String Href(String VirtualPath, Boolean Collection = false)
            => "/" + Route(VirtualPath, Collection || VirtualPath.Trim('/').Length == 0);

        /// <summary>
        /// Any WebDAV request, with an XML body where one is given, and headers
        /// sent as they are (If, Destination, Depth ... are not for HttpClient
        /// to check).
        /// </summary>
        public static async Task<DavAnswer> Dav(this HttpClient                      Client,
                                                String                               Method,
                                                String                               Route,
                                                String?                              Body     = null,
                                                params (String Name, String Value)[] Headers)
        {

            var request = new HttpRequestMessage(new HttpMethod(Method), Route);

            if (Body is not null)
                request.Content = new StringContent(Body, Encoding.UTF8, "application/xml");

            foreach (var (name, value) in Headers)
                request.Headers.TryAddWithoutValidation(name, value);

            using var response = await Client.SendAsync(request);

            return new DavAnswer(Method + " " + Route,
                                 response.StatusCode,
                                 response.Headers,
                                 response.Content.Headers,
                                 await response.Content.ReadAsStringAsync());

        }

        /// <summary>
        /// PROPFIND (RFC 4918 §9.1) of the properties named, or DAV:allprop
        /// where none is; Depth null sends no Depth header at all.
        /// </summary>
        public static Task<DavAnswer> PropFind(this HttpClient  Client,
                                               String           VirtualPath,
                                               Boolean          Collection  = false,
                                               String?          Depth       = "0",
                                               params XName[]   Properties)
        {

            var body = Properties.Length == 0
                           ? """<?xml version="1.0" encoding="utf-8"?><D:propfind xmlns:D="DAV:"><D:allprop/></D:propfind>"""
                           : new XDocument(new XElement(DAV + "propfind",
                                               new XElement(DAV + "prop", Properties.Select(name => new XElement(name))))).ToString();

            return Client.Dav("PROPFIND", Route(VirtualPath, Collection), body, Depth is null ? [] : [ ("Depth", Depth) ]);

        }

        /// <summary>
        /// PROPPATCH (RFC 4918 §9.2), setting the properties given.
        /// </summary>
        public static Task<DavAnswer> PropPatch(this HttpClient Client, String VirtualPath, params XElement[] Set)

            => Client.Dav("PROPPATCH",
                          Route(VirtualPath),
                          new XDocument(new XElement(DAV + "propertyupdate",
                                            new XAttribute(XNamespace.Xmlns + "Z", Microsoft.NamespaceName),
                                            new XElement(DAV + "set",
                                                new XElement(DAV + "prop", Set)))).ToString());

        /// <summary>
        /// The absolute URL of a path below /dav, for a Destination header or
        /// a tagged list of an If header.
        /// </summary>
        public static String Url(this IMimirTarget Target, String VirtualPath, Boolean Collection = false)
            => new Uri(Target.HttpBase, Route(VirtualPath, Collection)).AbsoluteUri;

        #endregion

    }

    /// <summary>
    /// A WebDAV answer, read whole.
    /// </summary>
    public sealed record DavAnswer(String               Request,
                                   HttpStatusCode       Status,
                                   HttpResponseHeaders  Headers,
                                   HttpContentHeaders   ContentHeaders,
                                   String               Text)
    {

        public Int32 Code
            => (Int32) Status;

        /// <summary>
        /// A header of the answer, response or content, or null.
        /// </summary>
        public String? Header(String Name)

            => Headers.TryGetValues(Name, out var values) || ContentHeaders.TryGetValues(Name, out values)
                   ? String.Join(", ", values)
                   : null;

        public XDocument Xml
            => XDocument.Parse(Text);

        /// <summary>
        /// The DAV:response of a multistatus for an href.
        /// </summary>
        public XElement? ResponseFor(String Href)

            => Xml.Root?.Elements(MimirDav.DAV + "response").
                         FirstOrDefault(response => response.Element(MimirDav.DAV + "href")?.Value == Href);

        /// <summary>
        /// The hrefs of a multistatus, in the order they came.
        /// </summary>
        public IReadOnlyList<String> Hrefs
            => [ .. Xml.Root!.Elements(MimirDav.DAV + "response").Select(response => response.Element(MimirDav.DAV + "href")!.Value) ];

        /// <summary>
        /// A property of an href, from the propstat of the status given.
        /// </summary>
        public XElement? Property(String Href, XName Name, Int32 Status = 200)

            => ResponseFor(Href)?.Elements(MimirDav.DAV + "propstat").
                                  Where (propstat => StatusOf(propstat) == Status).
                                  SelectMany(propstat => propstat.Element(MimirDav.DAV + "prop")?.Elements(Name) ?? []).
                                  FirstOrDefault();

        /// <summary>
        /// The status of each property of an href, as its propstats give it.
        /// </summary>
        public IReadOnlyDictionary<XName, Int32> PropertyStatus(String Href)

            => (ResponseFor(Href)?.Elements(MimirDav.DAV + "propstat") ?? []).
                   SelectMany(propstat => (propstat.Element(MimirDav.DAV + "prop")?.Elements() ?? []).Select(property => (property.Name, Status: StatusOf(propstat)))).
                   ToDictionary(pair => pair.Name, pair => pair.Status);

        /// <summary>
        /// The precondition of a DAV:error body (RFC 4918 §16), such as
        /// DAV:propfind-finite-depth; null where there is none.
        /// </summary>
        public XName? Condition

            => Xml.Root is XElement { Name: var name } root && name == MimirDav.DAV + "error"
                   ? root.Elements().FirstOrDefault(element => element.Name.Namespace == MimirDav.DAV)?.Name
                   : null;

        /// <summary>
        /// The message of Mimir's DAV:error body.
        /// </summary>
        public String? Message
            => Xml.Root?.Element(MimirDav.Own + "message")?.Value;

        private static Int32 StatusOf(XElement PropStat)

            => Int32.Parse(PropStat.Element(MimirDav.DAV + "status")!.Value.Split(' ')[1]);

        public override String ToString()
            => $"{Request} -> {Code}: {Text}";

    }

}
