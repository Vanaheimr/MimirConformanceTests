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

using System.Text.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.Security.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// L5 with testssl.sh (github.com/testssl/testssl.sh, in ~/libs/testssl.sh):
    /// the TLS configuration of the HTTPS listener, scanned once per target
    /// from Linux, and each test reading what it needs from the scan's JSON -
    /// by the ids of testssl.sh's findings, not by its wording. The scan trusts
    /// the target's certificate (--add-ca), so that the certificate checks say
    /// something about the certificate served, not about a missing CA; and it
    /// asks for a file of the API with a login (--basicauth), so that the
    /// header checks (BREACH among them) look at a response with content that
    /// is a login's. What the listener offers is what the TLS stack of the
    /// operating system offers within what Hermod allows: Schannel on Windows,
    /// OpenSSL on Linux - a result holds for the platform it was measured on.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithTls))]
    [Category(TestCategories.WSL)]
    public sealed class TestsslTests(String TargetName) : LinuxPeerFixture(TargetName)
    {

        private const String Testssl = "$HOME/libs/testssl.sh/testssl.sh";

        protected override Task<String?> WhyNotReady()
            => UnlessInLinux($"test -x \"{Testssl}\"",
                             "testssl.sh is not in ~/libs/testssl.sh - in Linux run: tools/clone-externals.sh testssl.sh");


        #region The scan

        /// <summary>
        /// One finding of testssl.sh: its id ("TLS1_1", "heartbleed",
        /// "cipherlist_NULL" …), its severity (OK, INFO, LOW, MEDIUM, HIGH,
        /// CRITICAL, WARN) and what it found.
        /// </summary>
        private sealed record Finding(String Id, String Severity, String Text)
        {
            public override String ToString()
                => $"{Id}: {Severity} - {Text}";
        }

        private Dictionary<String, Finding>  findings  = [];
        private String                       output    = "";

        /// <summary>
        /// Runs after the target has started (NUnit runs a base class's
        /// one-time set-up first): the one scan all tests of the fixture read.
        /// </summary>
        [OneTimeSetUp]
        public async Task Scan()
        {

            var url     = new Uri(Target.HttpBase, MimirApi.Files("/shared/small.txt")).ToString();
            var json    = Work + "/testssl.json";
            var login   = Scenario.Alice.Login + ":" + Scenario.Alice.Password;

            var (code, stdout, stderr) = await LinuxPeer.RunAsync(
                                             $"cd {LinuxPeer.Quote(Work)} && timeout 900 \"{Testssl}\" --quiet --color 0 --warnings batch --nodns min " +
                                             $"--add-ca {LinuxPeer.Quote(CertificateFile!)} --basicauth {LinuxPeer.Quote(login)} " +
                                             $"--jsonfile {LinuxPeer.Quote(json)} {LinuxPeer.Quote(url)} 2>&1; echo \"testssl.sh exit code $?\"; " +
                                             $"echo '===== JSON'; cat {LinuxPeer.Quote(json)}",
                                             TimeSpan.FromMinutes(16));

            var parts = stdout.Split("===== JSON", 2);
            output    = parts[0];

            TestContext.Out.WriteLine(output);

            Assert.That(parts, Has.Length.EqualTo(2), $"testssl.sh wrote no JSON\n{stdout}\n{stderr}");

            using var document = JsonDocument.Parse(parts[1]);

            // A finding the scan repeats (per IP, say) is the same for this one address.
            findings = document.RootElement.EnumerateArray().
                                Select (element => new Finding(element.GetProperty("id").      GetString()!,
                                                               element.GetProperty("severity").GetString()!,
                                                               element.GetProperty("finding"). GetString()!)).
                                GroupBy(finding => finding.Id).
                                ToDictionary(group => group.Key, group => group.First());

            Assert.That(findings.ContainsKey("TLS1_3"), Is.True, $"the scan did not get to the protocols\n{output}");

        }

        private Finding Get(String Id)
        {
            Assert.That(findings.TryGetValue(Id, out var finding), Is.True, $"testssl.sh reported no '{Id}'\n{output}");
            return finding!;
        }

        private void AssertText(String Id, String Expected)
            => Assert.That(Get(Id).Text, Does.StartWith(Expected), output);

        #endregion


        #region Protocols and cipher suites

        [Test(Description = "RFC 8996 deprecates TLS 1.0 and 1.1, RFC 7568 SSLv3, RFC 6176 SSLv2; RFC 9325 §3.1.1 asks for TLS 1.2 and TLS 1.3. The listener offers exactly TLS 1.2 and 1.3.")]
        public void Protocols_AreTls12And13_Only()
        {

            Assert.Multiple(() => {
                AssertText("SSLv2",   "not offered");
                AssertText("SSLv3",   "not offered");
                AssertText("TLS1",    "not offered");
                AssertText("TLS1_1",  "not offered");
                AssertText("TLS1_2",  "offered");
                AssertText("TLS1_3",  "offered");
            });

        }

        [Test(Description = "RFC 9325 §4.1: no NULL encryption, no anonymous key exchange, no export-grade or other suites under 112 bits, no RC4 (RFC 7465), no 3DES; RFC 9325 §4.2 recommends AEAD suites with forward secrecy, and those are offered.")]
        public void NoWeakCipherSuites_AreOffered()
        {

            Assert.Multiple(() => {
                AssertText("cipherlist_NULL",       "not offered");
                AssertText("cipherlist_aNULL",      "not offered");
                AssertText("cipherlist_EXPORT",     "not offered");
                AssertText("cipherlist_LOW",        "not offered");
                AssertText("cipherlist_3DES_IDEA",  "not offered");
                AssertText("cipherlist_STRONG_FS",  "offered");
            });

        }

        [Test(Description = "RFC 9325 §4.1: \"Implementations MUST support and prefer to negotiate cipher suites offering forward secrecy\" - here every suite offered has it: none without (no RSA key transport), no finite-field DHE (§4.1: SHOULD NOT).")]
        public void EveryCipherSuite_HasForwardSecrecy()
        {

            var suites = findings.Values.Where(finding => finding.Id.StartsWith("cipher-tls")).ToArray();

            Assert.Multiple(() => {
                AssertText("FS",                      "offered");
                AssertText("cipherlist_STRONG_NOFS",  "not offered");
                Assert.That(suites, Is.Not.Empty, output);
                // "TLSv1.2   xc02c   ECDHE-ECDSA-AES256-GCM-SHA384   ECDH 384   AESGCM   256   TLS_ECDHE_…":
                // the fourth column is the key exchange - "DH" for finite-field, "RSA" for key transport.
                foreach (var suite in suites)
                    Assert.That(suite.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(3), Does.StartWith("ECDH"), suite.ToString());
            });

        }

        [Test(Description = "RFC 9155 §4: \"Servers MUST NOT include MD5 and SHA-1 in ServerKeyExchange messages.\" testssl.sh offers each signature algorithm alone, and lists the ones the server signed its ServerKeyExchange with; OpenSSL's client, offering ECDSA with SHA-1 alone in TLS 1.2 (allowed to at security level 0), must not get a handshake.")]
        [Category(TestCategories.KnownIssue)]   // FINDINGS.md T-1
        public async Task Tls12_SignsWithNoSha1()
        {

            var (code, stdout, stderr) = await LinuxPeer.RunAsync(
                                             $"echo | timeout 30 openssl s_client -connect {LinuxPeer.Quote(Target.HttpBase.Authority)} -tls1_2 " +
                                             $"-sigalgs ECDSA+SHA1 -cipher 'DEFAULT:@SECLEVEL=0' -CAfile {LinuxPeer.Quote(CertificateFile!)} 2>&1",
                                             TimeSpan.FromMinutes(1));

            TestContext.Out.WriteLine("--- openssl s_client ---\n" + stdout + stderr);

            Assert.Multiple(() => {
                Assert.That(Get("FS_TLS12_sig_algs").Text, Does.Not.Contain("SHA1").And.Not.Contain("MD5"), output);
                Assert.That(stdout + stderr, Does.Not.Contain("Peer signing digest: SHA1"), "openssl s_client got a ServerKeyExchange signed with SHA-1 (see its output above)");
            });

        }

        [Test(Description = "RFC 9325 §4.2: \"A cipher suite that operates in CBC (cipher block chaining) mode ... SHOULD NOT be used unless the encrypt_then_mac extension [RFC7366] is also successfully negotiated.\"")]
        [Category(TestCategories.KnownIssue)]   // FINDINGS.md T-2
        public void Tls12_OffersNoCbc_WithoutEncryptThenMac()
        {

            if (Get("TLS_extensions").Text.Contains("encrypt-then-mac", StringComparison.OrdinalIgnoreCase))
                Assert.Pass("encrypt-then-MAC is negotiated.");

            Assert.Multiple(() => {
                AssertText("cipherlist_OBSOLETED", "not offered");
                Assert.That(Get("LUCKY13").Severity, Is.EqualTo("OK"), Get("LUCKY13").ToString());
            });

        }

        #endregion

        #region Known attacks

        private static readonly String[] Attacks = [ "heartbleed", "CCS", "ticketbleed", "ROBOT", "secure_renego", "secure_client_renego",
                                                     "CRIME_TLS", "BREACH", "POODLE_SSL", "fallback_SCSV", "SWEET32", "FREAK", "DROWN",
                                                     "LOGJAM", "BEAST", "winshock", "RC4" ];

        [Test(Description = "None of the attacks testssl.sh checks for applies: Heartbleed, CCS injection, Ticketbleed, ROBOT, insecure or client-initiated renegotiation (RFC 5746), CRIME, BREACH (no HTTP compression of a login's content), POODLE, downgrade (RFC 7507), SWEET32, FREAK, DROWN, Logjam, BEAST, Winshock, RC4. LUCKY13 is T-2's.")]
        public void KnownAttacks_DoNotApply([ValueSource(nameof(Attacks))] String Attack)
            => Assert.That(Get(Attack).Severity, Is.EqualTo("OK"), Get(Attack).ToString());

        #endregion

        #region The certificate

        [Test(Description = "The certificate served is the target's, it covers the address asked for, and it chains to the one CA the scan trusts - the certificate checks are about what is served, not about the test certificate (which is short-lived and has no revocation URL by design).")]
        public void TheCertificateServed_IsTheTargets()
        {

            using var certificate = X509Certificate2.CreateFromPem(Target.CertificatePem!);
            var expected = Convert.ToHexString(SHA256.HashData(certificate.RawData));

            Assert.Multiple(() => {
                AssertText("cert_fingerprintSHA256", expected);
                Assert.That(Get("cert_trust").         Severity, Is.EqualTo("OK"), Get("cert_trust").         ToString());
                Assert.That(Get("cert_chain_of_trust").Severity, Is.EqualTo("OK"), Get("cert_chain_of_trust").ToString());
            });

        }

        #endregion

    }

}
