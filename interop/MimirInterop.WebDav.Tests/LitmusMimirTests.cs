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

namespace org.GraphDefined.Vanaheimr.Mimir.Interop.WebDav.Tests
{

    using org.GraphDefined.Vanaheimr.Mimir.Conformance;

    /// <summary>
    /// litmus (RFC 4918 compliance, github.com/notroj/litmus) against Mimir's
    /// /dav, in alice's private directory, signed in with HTTP Basic - the
    /// same suites the Apache mod_dav reference passes (LitmusReferenceTests).
    /// What Mimir reports besides "pass" is on record, with the reason for
    /// each line, in interop/reference-servers/expected/litmus-mimir.txt:
    /// a FAIL there is a choice Mimir's README makes (no dead properties),
    /// and every other one is a finding.
    /// </summary>
    [TestFixtureSource(typeof(MimirTargets), nameof(MimirTargets.WithWebDav))]
    [Category(TestCategories.WSL)]
    public sealed class LitmusMimirTests(String TargetName)
    {

        private static readonly HashSet<(String Suite, String Test, String Outcome)> expected = LitmusOutput.LoadExpected("litmus-mimir.txt");

        private static String Repository
            => LinuxPeer.ToLinuxPath(RepositoryRoot.Path);

        private IMimirTarget?  target;
        private String         url = "";


        [OneTimeSetUp]
        public async Task StartTheTarget()
        {

            if (await LinuxPeer.WhyUnavailable() is String why)
                Assert.Ignore(why);

            var (litmus, _, _) = await LinuxPeer.RunAsync("test -x \"$HOME/libs/litmus/litmus\" && test -x \"$HOME/libs/litmus/basic\"", TimeSpan.FromSeconds(30));
            if (litmus != 0)
                Assert.Ignore("litmus is not built in ~/libs/litmus - in Linux run: tools/clone-externals.sh litmus && tools/build-litmus.sh");

            var address = await LinuxPeer.AddressForLinuxAsync();
            if (address is null)
                Assert.Ignore("Linux reaches no address of this machine - in WSL's NAT mode Windows' side of the WSL switch, which a firewall may close.");

            target = await MimirTargets.Start(TargetName, ListenAddress: address);
            url    = new Uri(target.HttpBase, "dav/home/").ToString();

        }

        [OneTimeTearDown]
        public async Task StopTheTarget()
        {
            if (target is not null)
                await target.DisposeAsync();
        }


        [TestCase("basic")]
        [TestCase("copymove")]
        [TestCase("props")]
        [TestCase("locks")]
        [TestCase("http")]
        [Description("RFC 4918 as litmus reads it: Mimir passes the suite but for exactly what is on record, each line with its reason.")]
        public async Task Mimir_PassesTheSuite(String Suite)
        {

            var login     = Scenario.Alice;

            // -i: the TLS targets' certificate is the suite's own, self-signed;
            // what it is, is tested where it is pinned. debug.log, the whole
            // conversation, goes to stderr for the failure message.
            var (_, stdout, stderr) = await LinuxPeer.RunAsync(
                                          $"d=$(mktemp -d) && cd \"$d\" && TESTS={Suite} sh {LinuxPeer.Quote(Repository + "/tools/run-litmus.sh")} -i {LinuxPeer.Quote(url)} {LinuxPeer.Quote(login.Login)} {LinuxPeer.Quote(login.Password)}; " +
                                          "rc=$?; tail -n 200 debug.log >&2; rm -rf \"$d\"; exit $rc",
                                          TimeSpan.FromMinutes(5));

            TestContext.Out.WriteLine(stdout);

            var (results, summaries) = LitmusOutput.Parse(stdout);

            Assert.That(summaries.ContainsKey(Suite), Is.True, "a summary for " + Suite + ":\n" + stderr);

            // litmus skips some tests over TLS - a matter of the target, not of Mimir.
            var notPass  = results.Where (result => result.Outcome != "pass" && !result.Detail.Contains("for SSL server")).
                                   ToArray();

            var onRecord = expected.Where(entry => entry.Suite == Suite).
                                    ToHashSet();

            var unexpected = notPass. Where (result => !onRecord.Contains((result.Suite, result.Name, result.Outcome))).
                                      Select(result => $"{result.Number}. {result.Name}: {result.Detail}").
                                      ToArray();

            var gone       = onRecord.Where (entry => !notPass.Any(result => (result.Suite, result.Name, result.Outcome) == entry)).
                                      Select(entry => $"{entry.Test}: {entry.Outcome} on record, but not reported").
                                      ToArray();

            var deviations = unexpected.Concat(gone).ToArray();

            Assert.That(deviations, Is.Empty,
                        $"what Mimir ({TargetName}) reports besides 'pass' is on record in expected/litmus-mimir.txt:\n" +
                        String.Join("\n", deviations) +
                        $"\n--- debug.log (tail) ---\n{stderr}");

        }

    }

}
