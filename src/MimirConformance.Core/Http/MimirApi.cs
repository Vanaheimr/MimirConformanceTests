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
using System.Text.Json;

using NUnit.Framework;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// Mimir's HTTP API as its README describes it - nothing taken from the
    /// code under test.
    /// </summary>
    public static class MimirApi
    {

        #region Routes

        /// <summary>
        /// "a path after a route is a path of the virtual file system as the
        /// login sees it, each segment percent-encoded on its own".
        /// </summary>
        public static String Encode(String VirtualPath)

            => String.Concat(VirtualPath.Split('/', StringSplitOptions.RemoveEmptyEntries).
                                         Select(segment => "/" + Uri.EscapeDataString(segment)));

        public static String Status                     => "api/v1/status";
        public static String Session                    => "api/v1/session";
        public static String Move                       => "api/v1/move";
        public static String List   (String Path)       => "api/v1/list"    + Encode(Path);
        public static String Files  (String Path)       => "api/v1/files"   + Encode(Path);
        public static String Folders(String Path)       => "api/v1/folders" + Encode(Path);

        #endregion


        #region Clients

        /// <summary>
        /// A client that sends a login with every request, as HTTP Basic
        /// (RFC 7617) - how "clients that are no browser" sign in.
        /// </summary>
        public static HttpClient Basic(this IMimirTarget Target, String Login, String Password)
        {

            var client = Target.CreateClient();

            client.DefaultRequestHeaders.Authorization = BasicCredentials(Login, Password);

            return client;

        }

        public static HttpClient Basic(this IMimirTarget Target, ScenarioLogin Login)
            => Target.Basic(Login.Login, Login.Password);

        public static AuthenticationHeaderValue BasicCredentials(String Login, String Password)
            => new ("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Login}:{Password}")));

        #endregion


        #region Requests

        public static Task<HttpResponseMessage> Put(this HttpClient Client, String VirtualPath, Byte[] Content, Action<HttpRequestMessage>? Decorate = null)
        {
            var request = new HttpRequestMessage(HttpMethod.Put, Files(VirtualPath)) { Content = new ByteArrayContent(Content) };
            Decorate?.Invoke(request);
            return Client.SendAsync(request);
        }

        public static Task<HttpResponseMessage> Get(this HttpClient Client, String VirtualPath, Action<HttpRequestMessage>? Decorate = null)
            => Client.Send(HttpMethod.Get, Files(VirtualPath), Decorate);

        public static Task<HttpResponseMessage> Head(this HttpClient Client, String VirtualPath, Action<HttpRequestMessage>? Decorate = null)
            => Client.Send(HttpMethod.Head, Files(VirtualPath), Decorate);

        public static Task<HttpResponseMessage> Send(this HttpClient Client, HttpMethod Method, String Route, Action<HttpRequestMessage>? Decorate = null)
        {
            var request = new HttpRequestMessage(Method, Route);
            Decorate?.Invoke(request);
            return Client.SendAsync(request);
        }

        public static Task<HttpResponseMessage> PostJson(this HttpClient Client, String Route, Object Body, Action<HttpRequestMessage>? Decorate = null)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, Route) {
                              Content = new StringContent(JsonSerializer.Serialize(Body), Encoding.UTF8, "application/json")
                          };
            Decorate?.Invoke(request);
            return Client.SendAsync(request);
        }

        /// <summary>
        /// The names in a directory, as GET list/{path} gives them.
        /// </summary>
        public static async Task<IReadOnlyList<String>> Names(this HttpClient Client, String VirtualPath)
        {

            using var response = await Client.GetAsync(List(VirtualPath));

            if (response.StatusCode != HttpStatusCode.OK)
                throw new AssertionException($"GET {List(VirtualPath)} answered {(Int32) response.StatusCode}, not 200.");

            using var json = await Json(response);

            return [ .. EntriesOf(json.RootElement).Select(entry => entry.GetProperty("name").GetString()!).Order(StringComparer.Ordinal) ];

        }

        /// <summary>
        /// The entries of a listing. The README does not name the property that
        /// holds them; the common names are tried, in this order.
        /// </summary>
        public static IEnumerable<JsonElement> EntriesOf(JsonElement Listing)
        {

            foreach (var property in new[] { "entries", "children", "items", "files" })
                if (Listing.TryGetProperty(property, out var entries) && entries.ValueKind == JsonValueKind.Array)
                    return entries.EnumerateArray().ToArray();

            throw new AssertionException("A listing without an array of entries: " + Listing.GetRawText());

        }

        public static async Task<JsonDocument> Json(HttpResponseMessage Response)
            => JsonDocument.Parse(await Response.Content.ReadAsStringAsync());

        #endregion

    }

}
