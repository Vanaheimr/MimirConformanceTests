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

using System.Text.RegularExpressions;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.Sftp.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// L1 with fstests, the suite rclone tests each of its backends with against
    /// a real server: listings, names, times of change, ranges, overwriting,
    /// moving, purging, uploads that break off. It runs in alice's home - one of
    /// its tests goes there from the root of the remote, which over SFTP is the
    /// directory a session begins in.
    /// <para>
    /// rclone is told which characters a name here cannot have; without that, the
    /// suite's names with ':', '?' or a trailing dot are refused, as Mimir's
    /// README has it (<see cref="RcloneTests.NamesWindowsCannotStore_AreRefused_OrEncoded"/>).
    /// </para>
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithSftp))]
    [Category(TestCategories.WSL)]
    public sealed partial class RcloneFstests(String TargetName) : RcloneSftpFixture(TargetName)
    {

        protected override Task<String?> WhyNotReady()
            => UnlessInLinux("test -x \"$HOME/libs/rclone/sftp.test\"",
                             "rclone's test program is not built in ~/libs/rclone - in Linux run: tools/clone-externals.sh rclone && tools/build-rclone.sh");

        [GeneratedRegex(@"^\s*--- (?<result>PASS|FAIL|SKIP): (?<test>\S+)", RegexOptions.Multiline)]
        private static partial Regex Result();

        [Test(Description = "PLAN §3.3: every test of rclone's fstests for its sftp backend passes, or is skipped as one for what the backend does not have.")]
        public async Task Fstests()
        {

            var (code, stdout, stderr) = await LinuxPeer.RunAsync(
                                             $"cd \"$HOME/libs/rclone/backend/sftp\" && RCLONE_CONFIG={LinuxPeer.Quote(Config)} timeout 280 ../../sftp.test -test.v -test.run '^TestIntegration$' -remote alice-windows: 2>&1",
                                             TimeSpan.FromMinutes(5));

            TestContext.Out.WriteLine(stdout + stderr);

            var results = Result().Matches(stdout).ToLookup(match => match.Groups["result"].Value, match => match.Groups["test"].Value);

            Assert.That(results["FAIL"],          Is.Empty);
            Assert.That(code,                     Is.Zero);
            Assert.That(results["PASS"].Count(),  Is.GreaterThan(80), "that it ran at all");

        }

    }

}
