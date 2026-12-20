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

using System.Text;
using System.Text.Json;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.Http.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// L1 with REDbot (github.com/mnot/redbot, in ~/libs/redbot/.venv), the
    /// HTTP linter: a resource of each kind - the frontend, the JSON API, a
    /// download over the API and over WebDAV, an error - checked from Linux
    /// with REDbot's own requests and its active checks (a range, If-None-Match,
    /// If-Modified-Since, gzip). tools/redbot-json.py runs it with a login
    /// where one is needed, and gives its notes as JSON; the tests match them
    /// by their ids (httplint's note classes), not by their wording.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithWebDav))]
    [Category(TestCategories.WSL)]
    public sealed partial class RedbotTests(String TargetName) : LinuxPeerFixture(TargetName)
    {

        private const String Python = "$HOME/libs/redbot/.venv/bin/python";

        protected override Task<String?> WhyNotReady()
            => UnlessInLinux($"\"{Python}\" -I -c 'import redbot'",
                             "REDbot is not installed in ~/libs/redbot/.venv - in Linux run: tools/clone-externals.sh redbot && tools/build-redbot.sh");


        #region The resources

        /// <summary>
        /// A resource REDbot checks: where, as whom (null: without a login),
        /// and the status it is to answer with.
        /// </summary>
        public sealed record Resource(String Name, String Path, Boolean WithLogin, Int32 Status)
        {
            public override String ToString()
                => Name;
        }

        /// <summary>
        /// The frontend's script has a name with a hash of its content; it is
        /// read from the page. Stands for every resource of the bundle.
        /// </summary>
        private const String FrontendScript = "{frontend script}";

        public static readonly Resource[] Everything = [
            new ("frontend page",            "",                                        false, 200),
            new ("frontend script",          FrontendScript,                            false, 200),
            new ("frontend icon",            "favicon.svg",                             false, 200),
            new ("API status",               MimirApi.Status,                           false, 200),
            new ("API session, no login",    MimirApi.Session,                          false, 401),
            new ("API listing",              MimirApi.List ("/shared"),                 true,  200),
            new ("API text file",            MimirApi.Files("/shared/small.txt"),       true,  200),
            new ("API binary file",          MimirApi.Files("/shared/numbers.bin"),     true,  200),
            new ("API HTML file",            MimirApi.Files("/shared/page.html"),       true,  200),
            new ("API file, no login",       MimirApi.Files("/shared/small.txt"),       false, 401),
            new ("API missing file",         MimirApi.Files("/shared/missing.txt"),     true,  404),
            new ("WebDAV text file",         "dav/shared/small.txt",                    true,  200),
            new ("WebDAV binary file",       "dav/shared/numbers.bin",                  true,  200),
            new ("WebDAV collection",        "dav/shared/",                             true,  200)
        ];

        public static IEnumerable<Resource> Downloads
            => Everything.Where(resource => resource.Name.EndsWith(" file") && resource.Status == 200);

        public static IEnumerable<Resource> WithLogin
            => Everything.Where(resource => resource.WithLogin || resource.Status == 401);

        public static IEnumerable<Resource> Frontend
            => Everything.Where(resource => resource.Name.StartsWith("frontend"));

        #endregion

        #region Running REDbot

        public sealed record Note(String Id, String Level, String Category, String Summary, Note[] Subnotes)
        {

            public IEnumerable<Note> AndBelow
                => Subnotes.SelectMany(note => note.AndBelow).Prepend(this);

            public override String ToString()
                => $"{Level} {Id}: {Summary}";

        }

        public sealed record Report(String? Status, String[][] Headers, String? Fetch_Error, Note[] Notes)
        {

            public IEnumerable<Note> AllNotes
                => Notes.SelectMany(note => note.AndBelow);

            public IEnumerable<String> Header(String Name)
                => Headers.Where(header => header[0].Equals(Name, StringComparison.OrdinalIgnoreCase)).Select(header => header[1]);

            public Boolean Has(String Id)
                => AllNotes.Any(note => note.Id == Id);

            public String Text { get; init; } = "";

            public override String ToString()
                => Text;

        }

        private static readonly JsonSerializerOptions json = new() { PropertyNameCaseInsensitive = true };

        private readonly ConcurrentDictionary<Resource, Task<Report>> reports = new();

        [GeneratedRegex("src=\"/(?<path>assets/[^\"]+\\.js)\"")]
        private static partial Regex ScriptOf();

        private async Task<String> PathOf(Resource Resource)
        {

            if (Resource.Path != FrontendScript)
                return Resource.Path;

            using var client = Target.CreateClient();
            var page  = await client.GetStringAsync(Target.HttpBase);
            var match = ScriptOf().Match(page);

            Assert.That(match.Success, Is.True, "the frontend page names no script:\n" + page);

            return match.Groups["path"].Value;

        }

        /// <summary>
        /// What REDbot says about a resource - checked once per fixture.
        /// </summary>
        private Task<Report> Redbot(Resource Resource)
            => reports.GetOrAdd(Resource, async resource => {

                   var url   = new Uri(Target.HttpBase, await PathOf(resource)).ToString();
                   var login = resource.WithLogin
                                   ? " " + LinuxPeer.Quote("Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(Scenario.Alice.Login + ":" + Scenario.Alice.Password)))
                                   : "";

                   var stdout = await Linux($"\"{Python}\" -I {LinuxPeer.Quote(Repository + "/tools/redbot-json.py")} {LinuxPeer.Quote(url)}{login}", TimeSpan.FromMinutes(3));

                   return JsonSerializer.Deserialize<Report>(stdout, json)! with { Text = $"--- REDbot on {url} ---\n{stdout}" };

               });

        /// <summary>
        /// The resource, checked by REDbot, answered with the status it is to.
        /// </summary>
        private async Task<Report> Checked(Resource Resource)
        {

            var report = await Redbot(Resource);

            Assert.That(report.Fetch_Error, Is.Null,                         report.ToString());
            Assert.That(report.Status,      Is.EqualTo(Resource.Status.ToString()), report.ToString());

            return report;

        }

        #endregion


        #region Nothing bad

        /// <summary>
        /// httplint warns of 'unsafe-inline' in any directive, and calls it
        /// "Inline scripts are allowed" - a download's policy has it in
        /// style-src alone, under "sandbox" and "default-src 'none'", where no
        /// script runs at all.
        /// </summary>
        private static Boolean OnlyInlineStyles(Report Report)
            => Report.Header("Content-Security-Policy").All(policy =>
                   policy.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).
                          Where (directive => directive.Contains("'unsafe-inline'", StringComparison.OrdinalIgnoreCase)).
                          All   (directive => directive.StartsWith("style-src ", StringComparison.OrdinalIgnoreCase)));

        [Test(Description = "REDbot finds nothing bad in any resource, and warns of nothing but two things that are not wrong: 'unsafe-inline' in a download's style-src (httplint calls it inline scripts; the policy forbids every script), and \"Cache-Control: public\" on the frontend's bundle, which REDbot thinks unnecessary (RFC 9111 §5.2.2.9 allows it).")]
        public async Task NothingBad([ValueSource(nameof(Everything))] Resource Resource)
        {

            var report = await Checked(Resource);

            var bad    = report.AllNotes.Where(note => note.Level == "bad").ToArray();
            var warned = report.AllNotes.Where(note => note.Level == "warning").
                                         Where(note => !(note.Id == "CSP_UNSAFE_INLINE"        && OnlyInlineStyles(report))).
                                         Where(note => !(note.Id == "STORE_PUBLIC_UNNECESSARY" && Resource.Name.StartsWith("frontend"))).
                                         ToArray();

            Assert.Multiple(() => {
                Assert.That(bad,    Is.Empty, report.ToString());
                Assert.That(warned, Is.Empty, report.ToString());
            });

        }

        [Test(Description = "RFC 9110 §8.6: every response's Content-Length is the length of its content - REDbot counts.")]
        public async Task ContentLength_IsCorrect([ValueSource(nameof(Everything))] Resource Resource)
        {
            var report = await Checked(Resource);
            Assert.That(report.Has("CL_CORRECT"), Is.True, report.ToString());
        }

        #endregion

        #region Validation and ranges

        [Test(Description = "RFC 9110 §13.1.2 and §13.1.3, §14: a download answers If-None-Match with its entity tag and If-Modified-Since with its time of change with 304, and a range with 206 and the right bytes - over the API and over WebDAV alike.")]
        public async Task Downloads_AreValidated_AndRanged([ValueSource(nameof(Downloads))] Resource Resource)
        {

            var report = await Checked(Resource);

            Assert.Multiple(() => {
                Assert.That(report.Has("INM_304"),       Is.True, report.ToString());
                Assert.That(report.Has("IMS_304"),       Is.True, report.ToString());
                Assert.That(report.Has("RANGE_CORRECT"), Is.True, report.ToString());
            });

        }

        [Test(Description = "RFC 9110 §13.1.2: the frontend answers If-None-Match with 304 - a browser revalidates its page and bundle without fetching them again.")]
        public async Task Frontend_IsValidated([ValueSource(nameof(Frontend))] Resource Resource)
        {
            var report = await Checked(Resource);
            Assert.That(report.Has("INM_304"), Is.True, report.ToString());
        }

        #endregion

        #region Caches

        [Test(Description = "RFC 9111 §3.5 and §5.2.2.7: what a login sees - and what it is refused - is for no shared cache: private or no-store, never storable for all.")]
        public async Task WhatALoginSees_IsForNoSharedCache([ValueSource(nameof(WithLogin))] Resource Resource)
        {

            var report = await Checked(Resource);

            Assert.Multiple(() => {
                Assert.That(report.Has("STORE_PRIVATE_CC") || report.Has("STORE_NO_STORE"), Is.True, report.ToString());
                Assert.That(report.Has("STORE_STORABLE"),                                   Is.False, report.ToString());
            });

        }

        #endregion

        #region Browser security

        [Test(Description = "A download is inert in a browser (Mimir README): \"nosniff\", and a Content Security Policy that puts it in a sandbox - over the API and over WebDAV alike.")]
        public async Task Downloads_AreInert([ValueSource(nameof(Downloads))] Resource Resource)
        {

            var report = await Checked(Resource);

            Assert.Multiple(() => {
                Assert.That(report.Has("CONTENT_TYPE_OPTIONS"),     Is.True, report.ToString());
                Assert.That(report.Has("CONTENT_SECURITY_POLICY"),  Is.True, report.ToString());
                Assert.That(report.Header("Content-Security-Policy").Single(), Does.StartWith("sandbox"), report.ToString());
            });

        }

        [Test(Description = "RFC 6797: over TLS the frontend's responses carry a valid Strict-Transport-Security (§7.1); over plain HTTP no response carries one (§7.2: MUST NOT).")]
        public async Task Hsts_OverTlsOnly([ValueSource(nameof(Everything))] Resource Resource)
        {

            var report = await Checked(Resource);

            if (Target.CertificatePem is null)
                Assert.That(report.Header("Strict-Transport-Security"), Is.Empty, report.ToString());

            else if (Resource.Name.StartsWith("frontend"))
                Assert.That(report.Has("HSTS_VALID"), Is.True, report.ToString());

            else
                Assert.Pass("RFC 6797 §7.1 asks for HSTS on each response over TLS with a SHOULD; Mimir sends it with the frontend, which is where a browser comes first (FINDINGS.md, \"Checked and in order\").");

        }

        #endregion

    }

}
