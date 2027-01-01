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

using System.Text;

using NUnit.Framework;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Conformance
{

    /// <summary>
    /// A fixture whose peer program runs in Linux - WSL on Windows, the
    /// machine itself on Linux - against one target that listens where Linux
    /// reaches it. A TLS target's certificate is written into Linux, for a
    /// peer to trust it and nothing else.
    /// </summary>
    public abstract class LinuxPeerFixture(String TargetName)
    {

        protected String        TargetName  { get; } = TargetName;
        protected IMimirTarget  Target      { get; private set; } = null!;

        /// <summary>
        /// A directory of this fixture in Linux - a HOME for the peer, and
        /// where the certificate and the files it works with are.
        /// </summary>
        protected String        Work        { get; private set; } = "";

        /// <summary>
        /// The PEM file of the target's certificate in Linux, or null over HTTP.
        /// </summary>
        protected String?       CertificateFile { get; private set; }

        /// <summary>
        /// This checkout as Linux sees it - for scripts of tools/.
        /// </summary>
        protected static String Repository
            => LinuxPeer.ToLinuxPath(RepositoryRoot.Path);

        /// <summary>
        /// Whether the targets in this process serve SSH, too (mimir-cli always does).
        /// </summary>
        protected virtual Boolean WithSsh => false;

        /// <summary>
        /// Why this fixture cannot run in Linux - the peer missing, say - or null.
        /// </summary>
        protected abstract Task<String?> WhyNotReady();


        [OneTimeSetUp]
        public async Task StartTheTarget()
        {

            if (await LinuxPeer.WhyUnavailable() is String why)
                Assert.Ignore(why);

            if (await WhyNotReady() is String notReady)
                Assert.Ignore(notReady);

            var address = await LinuxPeer.AddressForLinuxAsync();
            if (address is null)
                Assert.Ignore("Linux reaches no address of this machine - in WSL's NAT mode Windows' side of the WSL switch, which a firewall may close.");

            Target  = await MimirTargets.Start(TargetName, ListenAddress: address, WithSsh: WithSsh);
            Work    = (await Linux("mktemp -d", TimeSpan.FromSeconds(30))).Trim();

            if (Target.CertificatePem is String pem)
            {
                CertificateFile = Work + "/certificate.pem";
                await WriteLinuxFile(CertificateFile, Encoding.ASCII.GetBytes(pem));
            }

        }

        [OneTimeTearDown]
        public async Task StopTheTarget()
        {

            if (Work.Length > 0)
                await LinuxPeer.RunAsync($"rm -rf {LinuxPeer.Quote(Work)}", TimeSpan.FromSeconds(30));

            if (Target is not null)
                await Target.DisposeAsync();

        }


        #region Linux

        /// <summary>
        /// Runs a script in Linux, and fails the test where it exits with
        /// anything but 0; returns what it wrote to stdout.
        /// </summary>
        protected static async Task<String> Linux(String Script, TimeSpan? Timeout = null)
        {

            var (code, stdout, stderr) = await LinuxPeer.RunAsync(Script, Timeout ?? TimeSpan.FromMinutes(2));

            Assert.That(code, Is.Zero, $"in Linux: {Script}\n--- stdout ---\n{stdout}\n--- stderr ---\n{stderr}");

            return stdout;

        }

        /// <summary>
        /// Null where the script exits with 0 in Linux, otherwise the hint
        /// given - for a <see cref="WhyNotReady"/> that tests for a program.
        /// </summary>
        protected static async Task<String?> UnlessInLinux(String Script, String Hint)
        {
            var (code, _, _) = await LinuxPeer.RunAsync(Script, TimeSpan.FromSeconds(30));
            return code == 0 ? null : Hint;
        }

        /// <summary>
        /// A file in Linux with exactly these bytes.
        /// </summary>
        protected static Task WriteLinuxFile(String LinuxPath, Byte[] Content)
            => Linux($"printf %s {LinuxPeer.Quote(Convert.ToBase64String(Content))} | base64 -d > {LinuxPeer.Quote(LinuxPath)}");

        #endregion

    }

}
