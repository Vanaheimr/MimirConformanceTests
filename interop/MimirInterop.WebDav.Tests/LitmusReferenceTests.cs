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
    /// litmus (RFC 4918 compliance, github.com/notroj/litmus) against the
    /// Apache mod_dav reference: the suite's self-test before Mimir speaks
    /// WebDAV (PLAN.md §2, M0). The reference passes every test; what it
    /// reports besides "pass" is pinned in
    /// interop/reference-servers/expected/litmus-apache-moddav.txt, so that a
    /// change of the reference, of litmus or of this harness shows at once.
    /// Mimir joins as a target in M1 (phase 7).
    /// </summary>
    [TestFixture]
    [Category(TestCategories.WSL)]
    [Category(TestCategories.Docker)]
    public sealed class LitmusReferenceTests
    {

        private const String Url = "http://localhost:18080/dav/";

        private static String Repository
            => LinuxPeer.ToLinuxPath(RepositoryRoot.Path);

        private static readonly HashSet<(String Suite, String Test, String Outcome)> expected = LoadExpected();


        [OneTimeSetUp]
        public async Task StartTheReference()
        {

            if (await LinuxPeer.WhyUnavailable() is String why)
                Assert.Ignore(why);

            var (litmus, _, _) = await LinuxPeer.RunAsync("test -x \"$HOME/libs/litmus/litmus\" && test -x \"$HOME/libs/litmus/basic\"", TimeSpan.FromSeconds(30));
            if (litmus != 0)
                Assert.Ignore("litmus is not built in ~/libs/litmus - in Linux run: tools/clone-externals.sh litmus && tools/build-litmus.sh");

            var (docker, _, _) = await LinuxPeer.RunAsync("docker info >/dev/null 2>&1", TimeSpan.FromSeconds(60));
            if (docker != 0)
                Assert.Ignore("Docker is not reachable from Linux - the reference servers run in containers.");

            var (up, _, upError) = await LinuxPeer.RunAsync($"cd {LinuxPeer.Quote(Repository)} && docker compose -f interop/reference-servers/docker-compose.yml up -d --build apache-moddav",
                                                            TimeSpan.FromMinutes(10));
            Assert.That(up, Is.Zero, "docker compose up: " + upError);

            var (ready, _, _) = await LinuxPeer.RunAsync($"for i in $(seq 60); do curl -sf -o /dev/null -X OPTIONS {Url} && exit 0; sleep 1; done; exit 1",
                                                         TimeSpan.FromMinutes(2));
            Assert.That(ready, Is.Zero, "the reference answers OPTIONS on " + Url);

        }


        [TestCase("basic")]
        [TestCase("copymove")]
        [TestCase("props")]
        [TestCase("locks")]
        [TestCase("http")]
        [Description("RFC 4918 as litmus reads it: the reference passes the suite, with exactly the warnings on record.")]
        public async Task ApacheModDav_PassesTheSuite(String Suite)
        {

            var (_, stdout, stderr) = await LinuxPeer.RunAsync(
                                          $"d=$(mktemp -d) && cd \"$d\" && TESTS={Suite} sh {LinuxPeer.Quote(Repository + "/tools/run-litmus.sh")} {Url}; rc=$?; rm -rf \"$d\"; exit $rc",
                                          TimeSpan.FromMinutes(5));

            TestContext.Out.WriteLine(stdout);

            var (results, summaries) = LitmusOutput.Parse(stdout);

            Assert.That(summaries.ContainsKey(Suite), Is.True, "a summary for " + Suite + ": " + stderr);

            var failed = results.Where(result => result.Outcome == "FAIL").Select(result => $"{result.Number}. {result.Name}: {result.Detail}").ToArray();

            Assert.That(summaries[Suite].Failed, Is.Zero, String.Join("\n", failed));

            var notPass = results.Where (result => result.Outcome != "pass").
                                  Select(result => (result.Suite, result.Name, result.Outcome)).
                                  ToHashSet();

            Assert.That(notPass, Is.EquivalentTo(expected.Where(entry => entry.Suite == Suite)),
                        "what the reference reports besides 'pass' is on record in expected/litmus-apache-moddav.txt");

        }


        private static HashSet<(String, String, String)> LoadExpected()

            => File.ReadAllLines(Path.Combine(RepositoryRoot.Path, "interop", "reference-servers", "expected", "litmus-apache-moddav.txt")).
                    Where (line => line.Length > 0 && !line.StartsWith('#')).
                    Select(line => line.Split('\t')).
                    Select(parts => (parts[0], parts[1], parts[2])).
                    ToHashSet();

    }

}
