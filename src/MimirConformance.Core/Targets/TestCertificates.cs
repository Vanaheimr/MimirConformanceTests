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
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// The TLS certificates of the targets, and how a client trusts exactly one.
    /// </summary>
    public static class TestCertificates
    {

        #region CreateSelfSigned(Address = null)

        /// <summary>
        /// A certificate for "localhost" and the loopback addresses, and for the
        /// one address given, made for this one run - the client pins it, so
        /// nothing else is trusted. A target that listens on another address
        /// needs it in the certificate: Hermod answers a Host its certificate
        /// does not cover with 421 (RFC 9110, Section 7.4).
        /// </summary>
        public static X509Certificate2 CreateSelfSigned(String? Address = null)
        {

            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var request = new CertificateRequest("CN=localhost, O=Mimir Conformance Tests", key, HashAlgorithmName.SHA256);

            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([ new Oid("1.3.6.1.5.5.7.3.1") ], false));

            var names = new SubjectAlternativeNameBuilder();
            names.AddDnsName("localhost");
            names.AddIpAddress(IPAddress.Loopback);
            names.AddIpAddress(IPAddress.IPv6Loopback);
            if (Address is not null)
                names.AddIpAddress(IPAddress.Parse(Address));
            request.CertificateExtensions.Add(names.Build());

            using var ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));

            // Schannel wants a key it can reach through a persisted store or PFX;
            // a round trip through PKCS#12 gives it one on every platform.
            // Exportable, so that the mimir-cli target can hand it on as a file.
            return X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.Exportable);

        }

        #endregion

        #region WebClient

        /// <summary>
        /// Where tools/trust-webclient-certificate.ps1 keeps the localhost
        /// certificate of this Windows user, which Windows trusts.
        /// </summary>
        public static String WebClientCertificatePath
            => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MimirConformanceTests", "webclient-localhost.pfx");

        /// <summary>
        /// The localhost certificate Windows trusts for the WebClient tests -
        /// or null, and why not: not made, or not trusted (any more).
        /// </summary>
        public static (X509Certificate2? Certificate, String? WhyNot) WebClientCertificate()
        {

            var path = WebClientCertificatePath;

            if (!File.Exists(path))
                return (null, $"There is no {path} - run tools\\trust-webclient-certificate.ps1 once (it asks Windows to trust it).");

            var certificate = X509CertificateLoader.LoadPkcs12FromFile(path, null, X509KeyStorageFlags.Exportable);

            using var chain = new X509Chain();
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;

            if (!chain.Build(certificate))
            {
                var why = String.Join("; ", chain.ChainStatus.Select(status => status.StatusInformation.Trim()));
                certificate.Dispose();
                return (null, $"Windows does not trust {path} ({why}) - run tools\\trust-webclient-certificate.ps1.");
            }

            return (certificate, null);

        }

        #endregion

        #region Pinned(Certificate)

        /// <summary>
        /// A validation callback that accepts this certificate and no other.
        /// </summary>
        public static RemoteCertificateValidationCallback Pinned(X509Certificate2 Certificate)
        {
            var pinned = Certificate.GetCertHash(HashAlgorithmName.SHA256);
            return (_, presented, _, _) => presented is not null && presented.GetCertHash(HashAlgorithmName.SHA256).AsSpan().SequenceEqual(pinned);
        }

        #endregion

    }

}
