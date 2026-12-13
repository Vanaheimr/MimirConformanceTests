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

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance.HttpApi.Tests
{

    /// <summary>
    /// What keeps a browser safe (Mimir README): requests from another site
    /// that change something are refused; files are shown only where that runs
    /// nothing, always sandboxed; HSTS over TLS only (RFC 6797); downloads
    /// named per RFC 6266 and RFC 8187.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.Selected))]
    public sealed class BrowserSafetyTests(String TargetName) : TargetTestBase(TargetName)
    {

        [TestCase("Sec-Fetch-Site", "cross-site",              TestName = "{m}(Sec-Fetch-Site: cross-site)")]
        [TestCase("Origin",         "https://evil.example",    TestName = "{m}(Origin of another site)")]
        [Description("Mimir README: a request that changes something is refused when a browser says it comes from another site (Sec-Fetch-Site, Origin) - with a session cookie, and nothing is changed.")]
        public async Task CrossSiteChange_WithSession_IsRefused(String Header, String Value)
        {

            var (client, _) = await SignIn(Alice);

            using (client)
            {

                var path = "/shared/" + Unique("csrf", "");

                using (var response = await client.Send(HttpMethod.Post, MimirApi.Folders(path), request => request.Headers.TryAddWithoutValidation(Header, Value)))
                    Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

                using (var list = await client.GetAsync(MimirApi.List(path)))
                    Assert.That(list.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "nothing was made");

            }

        }

        [Test(Description = "Mimir README: the same request from the same site goes through.")]
        public async Task SameSiteChange_WithSession_GoesThrough()
        {

            var (client, _) = await SignIn(Alice);

            using (client)
            {

                var origin = Target.HttpBase.GetLeftPart(UriPartial.Authority);

                using var response = await client.Send(HttpMethod.Post, MimirApi.Folders("/shared/" + Unique("same-site", "")), request => {
                                                           request.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "same-origin");
                                                           request.Headers.TryAddWithoutValidation("Origin", origin);
                                                       });

                Assert.That(Code(response), Is.AnyOf(200, 201));

            }

        }

        [TestCase("/shared/page.html",   TestName = "{m}(HTML)")]
        [TestCase("/shared/drawing.svg", TestName = "{m}(SVG with a script)")]
        [Description("Mimir README: files are shown in the browser only where that runs nothing - everything else is a download (Content-Disposition: attachment, RFC 6266). An SVG is a picture that runs scripts.")]
        public async Task ActiveContent_IsADownload(String Path)
        {

            using var alice    = Target.Basic(Alice);
            using var response = await alice.Get(Path);

            Assert.That(response.StatusCode,                                    Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.Content.Headers.ContentDisposition?.DispositionType, Is.EqualTo("attachment"));

        }

        [TestCase("/shared/pixel.png", TestName = "{m}(PNG)")]
        [TestCase("/shared/small.txt", TestName = "{m}(plain text)")]
        [Description("Mimir README: pictures and plain text are shown - and always in a sandbox (CSP sandbox); nosniff keeps a browser from taking a text for a page.")]
        public async Task InertContent_IsShown_Sandboxed_NoSniff(String Path)
        {

            using var alice    = Target.Basic(Alice);
            using var response = await alice.Get(Path);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.Content.Headers.ContentDisposition?.DispositionType ?? "inline", Is.EqualTo("inline"));

            var csp = response.Headers.TryGetValues("Content-Security-Policy", out var policies) ? String.Join(", ", policies) : "";
            Assert.That(csp, Does.Contain("sandbox"));

            Assert.That(response.Headers.TryGetValues("X-Content-Type-Options", out var nosniff) ? nosniff.Single() : null,
                        Is.EqualTo("nosniff").IgnoreCase);

        }

        [Test(Description = "Mimir README: ?download saves rather than shows; RFC 6266 §4.3 and RFC 8187: a name outside ASCII goes into filename* as UTF-8''<percent-encoded>.")]
        public async Task Download_NamesTheFile_InUtf8()
        {

            using var alice    = Target.Basic(Alice);
            using var response = await alice.GetAsync(MimirApi.Files("/shared/ärger.txt") + "?download");

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            var disposition = response.Content.Headers.ContentDisposition;

            Assert.That(disposition?.DispositionType, Is.EqualTo("attachment"));
            Assert.That(disposition?.FileNameStar,    Is.EqualTo("ärger.txt"), "filename* carries the name in UTF-8");

        }

        [Test(Description = "Mimir README: the frontend comes with a strict Content-Security-Policy.")]
        public async Task Frontend_HasAContentSecurityPolicy()
        {

            using var client   = Target.CreateClient();
            using var response = await client.GetAsync("/");

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.Headers.Contains("Content-Security-Policy"), Is.True);

        }

        [Test(Description = "RFC 6797 §7.1, §7.2: Strict-Transport-Security with max-age over TLS, and an HSTS host MUST NOT send it over plain HTTP.")]
        public async Task Hsts_OverTlsOnly()
        {

            using var client = Target.CreateClient();

            foreach (var route in new[] { "/", "/" + MimirApi.Status })
            {

                using var response = await client.GetAsync(route);

                var hsts = response.Headers.TryGetValues("Strict-Transport-Security", out var values) ? values.Single() : null;

                if (!Target.Features.HasFlag(TargetFeatures.Tls))
                    Assert.That(hsts, Is.Null, "over plain HTTP on " + route);

                else if (route == "/")
                {
                    // RFC 6797 asks for the field over secure transport, not on
                    // every response: the page a browser loads first is where it counts.
                    Assert.That(hsts, Is.Not.Null,                    "over TLS on the frontend");
                    Assert.That(hsts, Does.Contain("max-age=").IgnoreCase);
                }

            }

        }

    }

}
